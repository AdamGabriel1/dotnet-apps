using System.Security.Cryptography;
using SecretVault.Core.Cryptography;
using SecretVault.Core.Domain;
using SecretVault.Core.Exceptions;

namespace SecretVault.Core.Services;

public interface IDataKeyService
{
    /// <summary>Decifra a DEK do ambiente com as MasterKeys ativas (atual + anterior na janela de rotação).</summary>
    byte[] GetPlainDataKey(VaultEnvironment environment);

    /// <summary>Cifra uma DEK com a MasterKey atual e devolve o blob em Base64.</summary>
    string EncryptDataKey(byte[] plainDataKey, DataKeyAddress address);
}

/// <summary>Ponto único de (de)cifragem das DEKs — Envelope Encryption.</summary>
public sealed class DataKeyService(IMasterKeyRegistry masterKeys) : IDataKeyService
{
    public byte[] GetPlainDataKey(VaultEnvironment environment)
    {
        var cipher = Convert.FromBase64String(environment.DataKeyCipherBase64);
        var address = new DataKeyAddress(environment.ProjectId, environment.Id);

        foreach (var masterKey in masterKeys.ActiveKeys)
        {
            try
            {
                return AesGcmCryptographer.Decrypt(masterKey, cipher, address.ToAssociatedData());
            }
            catch (CryptographicException)
            {
                // Janela de rotação: a DEK ainda pode estar cifrada com a chave
                // anterior — tenta a próxima chave ativa.
            }
        }

        throw new DecryptionFailedException(
            "não foi possível decifrar a DataKey do ambiente (MasterKey incompatível com a chave armazenada)");
    }

    public string EncryptDataKey(byte[] plainDataKey, DataKeyAddress address) =>
        Convert.ToBase64String(
            AesGcmCryptographer.Encrypt(masterKeys.Current, plainDataKey, address.ToAssociatedData()));
}
