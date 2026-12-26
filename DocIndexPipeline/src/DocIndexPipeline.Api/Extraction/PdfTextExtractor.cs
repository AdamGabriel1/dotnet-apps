using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace DocIndexPipeline.Extraction;

/// <summary>Extração página a página (processamento incremental, menor pico de memória).</summary>
public sealed class PdfTextExtractor : ITextExtractor
{
    public string FileType => "pdf";

    public async Task<ExtractionResult> ExtractAsync(string fullPath, CancellationToken ct)
    {
        var sb = new StringBuilder();
        int pages = 0;
        await Task.Run(() =>
        {
            using var doc = PdfDocument.Open(fullPath);
            pages = doc.NumberOfPages;
            for (var i = 1; i <= doc.NumberOfPages; i++)
            {
                ct.ThrowIfCancellationRequested();
                // Page.Text junta a página numa linha só, sem espaços: inútil para busca e diff.
                sb.AppendLine(ContentOrderTextExtractor.GetText(doc.GetPage(i)));
            }
        }, ct);
        return new ExtractionResult(sb.ToString(), pages);
    }
}
