using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Xunit;

namespace SecretVault.IntegrationTests;

/// <summary>
/// Cada teste usa uma fábrica própria (banco + MasterKeyRegistry isolados):
/// a rotação muda o estado do registry singleton do host, então testos de
/// rotação não podem compartilhar fixture sem acoplar a ordem de execução.
/// </summary>
public class MasterKeyRotationTests
{
    private static async Task<(SecretVaultApiFactory Factory, HttpClient Root)> StartFreshAsync()
    {
        var factory = new SecretVaultApiFactory();
        using var _ = factory.CreateRootClient(); // força build do host
        await Task.CompletedTask;
        return (factory, factory.CreateRootClient());
    }

    private static async Task<HttpResponseMessage> RotateAsync(HttpClient client, string newMasterKeyBase64) =>
        await client.PostAsJsonAsync(
            "api/v1/admin/rotate-master-key",
            new { newMasterKeyBase64 });

    private static async Task<(HttpClient Client, string ProjectName)> CreateProjectWithWriterAsync(
        SecretVaultApiFactory factory,
        HttpClient root)
    {
        var projectName = $"app-{Guid.NewGuid():N}";
        using var created = await root.PostAsJsonAsync(
            "api/v1/projects", new { name = projectName, description = "rotação" });
        created.IsSuccessStatusCode.Should().BeTrue();

        using var tokenResponse = await root.PostAsJsonAsync(
            "api/v1/tokens",
            new { name = "writer", project = projectName, environment = "dev", readMetadata = true, readValue = true, write = true });
        tokenResponse.IsSuccessStatusCode.Should().BeTrue();
        var token = await tokenResponse.Content.ReadFromJsonAsync<TokenCreatedResponse>();

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Vault-Token", token!.Token);
        return (client, projectName);
    }

    [Fact]
    public async Task Rotacao_e_atomica_preserva_leitura_e_audita()
    {
        var (factory, root) = await StartFreshAsync();
        await using var _ = factory;
        using var __ = root;
        var (client, project) = await CreateProjectWithWriterAsync(factory, root);
        using var ___ = client;

        using var put = await client.PutAsJsonAsync(
            $"api/v1/projects/{project}/envs/dev/secrets/ANTES_DA_ROTACAO", new { value = "valor-original" });
        put.IsSuccessStatusCode.Should().BeTrue();

        using var rotate = await RotateAsync(root, SecretVaultApiFactory.MasterKeyB);
        rotate.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotated = await TestJson.ReadAsync(rotate);
        rotated.GetProperty("dataKeysRotated").GetInt32().Should().BeGreaterThanOrEqualTo(3);

        using var after = await client.GetAsync($"api/v1/projects/{project}/envs/dev/secrets/ANTES_DA_ROTACAO");
        after.StatusCode.Should().Be(HttpStatusCode.OK);
        (await TestJson.ReadAsync(after)).GetProperty("value").GetString()
            .Should().Be("valor-original", "a rotação re-cifra apenas as DEKs; o valor permanece intacto");

        using var auditResponse = await root.GetAsync("api/v1/audit?pageSize=100");
        var audit = await TestJson.ReadAsync<AuditPageResponse>(auditResponse);
        audit.Items.Should().Contain(entry => entry.Event == "KEY_ROTATED");
    }

    [Fact]
    public async Task Rotacao_com_a_mesma_chave_e_rejeitada()
    {
        var (factory, root) = await StartFreshAsync();
        await using var _ = factory;
        using var __ = root;

        using var first = await RotateAsync(root, SecretVaultApiFactory.MasterKeyB);
        first.StatusCode.Should().Be(HttpStatusCode.OK, "troca A → B");

        using var again = await RotateAsync(root, SecretVaultApiFactory.MasterKeyB);
        again.StatusCode.Should().Be(HttpStatusCode.BadRequest, "rotacionar para a chave vigente é no-op");
        (await TestJson.ReadAsync(again)).GetProperty("errorCode").GetString().Should().Be("validation_failed");
    }

    [Fact]
    public async Task Escrita_e_leitura_funcionam_pos_rotacao()
    {
        var (factory, root) = await StartFreshAsync();
        await using var _ = factory;
        using var __ = root;
        var (client, project) = await CreateProjectWithWriterAsync(factory, root);
        using var ___ = client;

        using var rotate = await RotateAsync(root, SecretVaultApiFactory.MasterKeyB);
        rotate.StatusCode.Should().Be(HttpStatusCode.OK);

        using var put = await client.PutAsJsonAsync(
            $"api/v1/projects/{project}/envs/dev/secrets/DEPOIS_DA_ROTACAO", new { value = "novo-valor" });
        put.IsSuccessStatusCode.Should().BeTrue();

        using var get = await client.GetAsync($"api/v1/projects/{project}/envs/dev/secrets/DEPOIS_DA_ROTACAO");
        get.StatusCode.Should().Be(HttpStatusCode.OK);
        (await TestJson.ReadAsync(get)).GetProperty("value").GetString().Should().Be("novo-valor");
    }

    [Fact]
    public async Task Rotacao_com_chave_invalida_e_rejeitada_sem_efeito()
    {
        var (factory, root) = await StartFreshAsync();
        await using var _ = factory;
        using var __ = root;
        var (client, project) = await CreateProjectWithWriterAsync(factory, root);
        using var ___ = client;
        using var put = await client.PutAsJsonAsync(
            $"api/v1/projects/{project}/envs/dev/secrets/CHAVE_VALIDA", new { value = "intacta" });
        put.IsSuccessStatusCode.Should().BeTrue();

        using var invalid = await RotateAsync(root, "não-é-uma-chave-válida");
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var get = await client.GetAsync($"api/v1/projects/{project}/envs/dev/secrets/CHAVE_VALIDA");
        get.StatusCode.Should().Be(HttpStatusCode.OK, "a operação inválida não alterou estado algum");
        (await TestJson.ReadAsync(get)).GetProperty("value").GetString().Should().Be("intacta");
    }

    [Fact]
    public async Task Rotacao_sem_admin_retorna_403()
    {
        var (factory, root) = await StartFreshAsync();
        await using var _ = factory;
        using var __ = root;
        var (client, project) = await CreateProjectWithWriterAsync(factory, root);
        using var ___ = client;

        using var response = await RotateAsync(client, SecretVaultApiFactory.MasterKeyB);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static class TestJson
    {
        private static readonly System.Text.Json.JsonSerializerOptions Options = new(System.Text.Json.JsonSerializerDefaults.Web);

        public static async Task<System.Text.Json.JsonElement> ReadAsync(HttpResponseMessage response) =>
            System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

        public static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
            await response.Content.ReadFromJsonAsync<T>(Options)
                ?? throw new InvalidOperationException("resposta vazia");
    }
}
