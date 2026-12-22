using Microsoft.Extensions.Options;
using SecretVault.Core.Cryptography;

namespace SecretVault.Core.Options;

/// <summary>
/// Validador acoplado ao IOptionsMonitor para garantir fail-fast no startup
/// (ValidateOnStart): sem MasterKey ou com MasterKey fora do tamanho, o
/// processo não sobe.
/// </summary>
public sealed class VaultOptionsValidator : IValidateOptions<VaultOptions>
{
    public ValidateOptionsResult Validate(string? name, VaultOptions options)
    {
        var failures = new List<string>();

        try
        {
            _ = MasterKeyCodec.Decode(options.MasterKeyBase64);
        }
        catch (SecretVault.Core.Exceptions.DomainValidationException ex)
        {
            failures.Add(ex.Message);
        }

        if (options.RootToken is { } rootToken && rootToken.Trim().Length < 16)
        {
            failures.Add(
                "Vault:RootToken deve ter pelo menos 16 caracteres. Gere um com: printf 'sv_%s' \"$(openssl rand -base64 24)\".");
        }

        return failures.Count > 0
            ? ValidateOptionsResult.Fail(failures)
            : ValidateOptionsResult.Success;
    }
}
