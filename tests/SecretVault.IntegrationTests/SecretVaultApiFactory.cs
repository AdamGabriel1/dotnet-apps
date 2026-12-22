using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SecretVault.Core.Data;
using Xunit;
using FluentAssertions;

namespace SecretVault.IntegrationTests;

/// <summary>
/// Host real da API em memória, com SQLite temporário por instância, MasterKey
/// e root token determinísticos. Cada classe de teste recebe sua própria
/// fábrica (xunit IClassFixture) — portanto seu próprio banco isolado.
/// </summary>
public sealed class SecretVaultApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"secretvault-tests-{Guid.NewGuid():N}.db");

    /// <summary>Chave A: "abcdefghijklmnopqrstuvwxyz012345" (32 bytes).</summary>
    public static string MasterKeyA { get; } =
        Convert.ToBase64String("abcdefghijklmnopqrstuvwxyz012345"u8);

    /// <summary>Chave B (diferente) para os testes de rotação.</summary>
    public static string MasterKeyB { get; } =
        Convert.ToBase64String("abcdefghijklmnopqrstuvwxyz654321"u8);

    public const string RootToken = "sv_root_integration_token_0123456789abcdef";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Vault:MasterKeyBase64", MasterKeyA);
        builder.UseSetting("Vault:RootToken", RootToken);
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("Database:ConnectionString", $"Data Source={_databasePath}");
        builder.UseSetting("Serilog:MinimumLevel:Default", "Fatal");
    }

    /// <summary>Client já autenticado com o root token do ambiente de teste.</summary>
    public HttpClient CreateRootClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Vault-Token", RootToken);
        return client;
    }

    /// <summary>Escopo com VaultDbContext para manipular estado diretamente (ex.: expirar um token).</summary>
    public (IServiceScope Scope, VaultDbContext Database) CreateDatabaseScope()
    {
        var scope = Services.CreateScope();
        return (scope, scope.ServiceProvider.GetRequiredService<VaultDbContext>());
    }

    async Task IAsyncLifetime.InitializeAsync()
    {
        // O host só é construído no primeiro uso; força agora para falhar cedo.
        using var _ = CreateRootClient();
        await Task.CompletedTask;
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        try
        {
            if (File.Exists(_databasePath))
            {
                File.Delete(_databasePath);
            }

            if (File.Exists($"{_databasePath}-wal"))
            {
                File.Delete($"{_databasePath}-wal");
            }

            if (File.Exists($"{_databasePath}-shm"))
            {
                File.Delete($"{_databasePath}-shm");
            }
        }
        catch (IOException)
        {
            // limpeza best-effort do banco temporário
        }
    }
}

/// <summary>Base com helpers de HTTP/JSON para todas as classes de teste.</summary>
public abstract class VaultApiTests : IClassFixture<SecretVaultApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected VaultApiTests(SecretVaultApiFactory factory) => Factory = factory;

    protected SecretVaultApiFactory Factory { get; }

    protected static string UniqueProjectName(string prefix)
    {
        var name = $"{prefix}-{Guid.NewGuid():N}";
        return name[..Math.Min(name.Length, 63)];
    }

    protected static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement;
    }

    protected static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<T>(Json)
            ?? throw new InvalidOperationException("resposta vazia");

    // ------------------------------------------------------------- ações da API

    protected static async Task<HttpResponseMessage> CreateProjectAsync(
        HttpClient client, string name, string description = "projeto de teste")
    {
        return await client.PostAsJsonAsync(
            "api/v1/projects",
            new { name, description });
    }

    protected static async Task<HttpResponseMessage> CreateTokenAsync(HttpClient client, object request) =>
        await client.PostAsJsonAsync("api/v1/tokens", request);

    protected static async Task<TokenCreatedResponse> CreateTokenSuccessAsync(HttpClient client, object request)
    {
        using var response = await CreateTokenAsync(client, request);
        response.IsSuccessStatusCode.Should().BeTrue(
            $"criação de token deveria funcionar: {await response.Content.ReadAsStringAsync()}");
        return await ReadJsonAsync<TokenCreatedResponse>(response);
    }

    protected static async Task<HttpResponseMessage> PutSecretAsync(
        HttpClient client, string project, string env, string key, string value) =>
        await client.PutAsJsonAsync(
            $"api/v1/projects/{project}/envs/{env}/secrets/{Uri.EscapeDataString(key)}",
            new { value });

    protected static async Task<HttpResponseMessage> GetSecretAsync(
        HttpClient client, string project, string env, string key, int? version = null) =>
        await client.GetAsync(
            $"api/v1/projects/{project}/envs/{env}/secrets/{Uri.EscapeDataString(key)}"
            + (version is { } v ? $"?version={v}" : string.Empty));

    protected static async Task<HttpResponseMessage> ListSecretsAsync(
        HttpClient client, string project, string env, bool includeValues = false) =>
        await client.GetAsync(
            $"api/v1/projects/{project}/envs/{env}/secrets" + (includeValues ? "?includeValues=true" : string.Empty));

    protected static async Task<HttpResponseMessage> ExportAsync(
        HttpClient client, string project, string env, string format) =>
        await client.GetAsync($"api/v1/projects/{project}/envs/{env}/export?format={format}");

    protected static async Task<HttpResponseMessage> QueryAuditAsync(
        HttpClient client, string? query = null) =>
        await client.GetAsync("api/v1/audit" + (string.IsNullOrWhiteSpace(query) ? string.Empty : $"?{query}"));

    protected static HttpClient CreateClientFor(HttpClient unauthenticated, string token)
    {
        var client = unauthenticated;
        client.DefaultRequestHeaders.Add("X-Vault-Token", token);
        return client;
    }

    protected HttpClient CreateScopedClient(
        string projectName, string environment, bool readMetadata, bool readValue, bool write, bool admin = false,
        string? tokenName = null, DateTime? expiresAt = null)
    {
        var root = CreateRootClient();
        var token = CreateTokenSuccessAsync(root, new
        {
            name = tokenName ?? $"tok-{Guid.NewGuid():N}"[..20],
            project = (string?)projectName,
            environment = (string?)environment,
            readMetadata,
            readValue,
            write,
            admin,
            expiresAtUtc = expiresAt,
        }).GetAwaiter().GetResult();
        root.Dispose();

        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Vault-Token", token.Token);
        return client;
    }

    protected HttpClient CreateRootClient() => Factory.CreateRootClient();

    protected async Task<(HttpClient Client, string ProjectName)> CreateProjectWithTokenAsync(
        bool readMetadata = true, bool readValue = true, bool write = true)
    {
        var projectName = UniqueProjectName("app");
        using var root = CreateRootClient();
        using var created = await CreateProjectAsync(root, projectName);
        created.IsSuccessStatusCode.Should().BeTrue();

        var client = CreateScopedClient(
            projectName, "dev", readMetadata, readValue, write, tokenName: $"writer-{Guid.NewGuid():N}"[..24]);
        return (client, projectName);
    }
}

/// <summary>Respostas tipadas mínimas usadas nos testes.</summary>
public sealed record TokenCreatedResponse(
    Guid Id,
    string Name,
    string? Project,
    string? Environment,
    TokenPermissionsResponse Permissions,
    DateTime? ExpiresAtUtc,
    string Token);

public sealed record TokenPermissionsResponse(bool ReadMetadata, bool ReadValue, bool Write, bool Admin);

public sealed record AuditPageResponse(
    IReadOnlyList<AuditEntryResponse> Items,
    int Page,
    int PageSize,
    long Total,
    int TotalPages);

public sealed record AuditEntryResponse(
    long Id,
    DateTime OccurredAtUtc,
    string Event,
    string? Project,
    string? Environment,
    string? SecretKey,
    string? ActorId,
    string? ActorLabel,
    string? SourceIp,
    string? Detail);
