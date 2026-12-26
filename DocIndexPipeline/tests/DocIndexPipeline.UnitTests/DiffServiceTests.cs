using Xunit;
using DocIndexPipeline.Services;
using FluentAssertions;

namespace DocIndexPipeline.UnitTests;

public sealed class DiffServiceTests
{
    [Fact]
    public void Compute_Deve_Detectar_Linhas_Adicionadas_E_Removidas()
    {
        var oldLines = new[] { "linha1", "linha2", "linha3" };
        var newLines = new[] { "linha1", "linha2-alterada", "linha3", "linha4" };

        var result = DiffService.Compute("v1", "v2", oldLines, newLines);

        result.Added.Should().Be(2);      // "linha2-alterada" + "linha4"
        result.Removed.Should().Be(1);    // "linha2"
        result.Lines.Where(l => l.Type == "-").Select(l => l.Text).Should().Equal("linha2");
        result.Lines.Where(l => l.Type == "+").Select(l => l.Text).Should().Equal("linha2-alterada", "linha4");
        result.Lines.Where(l => l.Type == " ").Should().HaveCount(2);
    }

    [Fact]
    public void Compute_Deve_Retornar_Vazio_Para_Arquivos_Iguais()
    {
        var lines = new[] { "a", "b" };
        var result = DiffService.Compute("v1", "v2", lines, lines);
        result.Added.Should().Be(0);
        result.Removed.Should().Be(0);
        result.Lines.Should().OnlyContain(l => l.Type == " ");
    }

    [Fact]
    public void Compute_Fallback_Para_Entradas_Grandes_Deve_Completar()
    {
        var oldLines = Enumerable.Repeat("x", 3000).ToArray();
        var newLines = Enumerable.Repeat("x", 3000).Append("novo").ToArray();

        var result = DiffService.Compute("v1", "v2", oldLines, newLines);

        result.Added.Should().Be(1);
        result.Lines.Should().Contain(l => l.Type == "+" && l.Text == "novo");
    }
}
