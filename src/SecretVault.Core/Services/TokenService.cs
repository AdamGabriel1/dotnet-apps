using Microsoft.EntityFrameworkCore;
using SecretVault.Core.Contracts;
using SecretVault.Core.Cryptography;
using SecretVault.Core.Data;
using SecretVault.Core.Domain;
using SecretVault.Core.Exceptions;

namespace SecretVault.Core.Services;

public interface ITokenService
{
    Task<TokenCreatedDto> CreateAsync(
        CreateTokenRequest request, ActorContext actor, CancellationToken cancellationToken);

    Task RevokeAsync(Guid tokenId, ActorContext actor, CancellationToken cancellationToken);

    /// <summary>Lista os metadados de todos os tokens, do mais novo ao mais antigo. Requer admin.</summary>
    Task<IReadOnlyList<TokenListItemDto>> ListAsync(ActorContext actor, CancellationToken cancellationToken);

    /// <summary>
    /// Valida o token (hash em tempo constante) e devolve o ator escopado, ou
    /// null se inválido/revogado/expirado.
    /// </summary>
    Task<ActorContext?> AuthenticateAsync(
        string plainToken, string? sourceIp, CancellationToken cancellationToken);

    /// <summary>Garante que o token raiz da variável de ambiente exista (e sincroniza o hash em caso de troca).</summary>
    Task EnsureRootTokenAsync(string? rootToken, CancellationToken cancellationToken);
}

/// <summary>
/// Ciclo de vida dos tokens: criação escopada, revogação imediata e
/// autenticação com comparação em tempo constante.
/// </summary>
public sealed class TokenService(
    VaultDbContext db,
    IAuditService audit,
    TimeProvider time) : ITokenService
{
    public async Task<TokenCreatedDto> CreateAsync(
        CreateTokenRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        actor.RequireAdmin();

        Guid? projectId = null;
        if (request.Project is not null)
        {
            var project = await db.Projects.AsNoTracking()
                .SingleOrDefaultAsync(p => p.Name == request.Project, cancellationToken)
                ?? throw new NotFoundException($"projeto '{request.Project}' não encontrado");

            projectId = project.Id;

            if (request.Environment is not null)
            {
                var environmentExists = await db.Environments.AsNoTracking()
                    .AnyAsync(
                        e => e.ProjectId == project.Id && e.Name == request.Environment,
                        cancellationToken);
                if (!environmentExists)
                {
                    throw new DomainValidationException(
                        $"o projeto '{request.Project}' não possui o ambiente '{request.Environment}'");
                }
            }
        }

        var generated = TokenGenerator.Generate();

        var token = new AccessToken
        {
            Name = string.IsNullOrWhiteSpace(request.Name) ? $"token-{DateTime.UtcNow:yyyyMMddHHmmss}" : request.Name.Trim(),
            TokenHashBase64 = generated.HashBase64,
            TokenPrefix = generated.LookupPrefix,
            ProjectId = projectId,
            EnvironmentName = request.Environment,
            CanReadMetadata = request.ReadMetadata,
            CanReadValue = request.ReadValue,
            CanWrite = request.Write,
            IsAdmin = request.Admin,
            CreatedAtUtc = time.GetUtcNow().UtcDateTime,
            ExpiresAtUtc = request.ExpiresAtUtc,
        };

        db.AccessTokens.Add(token);
        await db.SaveChangesAsync(cancellationToken);

        var permissions = new TokenPermissionsDto(request.ReadMetadata, request.ReadValue, request.Write, request.Admin);
        var expiresAt = request.ExpiresAtUtc?.ToString("yyyy-MM-ddTHH:mm:ssZ") ?? "nunca";
        await audit.LogAsync(
            AuditEvent.TokenCreated,
            actor,
            request.Project,
            request.Environment,
            detail: $"permissões={permissions.ReadMetadata}/{permissions.ReadValue}/{permissions.Write}/{permissions.Admin}; expira={expiresAt}",
            sourceIp: actor.SourceIp,
            cancellationToken: cancellationToken);

        return new TokenCreatedDto(
            token.Id,
            token.Name,
            request.Project,
            request.Environment,
            permissions,
            request.ExpiresAtUtc,
            generated.PlainToken); // exibido uma única vez; nunca persistido em texto plano
    }

    public async Task RevokeAsync(
        Guid tokenId,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        actor.RequireAdmin();

        var token = await db.AccessTokens
            .SingleOrDefaultAsync(t => t.Id == tokenId, cancellationToken)
            ?? throw new NotFoundException($"token {tokenId} não encontrado");

        if (token.IsRoot)
        {
            throw new ForbiddenException(
                "o token raiz é gerenciado pela variável de ambiente SECRETVAULT_ROOT_TOKEN e não pode ser revogado pela API");
        }

        if (token.RevokedAtUtc is null)
        {
            token.RevokedAtUtc = time.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(cancellationToken);
        }

        await audit.LogAsync(
            AuditEvent.TokenRevoked,
            actor,
            detail: $"token revogado: {tokenId:N}",
            sourceIp: actor.SourceIp,
            cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyList<TokenListItemDto>> ListAsync(
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        actor.RequireAdmin();

        return await db.AccessTokens.AsNoTracking()
            .OrderByDescending(t => t.CreatedAtUtc)
            .Select(t => new TokenListItemDto(
                t.Id,
                t.Name,
                db.Projects.Where(p => p.Id == t.ProjectId).Select(p => p.Name).FirstOrDefault(),
                t.EnvironmentName,
                new TokenPermissionsDto(t.CanReadMetadata, t.CanReadValue, t.CanWrite, t.IsAdmin),
                t.IsRoot,
                t.CreatedAtUtc,
                t.ExpiresAtUtc,
                t.RevokedAtUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<ActorContext?> AuthenticateAsync(
        string plainToken,
        string? sourceIp,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(plainToken))
        {
            return null;
        }

        var lookupPrefix = TokenGenerator.LookupPrefixFor(plainToken);
        var candidates = await db.AccessTokens
            .AsNoTracking()
            .Where(t => t.TokenPrefix == lookupPrefix)
            .ToListAsync(cancellationToken);

        AccessToken? matched = null;
        foreach (var candidate in candidates)
        {
            if (TokenGenerator.VerifyHash(plainToken, candidate.TokenHashBase64))
            {
                matched = candidate;
                break;
            }
        }

        if (matched is null)
        {
            return null;
        }

        var now = time.GetUtcNow().UtcDateTime;
        if (matched.RevokedAtUtc is not null ||
            (matched.ExpiresAtUtc is { } expiresAt && expiresAt <= now))
        {
            return null;
        }

        var isAdmin = matched.IsAdmin || matched.IsRoot;
        return new ActorContext
        {
            TokenId = matched.Id,
            Label = matched.IsRoot ? "root" : (matched.Name.Length == 0 ? $"token-{matched.Id:N}" : matched.Name),
            IsRoot = matched.IsRoot,
            IsAdmin = isAdmin,
            ProjectId = matched.ProjectId,
            EnvironmentName = matched.EnvironmentName,
            CanReadMetadata = matched.CanReadMetadata || isAdmin,
            CanReadValue = matched.CanReadValue || isAdmin,
            CanWrite = matched.CanWrite || isAdmin,
            SourceIp = sourceIp,
        };
    }

    public async Task EnsureRootTokenAsync(string? rootToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rootToken))
        {
            return;
        }

        rootToken = rootToken.Trim();

        var hash = TokenGenerator.Hash(rootToken);
        var prefix = TokenGenerator.LookupPrefixFor(rootToken);

        var root = await db.AccessTokens.FirstOrDefaultAsync(t => t.IsRoot, cancellationToken);
        if (root is null)
        {
            db.AccessTokens.Add(new AccessToken
            {
                Name = "root",
                TokenHashBase64 = hash,
                TokenPrefix = prefix,
                IsAdmin = true,
                IsRoot = true,
                CanReadMetadata = true,
                CanReadValue = true,
                CanWrite = true,
                CreatedAtUtc = time.GetUtcNow().UtcDateTime,
            });
        }
        else if (root.TokenHashBase64 != hash)
        {
            // SECRETVAULT_ROOT_TOKEN foi trocado no ambiente — sincroniza.
            root.TokenHashBase64 = hash;
            root.TokenPrefix = prefix;
            root.RevokedAtUtc = null;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
