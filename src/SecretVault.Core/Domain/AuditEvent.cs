namespace SecretVault.Core.Domain;

/// <summary>
/// Eventos registrados na trilha de auditoria (append-only).
/// Os nomes serializados (wire) são exigidos pelo contrato da API: SECRET_READ etc.
/// </summary>
public enum AuditEvent
{
    SecretRead = 1,
    SecretWrite = 2,
    SecretDelete = 3,
    TokenCreated = 4,
    TokenRevoked = 5,
    KeyRotated = 6,
    AccessDenied = 7,
    ProjectCreated = 8,
}

public static class AuditEventNames
{
    public static string ToWireName(AuditEvent @event) => @event switch
    {
        AuditEvent.SecretRead => "SECRET_READ",
        AuditEvent.SecretWrite => "SECRET_WRITE",
        AuditEvent.SecretDelete => "SECRET_DELETE",
        AuditEvent.TokenCreated => "TOKEN_CREATED",
        AuditEvent.TokenRevoked => "TOKEN_REVOKED",
        AuditEvent.KeyRotated => "KEY_ROTATED",
        AuditEvent.AccessDenied => "ACCESS_DENIED",
        AuditEvent.ProjectCreated => "PROJECT_CREATED",
        _ => throw new ArgumentOutOfRangeException(nameof(@event), @event, null),
    };
}
