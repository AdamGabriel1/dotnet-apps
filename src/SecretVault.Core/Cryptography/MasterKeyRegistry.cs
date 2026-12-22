using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using SecretVault.Core.Exceptions;
using SecretVault.Core.Options;

namespace SecretVault.Core.Cryptography;

/// <summary>
/// Codificação/validação da MasterKey: sempre 32 bytes (256 bits) em Base64.
/// Centralizada aqui para que a validação no startup e na rotação usem
/// exatamente a mesma regra.
/// </summary>
public static class MasterKeyCodec
{
    public const int KeySizeBytes = AesGcmCryptographer.KeySizeBytes;

    /// <summary>
    /// Decodifica uma MasterKey em Base64, validando o tamanho (32 bytes).
    /// Não decora mensagens de erro com material da chave.
    /// </summary>
    public static byte[] Decode(string? base64Key)
    {
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            throw new DomainValidationException(
                "MasterKey ausente. Gere uma com: openssl rand -base64 32 e informe via SECRETVAULT_MASTER_KEY.");
        }

        byte[] key;
        try
        {
            key = Convert.FromBase64String(base64Key.Trim());
        }
        catch (FormatException)
        {
            throw new DomainValidationException(
                "MasterKey inválida: o valor deve ser 32 bytes codificados em Base64 (ex.: openssl rand -base64 32).");
        }

        if (key.Length != KeySizeBytes)
        {
            throw new DomainValidationException(
                $"MasterKey inválida: esperados {KeySizeBytes} bytes (256 bits), recebidos {key.Length}.");
        }

        return key;
    }
}

/// <summary>Estado da(s) MasterKey(s) em memória, com suporte a rotação atômica.</summary>
public interface IMasterKeyRegistry
{
    /// <summary>Chave usada para cifrar (sempre a mais recente).</summary>
    byte[] Current { get; }

    /// <summary>Chaves aceitas para decifrar: [atual, anterior?]. A anterior continua ativa
    /// na janela de rotação, então leituras concorrentes a um commit não falham.</summary>
    IReadOnlyList<byte[]> ActiveKeys { get; }

    /// <summary>Promove <paramref name="newKey"/> a chave atual, mantendo a antiga como gracetime.</summary>
    void Promote(byte[] newKey);
}

/// <summary>Implementação thread-safe da troca de MasterKey.</summary>
public sealed class MasterKeyRegistry : IMasterKeyRegistry
{
    private readonly object _gate = new();
    private byte[] _current;
    private byte[]? _previous;

    public MasterKeyRegistry(IOptions<VaultOptions> options)
    {
        _current = options.Value.GetMasterKeyBytes();
    }

    public byte[] Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public IReadOnlyList<byte[]> ActiveKeys
    {
        get
        {
            lock (_gate)
            {
                return _previous is null ? [_current] : [_current, _previous];
            }
        }
    }

    public void Promote(byte[] newKey)
    {
        if (newKey is null || newKey.Length != MasterKeyCodec.KeySizeBytes)
        {
            throw new ArgumentException("a nova MasterKey deve ter 32 bytes.", nameof(newKey));
        }

        lock (_gate)
        {
            _previous = _current;
            _current = newKey;
        }
    }
}
