using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace SecretVault.Cli;

/// <summary>Exceção de API no CLI: carrega apenas mensagem segura (ProblemDetails), nunca valores.</summary>
public sealed class VaultCliException(string message) : Exception(message);

/// <summary>DTOs mínimos espelhando os contratos da API.</summary>
public sealed record SecretValueDto(string Key, int Version, string Value, DateTime UpdatedAtUtc);

public sealed record SecretListItemDto(string Key, int CurrentVersion, bool IsActive, DateTime UpdatedAtUtc, string? Value);

public sealed record SecretVersionDto(int Version, DateTime CreatedAtUtc, string CreatedBy, bool IsActive);

public sealed record SetSecretResultDto(string Key, int Version, DateTime UpdatedAtUtc);

public sealed record AuditEntryDto(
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

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, long Total, int TotalPages);

/// <summary>
/// Cliente HTTP da API do SecretVault. Consome ProblemDetails (RFC 7807) nos
/// erros e NUNCA imprime ou loga o token/valores de segredos.
/// </summary>
public sealed class VaultApiClient(VaultConfig config)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http = CreateClient(config);

    public static VaultApiClient Create() => new(VaultConfig.Load());

    private static HttpClient CreateClient(VaultConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.Url))
        {
            throw new VaultCliException(
                "URL da API não configurada. Rode 'vault login --url <url>' ou defina SECRETVAULT_URL.");
        }

        var http = new HttpClient
        {
            BaseAddress = new Uri(config.Url.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(30),
        };
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(config.Token))
        {
            http.DefaultRequestHeaders.Add(TokenAuthenticationHeaderName, config.Token);
        }

        return http;
    }

    public const string TokenAuthenticationHeaderName = "X-Vault-Token";

    // ------------------------------------------------------------- API pública

    public async Task EnsureReachableAsync(CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync("health", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<SecretValueDto> GetSecretAsync(
        string project, string env, string key, int? version, CancellationToken cancellationToken)
    {
        var query = version is { } v ? $"?version={v}" : string.Empty;
        return await GetAsync<SecretValueDto>(
            $"api/v1/projects/{project}/envs/{env}/secrets/{key}{query}", cancellationToken);
    }

    public async Task<IReadOnlyList<SecretListItemDto>> ListSecretsAsync(
        string project, string env, bool includeValues, CancellationToken cancellationToken)
    {
        var query = includeValues ? "?includeValues=true" : string.Empty;
        return await GetAsync<IReadOnlyList<SecretListItemDto>>(
            $"api/v1/projects/{project}/envs/{env}/secrets{query}", cancellationToken);
    }

    public async Task<IReadOnlyList<SecretVersionDto>> ListVersionsAsync(
        string project, string env, string key, CancellationToken cancellationToken) =>
        await GetAsync<IReadOnlyList<SecretVersionDto>>(
            $"api/v1/projects/{project}/envs/{env}/secrets/{key}/versions", cancellationToken);

    public async Task<SetSecretResultDto> SetSecretAsync(
        string project, string env, string key, string value, CancellationToken cancellationToken)
    {
        using var response = await _http.PutAsJsonAsync(
            $"api/v1/projects/{project}/envs/{env}/secrets/{Uri.EscapeDataString(key)}",
            new { value },
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<SetSecretResultDto>(JsonOptions, cancellationToken)
            ?? throw new VaultCliException("resposta inválida da API");
    }

    public async Task RevokeSecretAsync(string project, string env, string key, CancellationToken cancellationToken)
    {
        using var response = await _http.DeleteAsync(
            $"api/v1/projects/{project}/envs/{env}/secrets/{Uri.EscapeDataString(key)}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<string> ExportAsync(
        string project, string env, string format, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(
            $"api/v1/projects/{project}/envs/{env}/export?format={format}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    public async Task<PagedResult<AuditEntryDto>> QueryAuditAsync(
        string? project, string? environment, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = $"page={page}&pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(project))
        {
            query += $"&project={Uri.EscapeDataString(project)}";
        }

        if (!string.IsNullOrWhiteSpace(environment))
        {
            query += $"&environment={Uri.EscapeDataString(environment)}";
        }

        return await GetAsync<PagedResult<AuditEntryDto>>($"api/v1/audit?{query}", cancellationToken);
    }

    // ------------------------------------------------------------- infraestrutura

    private async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(path, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
            ?? throw new VaultCliException("resposta inválida da API");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var problem = await TryReadProblemAsync(response, cancellationToken);
        throw new VaultCliException(Describe(response.StatusCode, problem));
    }

    private static string Describe(System.Net.HttpStatusCode statusCode, ProblemDetailsDto? problem)
    {
        var code = (int)statusCode;
        var detail = problem?.Detail ?? problem?.Title ?? "falha na comunicação com a API";
        var errorCode = problem?.ErrorCode is { } e ? $" [{e}]" : string.Empty;
        if (code == 401)
        {
            detail = "token ausente, inválido, expirado ou revogado — rode 'vault login' ou ajuste SECRETVAULT_TOKEN";
        }

        return $"HTTP {code}{errorCode}: {detail}";
    }

    private static async Task<ProblemDetailsDto?> TryReadProblemAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<ProblemDetailsDto>(JsonOptions, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private sealed record ProblemDetailsDto(int? Status, string? Title, string? Detail, string? ErrorCode, string? TraceId);
}
