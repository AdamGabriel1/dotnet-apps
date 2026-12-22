namespace SecretVault.Core.Domain;

/// <summary>
/// Token de acesso escopado. O banco guarda apenas o SHA-256 do token
/// (<see cref="TokenHashBase64"/>) e um prefixo público de 10 caracteres para
/// lookup indexado; o texto plano é exibido uma única vez na criação.
/// </summary>
public sealed class AccessToken
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Rótulo opcional para identificar o token em relatórios.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>SHA-256 do token em texto plano, codificado em Base64.</summary>
    public string TokenHashBase64 { get; set; } = null!;

    /// <summary>Primeiros 10 caracteres do token, para lookup. Não é secreto.</summary>
    public string TokenPrefix { get; set; } = null!;

    /// <summary>Escopo de projeto. null = todos os projetos (tokens admin).</summary>
    public Guid? ProjectId { get; set; }

    /// <summary>Escopo de ambiente. null = todos os ambientes do escopo.</summary>
    public string? EnvironmentName { get; set; }

    public bool CanReadMetadata { get; set; }

    public bool CanReadValue { get; set; }

    public bool CanWrite { get; set; }

    /// <summary>Administrador: cria tokens, roda rotação de MasterKey, consulta auditoria.</summary>
    public bool IsAdmin { get; set; }

    /// <summary>Token raiz provisionado pela variável SECRETVAULT_ROOT_TOKEN.</summary>
    public bool IsRoot { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? ExpiresAtUtc { get; set; }

    public DateTime? RevokedAtUtc { get; set; }
}
