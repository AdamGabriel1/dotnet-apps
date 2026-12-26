using System.Security.Cryptography;
using FluentAssertions;
using SecretVault.Core.Cryptography;
using Xunit;

namespace SecretVault.UnitTests.Crypto;

public class AesGcmCryptographerTests
{
    private static readonly byte[] Key = Convert.FromBase64String("YWJjZGVmZ2hpamtsbW5vcHFyc3R1dnd4eXoxMjM0NTY=");

    private static byte[] Aad => "secretvault/test/v1"u8.ToArray();

    [Fact]
    public void Roundtrip_preserva_o_texto_puro()
    {
        var plaintext = "postgresql://app:s3cr3t@db:5432/prod"u8.ToArray();

        var blob = AesGcmCryptographer.Encrypt(Key, plaintext, Aad);
        var decrypted = AesGcmCryptographer.Decrypt(Key, blob, Aad);

        decrypted.Should().Equal(plaintext);
        blob.Should().HaveCount(plaintext.Length + AesGcmCryptographer.BlobOverheadBytes);
    }

    [Fact]
    public void Nonce_aleatorio_produz_blobs_distintos_para_o_mesmo_conteudo()
    {
        var plaintext = "mesma mensagem"u8.ToArray();

        var first = AesGcmCryptographer.Encrypt(Key, plaintext, Aad);
        var second = AesGcmCryptographer.Encrypt(Key, plaintext, Aad);

        first.Should().NotEqual(second, "o nonce de 12 bytes é aleatório a cada cifragem");
    }

    [Fact]
    public void Tampering_no_ciphertext_deve_ser_detectado_pela_tag()
    {
        var blob = AesGcmCryptographer.Encrypt(Key, "valor original"u8.ToArray(), Aad);
        blob[^17] ^= 0x01; // inverte um bit do ciphertext (última posição antes da tag)

        var act = () => AesGcmCryptographer.Decrypt(Key, blob, Aad);

        act.Should().Throw<CryptographicException>("GCM é criptografia autenticada");
    }

    [Fact]
    public void Tampering_na_tag_deve_ser_detectado()
    {
        var blob = AesGcmCryptographer.Encrypt(Key, "valor original"u8.ToArray(), Aad);
        blob[^1] ^= 0xFF; // inverte um byte da tag

        var act = () => AesGcmCryptographer.Decrypt(Key, blob, Aad);

        act.Should().Throw<CryptographicException>();
    }

    [Fact]
    public void Aad_diferente_nao_decifra_o_mesmo_blob()
    {
        var blob = AesGcmCryptographer.Encrypt(Key, "valor blidado"u8.ToArray(), Aad);

        var act = () => AesGcmCryptographer.Decrypt(Key, blob, "secretvault/outro/v1"u8.ToArray());

        act.Should().Throw<CryptographicException>(
            "o AAD blinda o ciphertext ao contexto; rellocar o blob para outro registro falha");
    }

    [Fact]
    public void Blob_truncado_e_rejeitado_com_ArgumentException()
    {
        var act = () => AesGcmCryptographer.Decrypt(Key, [1, 2, 3], Aad);

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(64)]
    public void Chave_com_tamanho_errado_e_rejeitada(int tamanho)
    {
        var wrongKey = new byte[tamanho];

        var act = () => AesGcmCryptographer.Encrypt(wrongKey, "x"u8.ToArray(), Aad);

        act.Should().Throw<ArgumentException>($"chave deve ter exatamente {AesGcmCryptographer.KeySizeBytes} bytes");
    }

    [Fact]
    public void Texto_vazio_e_cifrado_com_sucesso()
    {
        var blob = AesGcmCryptographer.Encrypt(Key, [], Aad);
        var decrypted = AesGcmCryptographer.Decrypt(Key, blob, Aad);

        decrypted.Should().BeEmpty();
    }
}
