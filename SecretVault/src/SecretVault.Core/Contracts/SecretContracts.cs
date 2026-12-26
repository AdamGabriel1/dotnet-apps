using System.Text.Json.Serialization;

namespace SecretVault.Core.Contracts;

/// <summary>Corpo do PUT de segredo. O valor nunca é registrado em logs.</summary>
public sealed record SetSecretRequest(string Value);

public sealed record SecretMetadataDto(
    string Key,
    int CurrentVersion,
    bool IsActive,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

/// <summary>Resposta do PUT: chave + nova versão gerada (N + 1).</summary>
public sealed record SetSecretResultDto(string Key, int Version, DateTime UpdatedAtUtc);

/// <summary>Valor descriptografado de uma versão específica.</summary>
public sealed record SecretValueDto(string Key, int Version, string Value, DateTime UpdatedAtUtc);

/// <summary>Metadados de uma versão do histórico.</summary>
public sealed record SecretVersionDto(int Version, DateTime CreatedAtUtc, string CreatedBy, bool IsActive);

/// <summary>Item da listagem de segredos; <see cref="Value"/> só é preenchido com includeValues=true.</summary>
public sealed record SecretListItemDto(
    string Key,
    int CurrentVersion,
    bool IsActive,
    DateTime UpdatedAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Value = null);

public enum ExportFormat
{
    Env,
    Json,
}

public sealed record ExportResult(string ContentType, string Content);
