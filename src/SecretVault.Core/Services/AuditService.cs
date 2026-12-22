using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SecretVault.Core.Contracts;
using SecretVault.Core.Data;
using SecretVault.Core.Domain;

namespace SecretVault.Core.Services;

public interface IAuditService
{
    /// <summary>Grava um evento. Nunca lança: a auditoria não pode derrubar a operação, nem vice-versa.</summary>
    Task LogAsync(
        AuditEvent @event,
        ActorContext? actor,
        string? projectName = null,
        string? environmentName = null,
        string? secretKey = null,
        string? detail = null,
        string? sourceIp = null,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AuditEntryDto>> QueryAsync(AuditQuery query, CancellationToken cancellationToken);
}

/// <summary>
/// Trilha de auditoria append-only. O Detail carrega apenas metadados —
/// valores de segredos, tokens e chaves jamais passam por aqui.
/// </summary>
public sealed class AuditService(VaultDbContext db, TimeProvider time, ILogger<AuditService> logger) : IAuditService
{
    public async Task LogAsync(
        AuditEvent @event,
        ActorContext? actor,
        string? projectName = null,
        string? environmentName = null,
        string? secretKey = null,
        string? detail = null,
        string? sourceIp = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            db.AuditLogs.Add(new AuditLog
            {
                OccurredAtUtc = time.GetUtcNow().UtcDateTime,
                Event = @event,
                ProjectName = projectName,
                EnvironmentName = environmentName,
                SecretKey = secretKey,
                ActorId = actor?.TokenId?.ToString("N") ?? (actor is null ? "anonymous" : null),
                ActorLabel = actor?.Label,
                SourceIp = sourceIp ?? actor?.SourceIp,
                Detail = detail,
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Auditoria é best-effort na gravação, mas a falha precisa ser visível nos logs.
            logger.LogError(ex, "falha ao gravar evento de auditoria {AuditEvent}", AuditEventNames.ToWireName(@event));
        }
    }

    public async Task<PagedResult<AuditEntryDto>> QueryAsync(
        AuditQuery query,
        CancellationToken cancellationToken)
    {
        var page = Math.Max(query.Page, 1);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);

        var entries = db.AuditLogs.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Project))
        {
            entries = entries.Where(a => a.ProjectName == query.Project);
        }

        if (!string.IsNullOrWhiteSpace(query.Environment))
        {
            entries = entries.Where(a => a.EnvironmentName == query.Environment);
        }

        if (!string.IsNullOrWhiteSpace(query.SecretKey))
        {
            entries = entries.Where(a => a.SecretKey == query.SecretKey);
        }

        if (query.ActorTokenId is { } tokenId)
        {
            entries = entries.Where(a => a.ActorId == tokenId.ToString("N"));
        }

        if (query.FromUtc is { } from)
        {
            entries = entries.Where(a => a.OccurredAtUtc >= from);
        }

        if (query.ToUtc is { } to)
        {
            entries = entries.Where(a => a.OccurredAtUtc <= to);
        }

        var total = await entries.LongCountAsync(cancellationToken);
        var items = await entries
            .OrderByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var dtos = items.Select(a => new AuditEntryDto(
            a.Id,
            a.OccurredAtUtc,
            AuditEventNames.ToWireName(a.Event),
            a.ProjectName,
            a.EnvironmentName,
            a.SecretKey,
            a.ActorId,
            a.ActorLabel,
            a.SourceIp,
            a.Detail)).ToList();

        var totalPages = (int)Math.Ceiling(total / (double)pageSize);
        return new PagedResult<AuditEntryDto>(dtos, page, pageSize, total, totalPages);
    }
}
