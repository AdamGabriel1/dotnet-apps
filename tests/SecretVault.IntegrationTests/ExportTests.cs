using System.Net;
using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace SecretVault.IntegrationTests;

public class ExportTests : VaultApiTests
{
    public ExportTests(SecretVaultApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Export_env_escapa_aspas_quebras_e_cifrao()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        const string multiline = "linha1\nlinha \"com aspas\" e $VAR";
        await PutSecretAsync(client, project, "dev", "HOST", "db-interno.local");
        await PutSecretAsync(client, project, "dev", "MULTILINE", multiline);

        using var response = await ExportAsync(client, project, "dev", "env");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/plain");
        var content = await response.Content.ReadAsStringAsync();

        var lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Should().Contain("HOST=db-interno.local");
        lines.Should().Contain("MULTILINE=\"linha1\\nlinha \\\"com aspas\\\" e \\$VAR\"");
        content.Should().StartWith("# Gerado pelo SecretVault");
    }

    [Fact]
    public async Task Export_json_devolve_objeto_plano_com_valores()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        await PutSecretAsync(client, project, "dev", "HOST", "db-interno.local");
        await PutSecretAsync(client, project, "dev", "PORTA", "5432");

        using var response = await ExportAsync(client, project, "dev", "json");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        document.RootElement.GetProperty("HOST").GetString().Should().Be("db-interno.local");
        document.RootElement.GetProperty("PORTA").GetString().Should().Be("5432");
    }

    [Fact]
    public async Task Export_ignora_segredos_revogados()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        await PutSecretAsync(client, project, "dev", "VIVA", "sim");
        await PutSecretAsync(client, project, "dev", "MORTA", "nao");
        using var delete = await client.DeleteAsync($"api/v1/projects/{project}/envs/dev/secrets/MORTA");
        delete.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var response = await ExportAsync(client, project, "dev", "json");

        var raw = await response.Content.ReadAsStringAsync();
        raw.Should().Contain("VIVA");
        raw.Should().NotContain("MORTA");
    }

    [Fact]
    public async Task Export_sem_read_value_e_negado()
    {
        var projectName = UniqueProjectName("export-negado");
        using var root = CreateRootClient();
        using var created = await CreateProjectAsync(root, projectName);
        created.StatusCode.Should().Be(HttpStatusCode.Created);

        var reader = CreateScopedClient(projectName, "dev", readMetadata: true, readValue: false, write: false);

        using var response = await ExportAsync(reader, projectName, "dev", "env");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Export_com_formato_invalido_retorna_400()
    {
        var (client, project) = await CreateProjectWithTokenAsync();

        using var response = await ExportAsync(client, project, "dev", "xml");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Export_registra_evento_de_leitura_na_auditoria()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        await PutSecretAsync(client, project, "dev", "ALGO", "1");

        using var export = await ExportAsync(client, project, "dev", "env");
        export.StatusCode.Should().Be(HttpStatusCode.OK);

        using var root = CreateRootClient();
        using var auditResponse = await QueryAuditAsync(root, $"project={project}&pageSize=50");
        var audit = await ReadJsonAsync<AuditPageResponse>(auditResponse);
        audit.Items.Should().Contain(entry =>
            entry.Event == "SECRET_READ" && entry.Detail!.Contains("exportação"));
    }
}
