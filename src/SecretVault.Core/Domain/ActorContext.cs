namespace SecretVault.Core.Domain;

/// <summary>
/// Ator autenticado de uma requisição, construído a partir do token validado.
/// Carrega apenas identificadores e permissões — nunca material criptográfico
/// ou o próprio token.
/// </summary>
public sealed record ActorContext
{
    public required Guid? TokenId { get; init; }

    public required string Label { get; init; }

    public required bool IsRoot { get; init; }

    /// <summary>Admin implicitamente possui todas as permissões em todos os escopos.</summary>
    public required bool IsAdmin { get; init; }

    public required Guid? ProjectId { get; init; }

    public required string? EnvironmentName { get; init; }

    public required bool CanReadMetadata { get; init; }

    public required bool CanReadValue { get; init; }

    public required bool CanWrite { get; init; }

    public string? SourceIp { get; init; }

    public static ActorContext System(string label = "system") => new()
    {
        TokenId = null,
        Label = label,
        IsRoot = false,
        IsAdmin = false,
        ProjectId = null,
        EnvironmentName = null,
        CanReadMetadata = false,
        CanReadValue = false,
        CanWrite = false,
    };
}
