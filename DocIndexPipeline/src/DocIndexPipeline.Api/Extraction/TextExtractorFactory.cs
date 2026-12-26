namespace DocIndexPipeline.Extraction;

public sealed class TextExtractorFactory
{
    private readonly IReadOnlyDictionary<string, ITextExtractor> _map;

    public TextExtractorFactory(IEnumerable<ITextExtractor> extractors) =>
        _map = extractors.ToDictionary(e => e.FileType, StringComparer.OrdinalIgnoreCase);

    public ITextExtractor Get(string fileType) =>
        _map.TryGetValue(fileType, out var e)
            ? e
            : throw new NotSupportedException($"Tipo de arquivo '{fileType}' sem extrator registrado.");
}
