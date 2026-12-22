namespace SecretVault.Core.Contracts;

/// <summary>Requisição de criação de projeto.</summary>
public sealed record CreateProjectRequest(string Name, string? Description);

public sealed record EnvironmentDto(string Name);

public sealed record ProjectDto(
    string Name,
    string Description,
    DateTime CreatedAtUtc,
    IReadOnlyList<EnvironmentDto> Environments);
