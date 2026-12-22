using System.Net;
using FluentAssertions;
using Xunit;

namespace SecretVault.IntegrationTests;

public class ProjectTests : VaultApiTests
{
    public ProjectTests(SecretVaultApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Root_cria_projeto_com_ambientes_dev_staging_prod()
    {
        using var root = CreateRootClient();
        var name = UniqueProjectName("pedidos");

        using var response = await CreateProjectAsync(root, name);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.Location!.ToString().Should().Be($"/api/v1/projects/{name}");
        var body = await ReadJsonAsync(response);
        body.GetProperty("name").GetString().Should().Be(name);
        var environments = body.GetProperty("environments").EnumerateArray()
            .Select(element => element.GetProperty("name").GetString())
            .ToList();
        environments.Should().BeEquivalentTo(["dev", "prod", "staging"]);
    }

    [Fact]
    public async Task Nome_invalido_retorna_400_com_erro_por_campo()
    {
        using var root = CreateRootClient();

        using var response = await CreateProjectAsync(root, "Nome Inválido!");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await ReadJsonAsync(response);
        body.GetProperty("errorCode").GetString().Should().Be("validation_failed");
        body.GetProperty("errors").GetProperty("Name").GetArrayLength().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Projeto_duplicado_retorna_409()
    {
        using var root = CreateRootClient();
        var name = UniqueProjectName("duplicado");

        using var first = await CreateProjectAsync(root, name);
        first.StatusCode.Should().Be(HttpStatusCode.Created);

        using var second = await CreateProjectAsync(root, name);

        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadJsonAsync(second)).GetProperty("errorCode").GetString().Should().Be("conflict");
    }

    [Fact]
    public async Task Token_escopado_ve_apenas_o_proprio_projeto()
    {
        var scopedName = UniqueProjectName("escopo");
        using var root = CreateRootClient();
        using var created = await CreateProjectAsync(root, scopedName);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        using var other = await CreateProjectAsync(root, UniqueProjectName("outro"));
        other.StatusCode.Should().Be(HttpStatusCode.Created);

        using var scopedClient = CreateScopedClient(scopedName, "dev", readMetadata: true, readValue: false, write: false);

        using var rootList = await root.GetAsync("api/v1/projects");
        var rootProjects = (await ReadJsonAsync(rootList)).EnumerateArray()
            .Select(element => element.GetProperty("name").GetString())
            .ToList();
        rootProjects.Should().Contain(scopedName);

        using var scopedList = await scopedClient.GetAsync("api/v1/projects");
        var scopedProjects = (await ReadJsonAsync(scopedList)).EnumerateArray()
            .Select(element => element.GetProperty("name").GetString())
            .ToList();
        scopedProjects.Should().ContainSingle().Which.Should().Be(scopedName);
    }

    [Fact]
    public async Task Criar_projeto_sem_admin_retorna_403()
    {
        using var root = CreateRootClient();
        var name = UniqueProjectName("meu-app");
        using var created = await CreateProjectAsync(root, name);
        created.StatusCode.Should().Be(HttpStatusCode.Created);

        using var scoped = CreateScopedClient(name, "dev", readMetadata: true, readValue: true, write: true);

        using var response = await CreateProjectAsync(scoped, UniqueProjectName("nao-permitido"));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
