namespace DocIndexPipeline.Extraction;

public sealed record ExtractionResult(string Text, int? PageCount);

public interface ITextExtractor
{
    string FileType { get; }
    Task<ExtractionResult> ExtractAsync(string fullPath, CancellationToken ct);
}
