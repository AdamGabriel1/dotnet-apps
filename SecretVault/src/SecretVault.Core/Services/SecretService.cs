using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Npgsql;
using SecretVault.Core.Contracts;
using SecretVault.Core.Cryptography;
using SecretVault.Core.Data;
using SecretVault.Core.Domain;
using SecretVault.Core.Exceptions;
using SecretVault.Core.Validation;

namespace SecretVault.Core.Services;

public interface ISecretService
{
    Task<SetSecretResultDto> SetAsync(
        string projectName, string environmentName, string key, string value,
        ActorContext actor, CancellationToken cancellationToken);

    Task<IReadOnlyList<SecretListItemDto>> ListAsync(
        string projectName, string environmentName, bool includeValues,
        ActorContext actor, CancellationToken cancellationToken);

    Task<SecretValueDto> GetAsync(
        string projectName, string environmentName, string key, int? version,
        ActorContext actor, CancellationToken cancellationToken);

    Task<IReadOnlyList<SecretVersionDto>> ListVersionsAsync(
        string projectName, string environmentName, string key,
        ActorContext actor, CancellationToken cancellationToken);

    Task RevokeAsync(
        string projectName, string environmentName, string key,
        ActorContext actor, CancellationToken cancellationToken);

    Task<ExportResult> ExportAsync(
        string projectName, string environmentName, ExportFormat format,
        ActorContext actor, CancellationToken cancellationToken);
}

/// <summary>
/// Regras de negócio dos segredos versionados.
///
/// Concorrência segura: a versão nova é calculada como max(CurrentVersion,
/// max(versões persistidas)) + 1 dentro de uma transação, e o índice único
/// (SecretId, Version) transforma qualquer corrida em violação de constraint
/// capturada e retentada — dois PUTs concorrentes NUNCA produzem a mesma
/// versão, nem pulam números.
/// </summary>
public sealed class SecretService(
    VaultDbContext db,
    IDataKeyService dataKeys,
    IProjectService projects,
    IAuditService audit,
    TimeProvider time) : ISecretService
{
    private const int MaxVersionAttempts = 3;

    public async Task<SetSecretResultDto> SetAsync(
        string projectName,
        string environmentName,
        string key,
        string value,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        if (!CreateTokenRequestValidator.IsValidSecretKey(key))
        {
            throw new DomainValidationException(
                "nome de chave inválido: use letras, dígitos, '_', '.' e '-' (iniciando por letra ou '_'), até 256 caracteres");
        }

        var (project, environment) =
            await projects.ResolveEnvironmentOrThrowAsync(projectName, environmentName, cancellationToken);
        actor.RequireWrite(project, environment.Name);

        var now = time.GetUtcNow().UtcDateTime;
        var plainValue = Encoding.UTF8.GetBytes(value);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

                var secret = await db.Secrets.SingleOrDefaultAsync(
                    s => s.EnvironmentId == environment.Id && s.Key == key,
                    cancellationToken);

                if (secret is null)
                {
                    secret = new SecretItem
                    {
                        ProjectId = project.Id,
                        EnvironmentId = environment.Id,
                        Key = key,
                        CreatedAtUtc = now,
                        UpdatedAtUtc = now,
                        CurrentVersion = 0,
                    };
                    db.Secrets.Add(secret);
                }

                var highestPersisted = await db.SecretVersions
                    .Where(v => v.SecretId == secret.Id)
                    .MaxAsync(v => (int?)v.Version, cancellationToken) ?? 0;
                var nextVersion = Math.Max(secret.CurrentVersion, highestPersisted) + 1;

                var plainDataKey = dataKeys.GetPlainDataKey(environment);
                var address = new SecretValueAddress(project.Id, environment.Id, key, nextVersion);
                var encrypted = AesGcmCryptographer.Encrypt(plainDataKey, plainValue, address.ToAssociatedData());

                db.SecretVersions.Add(new SecretVersion
                {
                    SecretId = secret.Id,
                    Version = nextVersion,
                    EncryptedValue = encrypted,
                    CreatedAtUtc = now,
                    CreatedBy = actor.Label,
                });

                secret.CurrentVersion = nextVersion;
                secret.IsActive = true; // PUT reativa chave após soft delete, mantendo histórico
                secret.UpdatedAtUtc = now;

                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                await audit.LogAsync(
                    AuditEvent.SecretWrite,
                    actor,
                    project.Name,
                    environment.Name,
                    key,
                    $"versão {nextVersion} gravada",
                    actor.SourceIp,
                    cancellationToken);

                return new SetSecretResultDto(key, nextVersion, now);
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                db.ChangeTracker.Clear();

                if (attempt >= MaxVersionAttempts)
                {
                    throw new ConflictException(
                        "conflito de concorrência ao versionar o segredo; tente novamente");
                }
            }
        }
    }

    public async Task<IReadOnlyList<SecretListItemDto>> ListAsync(
        string projectName,
        string environmentName,
        bool includeValues,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        var (project, environment) =
            await projects.ResolveEnvironmentOrThrowAsync(projectName, environmentName, cancellationToken);

        if (includeValues)
        {
            // includeValues=true exige explicitamente read:value — não é um "upgrade" silencioso.
            if (!actor.CanReadValue(project, environment.Name))
            {
                await audit.LogAsync(
                    AuditEvent.AccessDenied,
                    actor,
                    project.Name,
                    environment.Name,
                    detail: "listagem com includeValues=true sem permissão read:value",
                    sourceIp: actor.SourceIp,
                    cancellationToken: cancellationToken);
                throw new ForbiddenException(
                    $"o token não tem permissão read:value para {project.Name}/{environment.Name}");
            }
        }
        else
        {
            actor.RequireReadMetadata(project, environment.Name);
        }

        var secrets = await db.Secrets
            .AsNoTracking()
            .Where(s => s.EnvironmentId == environment.Id && s.IsActive)
            .OrderBy(s => s.Key)
            .ToListAsync(cancellationToken);

        if (!includeValues)
        {
            return secrets
                .Select(s => new SecretListItemDto(s.Key, s.CurrentVersion, s.IsActive, s.UpdatedAtUtc))
                .ToList();
        }

        var plainDataKey = dataKeys.GetPlainDataKey(environment);
        var items = new List<SecretListItemDto>(secrets.Count);
        foreach (var secret in secrets)
        {
            items.Add(new SecretListItemDto(
                secret.Key,
                secret.CurrentVersion,
                secret.IsActive,
                secret.UpdatedAtUtc,
                await DecryptSecretValueAsync(project, environment, secret, secret.CurrentVersion, plainDataKey, cancellationToken)));
        }

        await audit.LogAsync(
            AuditEvent.SecretRead,
            actor,
            project.Name,
            environment.Name,
            detail: $"listagem com valores ({items.Count} segredos)",
            sourceIp: actor.SourceIp,
            cancellationToken: cancellationToken);

        return items;
    }

    public async Task<SecretValueDto> GetAsync(
        string projectName,
        string environmentName,
        string key,
        int? version,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        var (project, environment) =
            await projects.ResolveEnvironmentOrThrowAsync(projectName, environmentName, cancellationToken);
        actor.RequireReadValue(project, environment.Name);

        var secret = await db.Secrets
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.EnvironmentId == environment.Id && s.Key == key, cancellationToken)
            ?? throw new NotFoundException($"segredo '{key}' não encontrado em {projectName}/{environmentName}");

        if (!secret.IsActive)
        {
            throw new NotFoundException(
                $"segredo '{key}' está revogado em {projectName}/{environmentName}");
        }

        var requestedVersion = version ?? secret.CurrentVersion;
        var versionRow = await db.SecretVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                v => v.SecretId == secret.Id && v.Version == requestedVersion,
                cancellationToken);

        if (versionRow is null || versionRow.RevokedAtUtc is not null)
        {
            throw new NotFoundException(
                $"versão {requestedVersion} do segredo '{key}' não encontrada ou revogada");
        }

        var plainDataKey = dataKeys.GetPlainDataKey(environment);
        var value = await DecryptSecretValueAsync(project, environment, secret, requestedVersion, plainDataKey, cancellationToken);

        await audit.LogAsync(
            AuditEvent.SecretRead,
            actor,
            project.Name,
            environment.Name,
            key,
            $"versão {requestedVersion} lida",
            actor.SourceIp,
            cancellationToken);

        return new SecretValueDto(key, requestedVersion, value, versionRow.CreatedAtUtc);
    }

    public async Task<IReadOnlyList<SecretVersionDto>> ListVersionsAsync(
        string projectName,
        string environmentName,
        string key,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        var (project, environment) =
            await projects.ResolveEnvironmentOrThrowAsync(projectName, environmentName, cancellationToken);
        actor.RequireReadMetadata(project, environment.Name);

        var secret = await db.Secrets
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.EnvironmentId == environment.Id && s.Key == key, cancellationToken)
            ?? throw new NotFoundException($"segredo '{key}' não encontrado em {projectName}/{environmentName}");

        var versions = await db.SecretVersions
            .AsNoTracking()
            .Where(v => v.SecretId == secret.Id)
            .OrderByDescending(v => v.Version)
            .ToListAsync(cancellationToken);

        return versions
            .Select(v => new SecretVersionDto(v.Version, v.CreatedAtUtc, v.CreatedBy, v.RevokedAtUtc is null))
            .ToList();
    }

    public async Task RevokeAsync(
        string projectName,
        string environmentName,
        string key,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        var (project, environment) =
            await projects.ResolveEnvironmentOrThrowAsync(projectName, environmentName, cancellationToken);
        actor.RequireWrite(project, environment.Name);

        var secret = await db.Secrets
            .SingleOrDefaultAsync(s => s.EnvironmentId == environment.Id && s.Key == key, cancellationToken)
            ?? throw new NotFoundException($"segredo '{key}' não encontrado em {projectName}/{environmentName}");

        if (secret.IsActive)
        {
            var now = time.GetUtcNow().UtcDateTime;
            secret.IsActive = false;
            secret.UpdatedAtUtc = now;

            var currentVersion = await db.SecretVersions
                .SingleOrDefaultAsync(v => v.SecretId == secret.Id && v.Version == secret.CurrentVersion, cancellationToken);
            if (currentVersion is not null)
            {
                currentVersion.RevokedAtUtc = now;
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        await audit.LogAsync(
            AuditEvent.SecretDelete,
            actor,
            project.Name,
            environment.Name,
            key,
            "segredo revogado (soft delete)",
            actor.SourceIp,
            cancellationToken);
    }

    public async Task<ExportResult> ExportAsync(
        string projectName,
        string environmentName,
        ExportFormat format,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        var (project, environment) =
            await projects.ResolveEnvironmentOrThrowAsync(projectName, environmentName, cancellationToken);
        actor.RequireReadValue(project, environment.Name);

        var secrets = await db.Secrets
            .AsNoTracking()
            .Where(s => s.EnvironmentId == environment.Id && s.IsActive)
            .OrderBy(s => s.Key)
            .ToListAsync(cancellationToken);

        var plainDataKey = dataKeys.GetPlainDataKey(environment);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var secret in secrets)
        {
            values[secret.Key] =
                await DecryptSecretValueAsync(project, environment, secret, secret.CurrentVersion, plainDataKey, cancellationToken);
        }

        await audit.LogAsync(
            AuditEvent.SecretRead,
            actor,
            project.Name,
            environment.Name,
            detail: $"exportação format={format.ToString().ToLowerInvariant()} ({values.Count} segredos)",
            sourceIp: actor.SourceIp,
            cancellationToken: cancellationToken);

        return format switch
        {
            ExportFormat.Env => new ExportResult("text/plain; charset=utf-8", EnvFileFormatter.Format(values)),
            ExportFormat.Json => new ExportResult("application/json; charset=utf-8", JsonExportFormatter.Format(values)),
            _ => throw new DomainValidationException($"formato de exportação inválido: {format}"),
        };
    }

    private async Task<string> DecryptSecretValueAsync(
        Project project,
        VaultEnvironment environment,
        SecretItem secret,
        int version,
        byte[] plainDataKey,
        CancellationToken cancellationToken)
    {
        var versionRow = await db.SecretVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                v => v.SecretId == secret.Id && v.Version == version,
                cancellationToken);

        if (versionRow is null || versionRow.RevokedAtUtc is not null)
        {
            throw new DecryptionFailedException("versão do segredo indisponível para leitura");
        }

        byte[] plain;
        try
        {
            var address = new SecretValueAddress(project.Id, environment.Id, secret.Key, version);
            plain = AesGcmCryptographer.Decrypt(plainDataKey, versionRow.EncryptedValue, address.ToAssociatedData());
        }
        catch (CryptographicException)
        {
            // Mensagem genérica: sem echo de qual registro falhou nem conteúdo relacionado.
            throw new DecryptionFailedException("falha ao descriptografar o valor do segredo");
        }

        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>Reconhece violação de UNIQUE tanto no SQLite (código 19) quanto no PostgreSQL (23505).</summary>
    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        return exception.InnerException switch
        {
            SqliteException { SqliteErrorCode: 19 } sqlite =>
                sqlite.Message.Contains("UNIQUE", StringComparison.Ordinal),
            PostgresException { SqlState: "23505" } => true,
            _ => false,
        };
    }
}
