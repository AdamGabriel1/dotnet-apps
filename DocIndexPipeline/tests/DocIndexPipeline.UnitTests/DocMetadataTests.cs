using DocIndexPipeline.Domain;
using DocIndexPipeline.Services;
using FluentAssertions;
using Xunit;

namespace DocIndexPipeline.UnitTests;

public sealed class DocMetadataTests
{
    [Fact]
    public void Numero_Com_Ano_E_Separado_E_Data_Completa_O_Ano()
    {
        DocMetadata.Parse("LEI", "014/2019", null, null, "  Gabinete  ")
            .Should().Be(new DocMetadata("lei", "014", 2019, null, "Gabinete"));
        DocMetadata.Parse("ata", null, null, "2024-03-12", null)!.Ano.Should().Be(2024);
        DocMetadata.Parse("", " ", null, null, "").Should().BeNull();
    }

    [Theory]
    [InlineData("contrato", null, null, null)]
    [InlineData("lei", "abc", null, null)]
    [InlineData("lei", "14/2019", "2020", null)]
    [InlineData("lei", "../14", null, null)]
    [InlineData("lei", null, "19", null)]
    [InlineData("ata", null, null, "2024-02-30")]
    public void Entrada_Invalida_E_Recusada(string tipo, string? numero, string? ano, string? data) =>
        FluentActions.Invoking(() => DocMetadata.Parse(tipo, numero, ano, data, null)).Should().Throw<FormatException>();

    [Theory]
    [InlineData("Lei nº 014-2019.pdf", "lei", "014", 2019, null)]
    [InlineData("DECRETO_7_de_2020_retificado.docx", "decreto", "7", 2020, null)]
    [InlineData("ata-2024-03-12.docx", "ata", null, 2024, "2024-03-12")]
    [InlineData("relatorio 12-2019.pdf", null, null, null, null)]
    [InlineData("leitura-12-2019.pdf", null, null, null, null)]
    public void Nome_Do_Arquivo_Classifica(string nome, string? tipo, string? numero, int? ano, string? data) =>
        DocMetadata.FromFileName(nome).Should().Be(new DocMetadata(tipo, numero, ano, data, null));

    [Fact]
    public void Chave_Ignora_Zeros_E_Usa_Setor_So_Onde_A_Numeracao_Se_Repete()
    {
        new DocMetadata("lei", "14", 2019, null, "Câmara").Key.Should().Be("lei-014-2019");
        new DocMetadata("lei", "0.014", 2019, null, null).Key.Should().Be("lei-014-2019");
        new DocMetadata("memorando", "3", 2024, null, "Saúde Pública").Key.Should().Be("memorando-003-2024-saude-publica");
        new DocMetadata("outro", "3", 2024, null, null).Key.Should().BeNull();
    }

    [Fact]
    public void Busca_Livre_Vira_Fts_Segura()
    {
        PortalService.BuildFts("lei 14/2019 - \"x").Should().Be("\"lei\" * AND (\"14/2019\" * OR \"014/2019\" *) AND \"\"\"x\" *");
        PortalService.BuildFts(" - ").Should().BeNull();
    }

    [Fact]
    public void Frontmatter_Aceita_As_Formas_Comuns()
    {
        var f = VaultService.FrontMatter("---\nid: \"a:b\"\nano: 2019\ntags: [x, \"y z\"]\nalias:\n  - um\n  - dois\n---\n# T\nid: fora\n");
        f["id"].Should().Equal("a:b");
        f["tags"].Should().Equal("x", "y z");
        f["alias"].Should().Equal("um", "dois");
        VaultService.FrontMatter("# sem\n---\nid: x\n---\n").Should().BeEmpty();
    }
}
