using Xunit;
using DocIndexPipeline.Extraction;
using FluentAssertions;

namespace DocIndexPipeline.UnitTests;

public sealed class CsvTextExtractorTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    public CsvTextExtractorTests() => Directory.CreateDirectory(_tempDir);

    [Theory]
    [InlineData("nome;valor;data\na;1;2026-01-01", ';')]
    [InlineData("nome,valor,data\na,1,2026-01-01", ',')]
    [InlineData("nome\tvalor\tdata\na\t1\tx", '\t')]
    [InlineData("nome|valor|data\na|1|x", '|')]
    public void DetectDelimiter_Deve_Identificar_Delimitador_Correto(string header, char expected)
    {
        CsvTextExtractor.DetectDelimiter(header.Split('\n')[0]).Should().Be(expected);
    }

    [Fact]
    public async Task ExtractAsync_Deve_Preservar_Campos_Com_Aspas_E_Contar_Linhas()
    {
        var path = Path.Combine(_tempDir, "relatorio.csv");
        await File.WriteAllTextAsync(path, "titulo;valor\n\"relatorio;anual\";100\nv2;200\n");

        var extractor = new CsvTextExtractor(
            Microsoft.Extensions.Options.Options.Create(new DocIndexPipeline.Options.IngestOptions()));
        var result = await extractor.ExtractAsync(path, CancellationToken.None);

        result.PageCount.Should().Be(3); // linhas processadas
        result.Text.Should().Contain("relatorio;anual;100");
        result.Text.Should().Contain("v2;200");
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* melhor esforço */ }
    }
}
