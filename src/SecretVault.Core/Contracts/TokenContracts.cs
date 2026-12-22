namespace SecretVault.Core.Contracts;

/// <summary>
/// Requisição de criação de token escopado. Pelo menos uma permissão é
/// obrigatória; tokens admin são sempre globais (sem projeto/ambiente).
/// </summary>
public sealed record CreateTokenRequest(
    string? Name,
    string? Project,
    string? Environment,
    bool ReadMetadata,
    bool ReadValue,
    bool Write,
    bool Admin,
    DateTime? ExpiresAtUtc);

public sealed record TokenPermissionsDto(bool ReadMetadata, bool ReadValue, bool Write, bool Admin);

/// <summary>Metadados de um token na listagem. Nunca inclui o token, o hash ou o prefixo.</summary>
public sealed record TokenListItemDto(
    Guid Id,
    string Name,
    string? Project,
    string? Environment,
    TokenPermissionsDto Permissions,
    bool IsRoot,
    DateTime CreatedAtUtc,
    DateTime? ExpiresAtUtc,
    DateTime? RevokedAtUtc);

/// <summary>Identidade e permissões do token usado na requisição.</summary>
public sealed record TokenSelfDto(string Label, string? Environment, TokenPermissionsDto Permissions);

/// <summary>Resposta da criação: o token em texto plano aparece EXATAMENTE uma vez, aqui.</summary>
public sealed record TokenCreatedDto(
    Guid Id,
    string Name,
    string? Project,
    string? Environment,
    TokenPermissionsDto Permissions,
    DateTime? ExpiresAtUtc,
    string Token);
