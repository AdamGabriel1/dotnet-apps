namespace DocIndexPipeline.Domain;

public static class Statuses
{
    public const string Pending    = "Pending";
    public const string Processing = "Processing";
    public const string Indexed    = "Indexed";
    public const string Duplicate  = "Duplicate";
    public const string Failed     = "Failed";
}

public sealed class Batch
{
    public string Id { get; set; } = "";
    public string Status { get; set; } = Statuses.Pending;
    public int Total { get; set; }
    public string CreatedAt { get; set; } = "";
}

public sealed class Document
{
    public string Id { get; set; } = "";
    public string ExternalKey { get; set; } = "";
    public string FileName { get; set; } = "";
    public string FileType { get; set; } = "";
    public string ContentHash { get; set; } = "";
    public int CurrentVersion { get; set; } = 1;
    public string? Tags { get; set; }
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
}

public sealed class DocumentVersion
{
    public string Id { get; set; } = "";
    public string DocumentId { get; set; } = "";
    public string BatchId { get; set; } = "";
    public int Version { get; set; }
    public string StoragePath { get; set; } = "";
    public string ContentHash { get; set; } = "";
    public string Status { get; set; } = Statuses.Pending;
    public string? Error { get; set; }
    public string? ExtractedText { get; set; }
    public int? PageCount { get; set; }
    public string CreatedAt { get; set; } = "";
}
