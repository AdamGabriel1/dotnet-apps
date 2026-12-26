using System.Security.Cryptography;
using FluentAssertions;
using SecretVault.Core.Cryptography;
using Xunit;

namespace SecretVault.UnitTests.Crypto;

/// <summary>
/// Envelope Encryption no nível criptográfico: a DEK é cifrada pela MasterKey
/// com AAD endereçado, e a rotação re-cifra a DEK com a nova chave — o texto
/// cifrado dos segredos (de baixo) não participa.
/// </summary>
public class EnvelopeAndRotationTests
{
    private static byte[] NewKey() => RandomNumberGenerator.GetBytes(AesGcmCryptographer.KeySizeBytes);

    private readonly byte[] _masterKey1 = NewKey();
    private readonly byte[] _masterKey2 = NewKey();

    private readonly DataKeyAddress _address = new(
        Guid.Parse("10000000-0000-0000-0000-000000000001"),
        Guid.Parse("20000000-0000-0000-0000-000000000002"));

    [Fact]
    public void Dek_cifrada_com_a_chave_atual_deve_ser_legivel_por_ela()
    {
        var dataKey = NewKey();

        var cipher = AesGcmCryptographer.Encrypt(_masterKey1, dataKey, _address.ToAssociatedData());

        AesGcmCryptographer.Decrypt(_masterKey1, cipher, _address.ToAssociatedData())
            .Should().Equal(dataKey);
    }

    [Fact]
    public void Dek_nao_pode_ser_lida_por_outra_masterkey()
    {
        var cipher = AesGcmCryptographer.Encrypt(_masterKey1, NewKey(), _address.ToAssociatedData());

        var act = () => AesGcmCryptographer.Decrypt(_masterKey2, cipher, _address.ToAssociatedData());

        act.Should().Throw<CryptographicException>();
    }

    [Fact]
    public void Rotacao_recifra_a_dek_e_preserva_o_conteudo()
    {
        var dataKey = NewKey();
        var oldCipher = AesGcmCryptographer.Encrypt(_masterKey1, dataKey, _address.ToAssociatedData());

        // rotação: decifra com a chave antiga, re-cifra com a nova (mesmo AAD)
        var plain = AesGcmCryptographer.Decrypt(_masterKey1, oldCipher, _address.ToAssociatedData());
        var newCipher = AesGcmCryptographer.Encrypt(_masterKey2, plain, _address.ToAssociatedData());

        AesGcmCryptographer.Decrypt(_masterKey2, newCipher, _address.ToAssociatedData())
            .Should().Equal(dataKey, "a rotação da MasterKey não altera a DEK em si");

        var act = () => AesGcmCryptographer.Decrypt(_masterKey1, newCipher, _address.ToAssociatedData());
        act.Should().Throw<CryptographicException>("a DEK re-cifrada não é mais legível pela chave antiga");
    }

    [Fact]
    public void Aad_da_dek_e_blindado_ao_par_projeto_ambiente()
    {
        var dataKey = NewKey();
        var cipher = AesGcmCryptographer.Encrypt(_masterKey1, dataKey, _address.ToAssociatedData());

        var outroAmbiente = new DataKeyAddress(_address.ProjectId, Guid.NewGuid());
        var act = () => AesGcmCryptographer.Decrypt(
            _masterKey1, cipher, outroAmbiente.ToAssociatedData());

        act.Should().Throw<CryptographicException>(
            "cifrar a DEK de um ambiente e reutilizá-la em outro é impossível por construção");
    }

    [Fact]
    public void MasterKeyRegistry_promove_a_nova_e_mantem_a_anterior_ativa()
    {
        var registry = CreateRegistry(_masterKey1);
        registry.Current.Should().Equal(_masterKey1);
        registry.ActiveKeys.Should().HaveCount(1);

        registry.Promote(_masterKey2);

        registry.Current.Should().Equal(_masterKey2);
        registry.ActiveKeys.Should().HaveCount(2);
        registry.ActiveKeys[0].Should().Equal(_masterKey2, "a chave de cifragem vem primeiro");
        registry.ActiveKeys[1].Should().Equal(_masterKey1, "a anterior permanece para decifrar na janela de rotação");
    }

    [Fact]
    public void MasterKeyRegistry_rejeita_nova_chave_com_tamanho_errado()
    {
        var registry = CreateRegistry(_masterKey1);

        var act = () => registry.Promote(new byte[16]);

        act.Should().Throw<ArgumentException>();
    }

    private static MasterKeyRegistry CreateRegistry(byte[] key)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new SecretVault.Core.Options.VaultOptions
        {
            MasterKeyBase64 = Convert.ToBase64String(key),
        });
        return new MasterKeyRegistry(options);
    }
}
