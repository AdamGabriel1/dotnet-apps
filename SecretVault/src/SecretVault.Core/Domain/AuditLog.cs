namespace SecretVault.Core.Domain;

/// <summary>
/// Entrada append-only da trilha de auditoria. Por construção a API não
/// expõe operações de alteração/remoção; o <see cref="Detail"/> carrega
/// apenas metadados (nunca valores de segredos, tokens ou chaves criptográficas).
/// </summary>
public sealed class AuditLog
{
    public long Id { get; set; }

    public DateTime OccurredAtUtc { get; set; }

    public AuditEvent Event { get; set; }

    public string? ProjectName { get; set; }

    public string? EnvironmentName { get; set; }

    public string? SecretKey { get; set; }

    /// <summary>Identificador do ator: id do token, "root" ou "anonymous".</summary>
    public string? ActorId { get; set; }

    public string? ActorLabel { get; set; }

    public string? SourceIp { get; set; }

    public string? Detail { get; set; }
}
