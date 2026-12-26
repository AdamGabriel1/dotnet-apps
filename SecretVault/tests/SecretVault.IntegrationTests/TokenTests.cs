using System.Net;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace SecretVault.IntegrationTests;

public class TokenTests : VaultApiTests
{
    public TokenTests(SecretVaultApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Interface_web_e_publica_mas_a_api_exige_token()
    {
        using var anonymous = Factory.CreateClient();

        using var page = await anonymous.GetAsync("/");
        page.StatusCode.Should().Be(HttpStatusCode.OK);
        page.Headers.GetValues("Content-Security-Policy").Single().Should().Contain("default-src 'self'");

        using var api = await anonymous.GetAsync("api/v1/tokens");
        api.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var unknown = await anonymous.GetAsync("nao-existe.js");
        unknown.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Listagem_de_tokens_exige_admin_e_nao_expoe_material_do_token()
    {
        using var root = CreateRootClient();
        var name = UniqueProjectName("listado");
        var created = await CreateTokenSuccessAsync(root, new { name, admin = true });

        using var list = await root.GetAsync("api/v1/tokens");
        list.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await list.Content.ReadAsStringAsync();
        body.Should().Contain(name).And.NotContain(created.Token).And.NotContain(created.Token[..10]);
        body.ToLowerInvariant().Should().NotContain("hash");

        var (scoped, _) = await CreateProjectWithTokenAsync();
        using var denied = await scoped.GetAsync("api/v1/tokens");
        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var self = await scoped.GetAsync("api/v1/tokens/self");
        (await ReadJsonAsync(self)).GetProperty("permissions").GetProperty("admin").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Criar_token_sem_admin_retorna_403()
    {
        var (client, project) = await CreateProjectWithTokenAsync();

        using var response = await CreateTokenAsync(client, new
        {
            name = "filho-nao-permitido",
            project,
            readMetadata = true,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Token_de_metadados_le_lista_mas_nao_le_valores()
    {
        var (writer, project) = await CreateProjectWithTokenAsync();
        await PutSecretAsync(writer, project, "dev", "METADATA_ONLY", "valor");

        var reader = CreateScopedClient(project, "dev", readMetadata: true, readValue: false, write: false);

        using var list = await ListSecretsAsync(reader, project, "dev");
        list.StatusCode.Should().Be(HttpStatusCode.OK);

        using var value = await GetSecretAsync(reader, project, "dev", "METADATA_ONLY");
        value.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Token_somente_write_grava_mas_nao_le()
    {
        var projectName = UniqueProjectName("writeonly");
        using var root = CreateRootClient();
        using var created = await CreateProjectAsync(root, projectName);
        created.StatusCode.Should().Be(HttpStatusCode.Created);

        var writer = CreateScopedClient(projectName, "dev", readMetadata: false, readValue: false, write: true);

        using var put = await PutSecretAsync(writer, projectName, "dev", "CHAVE", "valor-secreto");
        put.StatusCode.Should().Be(HttpStatusCode.OK);

        using var getValue = await GetSecretAsync(writer, projectName, "dev", "CHAVE");
        getValue.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var list = await ListSecretsAsync(writer, projectName, "dev");
        list.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Expiracao_no_passado_e_rejeitada_na_criacao()
    {
        using var root = CreateRootClient();

        using var response = await CreateTokenAsync(root, new
        {
            name = "ja-vencido",
            readMetadata = true,
            expiresAtUtc = DateTime.UtcNow.AddDays(-1),
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await ReadJsonAsync(response);
        // As chaves de "errors" preservam os PropertyNames originais do FluentValidation.
        body.GetProperty("errors").GetProperty("ExpiresAtUtc").GetArrayLength().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Token_expirado_e_rejeitado_no_uso()
    {
        using var root = CreateRootClient();
        var projectName = UniqueProjectName("expira");
        using var created = await CreateProjectAsync(root, projectName);
        created.StatusCode.Should().Be(HttpStatusCode.Created);

        var token = await CreateTokenSuccessAsync(root, new
        {
            name = "curta-vida",
            project = projectName,
            readMetadata = true,
            expiresAtUtc = DateTime.UtcNow.AddHours(1),
        });

        using var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Vault-Token", token.Token);
        using var before = await client.GetAsync($"api/v1/projects/{projectName}/envs/dev/secrets");
        before.StatusCode.Should().Be(HttpStatusCode.OK);

        // envelhece o token diretamente no banco (sem sleeps)
        var (scope, database) = Factory.CreateDatabaseScope();
        using (scope)
        {
            var stored = await database.AccessTokens.SingleAsync(t => t.Id == token.Id);
            stored.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
            await database.SaveChangesAsync();
        }

        using var after = await client.GetAsync($"api/v1/projects/{projectName}/envs/dev/secrets");
        after.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Revogacao_e_imediata()
    {
        using var root = CreateRootClient();
        var projectName = UniqueProjectName("revoga");
        using var created = await CreateProjectAsync(root, projectName);
        created.StatusCode.Should().Be(HttpStatusCode.Created);

        var token = await CreateTokenSuccessAsync(root, new { name = "temporario", project = projectName, readMetadata = true });

        using var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Vault-Token", token.Token);
        using var before = await client.GetAsync($"api/v1/projects/{projectName}/envs/dev/secrets");
        before.StatusCode.Should().Be(HttpStatusCode.OK);

        using var revoke = await root.DeleteAsync($"api/v1/tokens/{token.Id}");
        revoke.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var after = await client.GetAsync($"api/v1/projects/{projectName}/envs/dev/secrets");
        after.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Revogar_o_token_raiz_e_proibido()
    {
        using var root = CreateRootClient();
        var (scope, database) = Factory.CreateDatabaseScope();
        using (scope)
        {
            var rootRow = await database.AccessTokens.SingleAsync(t => t.IsRoot);
            using var response = await root.DeleteAsync($"api/v1/tokens/{rootRow.Id}");

            response.StatusCode.Should().Be(HttpStatusCode.Forbidden,
                "o root token é gerenciado via SECRETVAULT_ROOT_TOKEN, nunca pela API");
        }
    }

    [Fact]
    public async Task Token_admin_e_global_e_pode_criar_outros_tokens()
    {
        var firstProject = UniqueProjectName("adm-a");
        var secondProject = UniqueProjectName("adm-b");
        using var root = CreateRootClient();
        await CreateProjectAsync(root, firstProject);
        await CreateProjectAsync(root, secondProject);

        var admin = await CreateTokenSuccessAsync(root, new { name = "operador", admin = true });
        using var adminClient = Factory.CreateClient();
        adminClient.DefaultRequestHeaders.Add("X-Vault-Token", admin.Token);

        using var listA = await ListSecretsAsync(adminClient, firstProject, "dev");
        using var listB = await ListSecretsAsync(adminClient, secondProject, "prod");
        listA.StatusCode.Should().Be(HttpStatusCode.OK);
        listB.StatusCode.Should().Be(HttpStatusCode.OK);

        using var minted = await CreateTokenAsync(adminClient, new { name = "por-um-admin", project = firstProject, readValue = true });
        minted.StatusCode.Should().Be(HttpStatusCode.Created, "admin delega escopos");

        using var auditDenied = await QueryAuditAsync(adminClient);
        auditDenied.StatusCode.Should().Be(HttpStatusCode.OK, "admin consulta auditoria");
    }

    [Fact]
    public async Task Token_admin_com_escopo_e_rejeitado_pela_validacao()
    {
        using var root = CreateRootClient();

        using var response = await CreateTokenAsync(root, new
        {
            name = "admin-com-projeto",
            project = "algum-projeto",
            admin = true,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Token_sem_nenhuma_permissao_e_rejeitado()
    {
        using var root = CreateRootClient();

        using var response = await CreateTokenAsync(root, new { name = "sem-permissoes" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
