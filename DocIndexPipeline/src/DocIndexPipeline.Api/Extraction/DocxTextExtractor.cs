using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace DocIndexPipeline.Extraction;

/// <summary>Streaming de parágrafos via OpenXml SDK (sem Materialization do documento inteiro).</summary>
public sealed class DocxTextExtractor : ITextExtractor
{
    public string FileType => "docx";

    public async Task<ExtractionResult> ExtractAsync(string fullPath, CancellationToken ct)
    {
        var sb = new StringBuilder();
        await Task.Run(() =>
        {
            using var word = WordprocessingDocument.Open(fullPath, false);
            var body = word.MainDocumentPart?.Document?.Body;
            if (body is null) return;
            foreach (var p in body.Descendants<Paragraph>())
            {
                ct.ThrowIfCancellationRequested();
                var text = string.Concat(p.Descendants<Text>().Select(t => t.Text));
                if (!string.IsNullOrWhiteSpace(text)) sb.AppendLine(text);
            }
        }, ct);
        return new ExtractionResult(sb.ToString(), null);
    }
}
