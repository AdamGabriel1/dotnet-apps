using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SecretVault.Core.Options;
using Xunit;

namespace SecretVault.UnitTests.Options;

public class VaultOptionsValidatorTests
{
    private static (VaultOptions Options, VaultOptionsValidator Validator) Create(string? masterKey, string? rootToken = null)
    {
        var options = new VaultOptions { MasterKeyBase64 = masterKey, RootToken = rootToken };
        return (options, new VaultOptionsValidator());
    }

    [Fact]
    public void MasterKey_ausente_falha_com_instrucao_clara()
    {
        var (options, validator) = Create(null);

        var result = validator.Validate("Vault", options);

        result.Failed.Should().BeTrue();
        result.Failures!.First().Should().Contain("SECRETVAULT_MASTER_KEY");
    }

    [Fact]
    public void MasterKey_com_tamanho_errado_falha()
    {
        var shortKey = Convert.ToBase64String(new byte[16]);
        var (options, validator) = Create(shortKey);

        var result = validator.Validate("Vault", options);

        result.Failed.Should().BeTrue();
        result.Failures!.First().Should().Contain("256 bits");
    }

    [Fact]
    public void MasterKey_com_base64_invalido_falha()
    {
        var (options, validator) = Create("@@invalido@@");

        var result = validator.Validate("Vault", options);

        result.Failed.Should().BeTrue();
    }

    [Fact]
    public void MasterKey_valida_passa()
    {
        var key = Convert.ToBase64String(new byte[32]);
        var (options, validator) = Create(key);

        var result = validator.Validate("Vault", options);

        result.Failed.Should().BeFalse();
        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void RootToken_curto_falha()
    {
        var key = Convert.ToBase64String(new byte[32]);
        var (options, validator) = Create(key, rootToken: "sv_curto");

        var result = validator.Validate("Vault", options);

        result.Failed.Should().BeTrue();
        result.Failures!.First().Should().Contain("RootToken");
    }

    [Fact]
    public void GetMasterKeyBytes_retorna_exatamente_a_chave_configurada()
    {
        var key = Convert.ToBase64String(new byte[32]);
        var (options, _) = Create(key);

        options.GetMasterKeyBytes().Should().Equal(Convert.FromBase64String(key));
    }
}

public class ValidateOnStartBehaviorTests
{
    [Fact]
    public void Opcoes_com_masterkey_invalida_disparam_excecao_ao_resolver()
    {
        // O mesmo comportamento acionado por ValidateOnStart() no host:
        // IOptionsMonitor<T>.Get valida antes de materializar o valor.
        var services = new ServiceCollection();
        services.AddOptions<VaultOptions>()
            .Configure(options => options.MasterKeyBase64 = "curta-demais");
        services.AddSingleton<IValidateOptions<VaultOptions>, VaultOptionsValidator>();
        using var provider = services.BuildServiceProvider();

        var act = () => provider.GetRequiredService<IOptions<VaultOptions>>().Value;

        act.Should().Throw<OptionsValidationException>();
    }
}
