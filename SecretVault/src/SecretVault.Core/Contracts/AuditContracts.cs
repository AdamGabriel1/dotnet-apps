namespace SecretVault.Core.Contracts;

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

/// <summary>Resultado paginado padrão (page 1-based; pageSize ≤ 200).</summary>
public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    long Total,
    int TotalPages);

/// <summary>Filtros da consulta de auditoria. Todos opcionais.</summary>
public sealed record AuditQuery(
    string? Project = null,
    string? Environment = null,
    string? SecretKey = null,
    Guid? ActorTokenId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int Page = 1,
    int PageSize = 50);
