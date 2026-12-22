namespace DocIndexPipeline.Contracts;

public sealed record IngestResult(string BatchId, IReadOnlyList<IngestResultItem> Documents);
public sealed record IngestResultItem(string DocumentId, string VersionId, int Version, string Status, string? Error = null);

public sealed record BatchStatusResponse(string BatchId, string Status, int Total, IReadOnlyList<BatchItem> Items);
public sealed record BatchItem(string DocumentId, string FileName, string FileType, int Version, string Status, string? Error);

public sealed record DocumentVersionItem(string VersionId, int Version, string Status, string? Error, int? PageCount, string CreatedAt);
public sealed record DocumentStatusResponse(
    string DocumentId, string ExternalKey, string FileName, string FileType,
    int CurrentVersion, string Status, string? Tags, IReadOnlyList<DocumentVersionItem> Versions);

public sealed record DocumentListItem(
    string DocumentId, string ExternalKey, string FileName, string FileType,
    int Version, string Status, string? Tags, string UpdatedAt);

public sealed record DocumentListResponse(int Page, int PageSize, long Total, IReadOnlyList<DocumentListItem> Items);

public sealed record SearchQuery(string Q, string? FileType, string? From, string? To, string? Tag, int Page = 1, int PageSize = 20);

public sealed record SearchHit(
    string VersionId, string DocumentId, string ExternalKey, string FileName,
    string FileType, int Version, string CreatedAt, string Snippet, double Score);
public sealed record SearchResponse(string Q, int Page, int PageSize, long Total, IReadOnlyList<SearchHit> Items);

public sealed record DiffLine(string Type, string Text);
public sealed record DiffResponse(string FromVersionId, string ToVersionId, int Added, int Removed, IReadOnlyList<DiffLine> Lines);

public sealed record ExportRow(string DocumentId, string ExternalKey, string FileName, string FileType,
    long Version, string Status, string? Tags, string CreatedAt); // long: SQLite devolve INTEGER como Int64 (Dapper exige tipo exato)

public sealed record DirectoryIngestPayload(string DirectoryPath, string? Pattern, string? Tags, string? ExternalKey);
