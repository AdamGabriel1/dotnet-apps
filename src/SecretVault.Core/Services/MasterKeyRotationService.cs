using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SecretVault.Core.Cryptography;
using SecretVault.Core.Data;
using SecretVault.Core.Domain;
using SecretVault.Core.Exceptions;

namespace SecretVault.Core.Services;

public interface IMasterKeyRotationService
{
    /// <summary>
    /// Re-cifra TODAS as DataKeys com a nova MasterKey, de forma atômica
    /// (transação única). Os valores dos segredos não são tocados — essa é a
    /// grande vantagem do Envelope Encryption. Devolve o número de DEKs
    /// re-cifradas.
    /// </summary>
    Task<int> RotateAsync(string newMasterKeyBase64, ActorContext actor, CancellationToken cancellationToken);
}

/// <summary>
/// Rotação da MasterKey. Ordem das operações (ininterruptível):
/// 1. valida a nova chave;
/// 2. decifra cada DEK com as chaves ativas e re-cifra com a nova — tudo
///    dentro de UMA transação;
/// 3. só depois do commit promove a nova chave no IMasterKeyRegistry
///    (a anterior permanece ativa como gracetime de decifragem).
/// </summary>
public sealed class MasterKeyRotationService(
    VaultDbContext db,
    IMasterKeyRegistry masterKeys,
    IDataKeyService dataKeys,
    IAuditService audit) : IMasterKeyRotationService
{
    private readonly SemaphoreSlim _rotationGate = new(1, 1);

    public async Task<int> RotateAsync(
        string newMasterKeyBase64,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        var newKey = MasterKeyCodec.Decode(newMasterKeyBase64);

        // Comparação em tempo constante para evitar oráculos sobre a chave atual.
        if (CryptographicOperations.FixedTimeEquals(newKey, masterKeys.Current))
        {
            throw new DomainValidationException("a nova MasterKey deve ser diferente da atual");
        }

        await _rotationGate.WaitAsync(cancellationToken);
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var environments = await db.Environments.ToListAsync(cancellationToken);
            foreach (var environment in environments)
            {
                var plainDataKey = dataKeys.GetPlainDataKey(environment);
                var address = new DataKeyAddress(environment.ProjectId, environment.Id);
                environment.DataKeyCipherBase64 = dataKeys.EncryptDataKey(plainDataKey, address);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            // Ponto de não retorno: a partir daqui a nova chave é a corrente.
            masterKeys.Promote(newKey);

            await audit.LogAsync(
                AuditEvent.KeyRotated,
                actor,
                detail: $"{environments.Count} DataKeys re-cifradas; segredos não foram re-cifrados",
                sourceIp: actor.SourceIp,
                cancellationToken: cancellationToken);

            return environments.Count;
        }
        finally
        {
            _rotationGate.Release();
        }
    }
}
