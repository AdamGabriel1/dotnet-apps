using System.ComponentModel.DataAnnotations;

namespace DocIndexPipeline.Options;

public sealed class IngestOptions
{
    public const string SectionName = "Ingest";

    [Range(1024, long.MaxValue)]
    public long MaxFileSizeBytes { get; set; } = 25L * 1024 * 1024;

    [MinLength(1)]
    public string[] AllowedExtensions { get; set; } = [".pdf", ".docx", ".csv"];

    [Required]
    public string StoragePath { get; set; } = "storage";

    [Required]
    public string AuthorizedDirectory { get; set; } = "incoming";

    [Range(1, 10_000_000)]
    public int MaxCsvRows { get; set; } = 100_000;
}
