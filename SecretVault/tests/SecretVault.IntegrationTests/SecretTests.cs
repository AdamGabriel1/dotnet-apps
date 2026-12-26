using System.Net;
using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace SecretVault.IntegrationTests;

public class SecretTests : VaultApiTests
{
    public SecretTests(SecretVaultApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Put_versiona_sequencialmente_sem_sobrescrever()
    {
        var (client, project) = await CreateProjectWithTokenAsync();

        using var first = await PutSecretAsync(client, project, "dev", "DATABASE_HOST", "db-antiga.local");
        using var second = await PutSecretAsync(client, project, "dev", "DATABASE_HOST", "db-nova.local");

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadJsonAsync(first)).GetProperty("version").GetInt32().Should().Be(1);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadJsonAsync(second)).GetProperty("version").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task Get_retorna_ultima_versao_e_versao_especifica()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        await PutSecretAsync(client, project, "dev", "API_KEY", "v1-valor");
        await PutSecretAsync(client, project, "dev", "API_KEY", "v2-valor");

        using var latest = await GetSecretAsync(client, project, "dev", "API_KEY");
        using var firstVersion = await GetSecretAsync(client, project, "dev", "API_KEY", version: 1);

        (await ReadJsonAsync(latest)).GetProperty("value").GetString().Should().Be("v2-valor");
        (await ReadJsonAsync(latest)).GetProperty("version").GetInt32().Should().Be(2);
        (await ReadJsonAsync(firstVersion)).GetProperty("value").GetString().Should().Be("v1-valor");
    }

    [Fact]
    public async Task Versao_inexistente_retorna_404()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        await PutSecretAsync(client, project, "dev", "CHAVE", "valor");

        using var response = await GetSecretAsync(client, project, "dev", "CHAVE", version: 99);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Historico_lista_quem_alterou_quando_e_estado()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        await PutSecretAsync(client, project, "dev", "FEATURE_FLAG", "off");
        await PutSecretAsync(client, project, "dev", "FEATURE_FLAG", "on");

        using var response = await client.GetAsync($"api/v1/projects/{project}/envs/dev/secrets/FEATURE_FLAG/versions");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var versions = (await ReadJsonAsync(response)).EnumerateArray().ToList();
        versions.Should().HaveCount(2);
        versions[0].GetProperty("version").GetInt32().Should().Be(2);
        versions[0].GetProperty("isActive").GetBoolean().Should().BeTrue();
        versions[0].GetProperty("createdBy").GetString().Should().StartWith("writer-");
        versions.All(version => version.GetProperty("isActive").GetBoolean()).Should().BeTrue();
    }

    [Fact]
    public async Task Lista_padrao_nao_expoe_valores_nas_respostas()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        await PutSecretAsync(client, project, "dev", "SENHA_BANCO", "hunter2-muito-secreto");

        using var response = await ListSecretsAsync(client, project, "dev");

        var raw = await response.Content.ReadAsStringAsync();
        raw.Should().NotContain("hunter2-muito-secreto", "metadados por padrão não carregam valores");
        raw.Should().NotContain("\"value\"", "a propriedade value é omitida quando includeValues=false");
        var items = (await ReadJsonAsync(response)).EnumerateArray().ToList();
        items.Should().HaveCount(1);
        items[0].GetProperty("key").GetString().Should().Be("SENHA_BANCO");
        items[0].GetProperty("currentVersion").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task IncludeValues_sem_permissao_retorna_403_e_audita_access_denied()
    {
        var (writer, project) = await CreateProjectWithTokenAsync(readValue: false);
        await PutSecretAsync(writer, project, "dev", "SEGREDO", "valor-privado");

        var noReadValueClient = CreateScopedClient(project, "dev", readMetadata: true, readValue: false, write: false);
        using var response = await ListSecretsAsync(noReadValueClient, project, "dev", includeValues: true);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var root = CreateRootClient();
        using var auditResponse = await QueryAuditAsync(root, $"project={project}&pageSize=50");
        var audit = await ReadJsonAsync<AuditPageResponse>(auditResponse);
        audit.Items.Should().Contain(entry =>
            entry.Event == "ACCESS_DENIED" && entry.Detail!.Contains("includeValues"));
    }

    [Fact]
    public async Task Delete_marca_como_revogado_e_reativacao_versiona()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        await PutSecretAsync(client, project, "dev", "CHAVE_REVOGADA", "v1");
        await PutSecretAsync(client, project, "dev", "CHAVE_REVOGADA", "v2");

        using var delete = await client.DeleteAsync($"api/v1/projects/{project}/envs/dev/secrets/CHAVE_REVOGADA");
        delete.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var afterDelete = await GetSecretAsync(client, project, "dev", "CHAVE_REVOGADA");
        afterDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);

        using var list = await ListSecretsAsync(client, project, "dev");
        (await ReadJsonAsync(list)).EnumerateArray().Should().BeEmpty("segredo revogado sai da listagem");

        using var reactivated = await PutSecretAsync(client, project, "dev", "CHAVE_REVOGADA", "v3");
        (await ReadJsonAsync(reactivated)).GetProperty("version").GetInt32().Should().Be(3);

        using var revokedVersion = await GetSecretAsync(client, project, "dev", "CHAVE_REVOGADA", version: 2);
        revokedVersion.StatusCode.Should().Be(HttpStatusCode.NotFound, "a versão revogada permanece inacessível");
    }

    [Fact]
    public async Task Escopo_de_ambiente_e_enforcado_com_403()
    {
        var (client, project) = await CreateProjectWithTokenAsync();

        using var response = await ListSecretsAsync(client, project, "prod");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var body = await ReadJsonAsync(response);
        body.GetProperty("errorCode").GetString().Should().Be("forbidden");
    }

    [Fact]
    public async Task Escopo_de_projeto_e_enforcado_com_403_e_auditoria()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        var otherProject = UniqueProjectName("outro");
        using var root = CreateRootClient();
        using var created = await CreateProjectAsync(root, otherProject);
        created.StatusCode.Should().Be(HttpStatusCode.Created);

        using var response = await ListSecretsAsync(client, otherProject, "dev");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var auditResponse = await QueryAuditAsync(root, $"project={otherProject}&pageSize=50");
        var audit = await ReadJsonAsync<AuditPageResponse>(auditResponse);
        audit.Items.Should().Contain(entry =>
            entry.Event == "ACCESS_DENIED"
            && !entry.Detail!.Contains(project)
            && entry.Project == otherProject);
    }

    [Fact]
    public async Task Puts_concorrentes_versiona_sem_duplicar_nem_pular_numeros()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        const int writers = 6;

        var puts = Enumerable.Range(0, writers)
            .Select(i => PutSecretAsync(client, project, "dev", "CONCORRENTE", $"valor-{i}"));
        var responses = await Task.WhenAll(puts);
        foreach (var response in responses)
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK,
                "índices únicos + retry garantem PUTs concorrentes sem perder escrita");
        }

        using var versionsResponse =
            await client.GetAsync($"api/v1/projects/{project}/envs/dev/secrets/CONCORRENTE/versions");
        var versions = (await ReadJsonAsync(versionsResponse)).EnumerateArray()
            .Select(element => element.GetProperty("version").GetInt32())
            .ToList();

        versions.Should().HaveCount(writers);
        versions.Should().BeEquivalentTo(Enumerable.Range(1, writers), "nem duplicado, nem pulado");
    }

    [Fact]
    public async Task Valor_grande_e_preservado_integralmente()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        var bigValue = new string('x', 64 * 1024);

        using var put = await PutSecretAsync(client, project, "dev", "PAYLOAD", bigValue);
        put.StatusCode.Should().Be(HttpStatusCode.OK);

        using var get = await GetSecretAsync(client, project, "dev", "PAYLOAD");
        (await ReadJsonAsync(get)).GetProperty("value").GetString().Should().HaveLength(64 * 1024);
    }

    [Fact]
    public async Task Valor_com_unicode_e_quebras_de_linha_viaja_intacto()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        const string value = "senha com acentuação: ação, é, ü\nsegunda \"linha\"\tcom tab";

        await PutSecretAsync(client, project, "dev", "UNICODE_KEY", value);

        using var get = await GetSecretAsync(client, project, "dev", "UNICODE_KEY");
        (await ReadJsonAsync(get)).GetProperty("value").GetString().Should().Be(value);
    }

    [Fact]
    public async Task Nome_de_chave_invalido_retorna_400()
    {
        var (client, project) = await CreateProjectWithTokenAsync();

        using var response = await PutSecretAsync(client, project, "dev", "chave inválida!", "valor");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await ReadJsonAsync(response);
        body.GetProperty("errorCode").GetString().Should().Be("validation_failed");
    }
}
