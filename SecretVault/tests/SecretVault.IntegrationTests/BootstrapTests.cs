using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;
using Xunit;

namespace SecretVault.IntegrationTests;

public class BootstrapTests : VaultApiTests
{
    public BootstrapTests(SecretVaultApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Health_responde_200_sem_autenticacao()
    {
        using var client = Factory.CreateClient();

        using var response = await client.GetAsync("health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("\"ok\"");
    }

    [Fact]
    public async Task Endpoint_protegido_sem_token_retorna_401_ProblemDetails()
    {
        using var client = Factory.CreateClient();

        using var response = await client.GetAsync("api/v1/projects");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var body = await ReadJsonAsync(response);
        body.GetProperty("errorCode").GetString().Should().Be("unauthorized");
        body.GetProperty("traceId").GetString().Should().NotBeNullOrEmpty();
        body.GetProperty("status").GetInt32().Should().Be(401);
    }

    [Fact]
    public async Task Token_invalido_retorna_401()
    {
        using var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Vault-Token", "sv_token_completamente_errado");

        using var response = await client.GetAsync("api/v1/projects");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Autorizacao_bearer_tambem_e_aceita()
    {
        using var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", SecretVaultApiFactory.RootToken);

        using var response = await client.GetAsync("api/v1/projects");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Projeto_inexistente_retorna_404_com_ProblemDetails()
    {
        using var root = CreateRootClient();

        using var response = await root.GetAsync("api/v1/projects/nao-existe/envs/dev/secrets");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var body = await ReadJsonAsync(response);
        body.GetProperty("errorCode").GetString().Should().Be("not_found");
    }

    [Fact]
    public void Sem_masterkey_o_host_falha_rapido_no_startup()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Vault:MasterKeyBase64", string.Empty);
            builder.UseSetting("Vault:RootToken", string.Empty);
        });

        var act = () => factory.CreateClient();

        act.Should().Throw<OptionsValidationException>(
            "ValidateOnStart deve impedir o boot com MasterKey ausente");
    }
}
