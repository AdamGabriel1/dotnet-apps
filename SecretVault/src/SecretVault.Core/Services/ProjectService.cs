using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SecretVault.Core.Contracts;
using SecretVault.Core.Cryptography;
using SecretVault.Core.Data;
using SecretVault.Core.Domain;
using SecretVault.Core.Exceptions;

namespace SecretVault.Core.Services;

public interface IProjectService
{
    Task<ProjectDto> CreateAsync(
        CreateProjectRequest request,
        ActorContext actor,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ProjectDto>> ListForActorAsync(
        ActorContext actor,
        CancellationToken cancellationToken);

    Task<Project> GetByNameOrThrowAsync(string name, CancellationToken cancellationToken);

    Task<(Project Project, VaultEnvironment Environment)> ResolveEnvironmentOrThrowAsync(
        string projectName,
        string environmentName,
        CancellationToken cancellationToken);
}

/// <summary>
/// Criação de projetos com provisionamento dos ambientes padrão, cada um com
/// sua própria DataKey (DEK) cifrada com a MasterKey atual (Envelope Encryption).
/// </summary>
public sealed class ProjectService(
    VaultDbContext db,
    IMasterKeyRegistry masterKeys,
    IAuditService audit,
    TimeProvider time) : IProjectService
{
    public async Task<ProjectDto> CreateAsync(
        CreateProjectRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        if (await db.Projects.AnyAsync(p => p.Name == request.Name, cancellationToken))
        {
            throw new ConflictException($"projeto '{request.Name}' já existe");
        }

        var project = new Project
        {
            Name = request.Name,
            Description = request.Description?.Trim() ?? string.Empty,
            CreatedAtUtc = now,
        };

        foreach (var environmentName in WellKnownEnvironments.All)
        {
            var environment = new VaultEnvironment
            {
                ProjectId = project.Id,
                Name = environmentName,
                CreatedAtUtc = now,
            };
            var plainDataKey = RandomNumberGenerator.GetBytes(AesGcmCryptographer.KeySizeBytes);
            var address = new DataKeyAddress(project.Id, environment.Id);
            environment.DataKeyCipherBase64 = Convert.ToBase64String(
                AesGcmCryptographer.Encrypt(masterKeys.Current, plainDataKey, address.ToAssociatedData()));
            project.Environments.Add(environment);
        }

        db.Projects.Add(project);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await audit.LogAsync(
            AuditEvent.ProjectCreated,
            actor,
            project.Name,
            detail: $"ambientes inicializados: {string.Join(", ", WellKnownEnvironments.All)}",
            sourceIp: actor.SourceIp,
            cancellationToken: cancellationToken);

        return ToDto(project);
    }

    public async Task<IReadOnlyList<ProjectDto>> ListForActorAsync(
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        var query = db.Projects
            .AsNoTracking()
            .Include(p => p.Environments)
            .AsQueryable();

        if (!actor.IsAdmin())
        {
            query = actor.ProjectId is { } projectId
                ? query.Where(p => p.Id == projectId)
                : query.Where(p => false);
        }

        var projects = await query
            .OrderBy(p => p.Name)
            .ToListAsync(cancellationToken);

        return projects.Select(ToDto).ToList();
    }

    public async Task<Project> GetByNameOrThrowAsync(string name, CancellationToken cancellationToken)
    {
        return await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Name == name, cancellationToken)
            ?? throw new NotFoundException($"projeto '{name}' não encontrado");
    }

    public async Task<(Project Project, VaultEnvironment Environment)> ResolveEnvironmentOrThrowAsync(
        string projectName,
        string environmentName,
        CancellationToken cancellationToken)
    {
        var project = await GetByNameOrThrowAsync(projectName, cancellationToken);
        var environment = await db.Environments
            .AsNoTracking()
            .SingleOrDefaultAsync(
                e => e.ProjectId == project.Id && e.Name == environmentName,
                cancellationToken)
            ?? throw new NotFoundException(
                $"ambiente '{environmentName}' não encontrado no projeto '{projectName}' (ambientes válidos: {string.Join(", ", WellKnownEnvironments.All)})");

        return (project, environment);
    }

    private static ProjectDto ToDto(Project project) => new(
        project.Name,
        project.Description,
        project.CreatedAtUtc,
        [.. project.Environments.OrderBy(e => e.Name).Select(e => new EnvironmentDto(e.Name))]);
}
