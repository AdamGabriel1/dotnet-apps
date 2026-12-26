using Dapper;
using DocIndexPipeline.Contracts;
using DocIndexPipeline.Infrastructure.Database;

namespace DocIndexPipeline.Services;

public sealed class StatusService(ISqliteConnectionFactory db)
{
    public async Task<BatchStatusResponse?> GetBatchAsync(string batchId, CancellationToken ct)
    {
        using var con = db.Create();
        con.Open();
        var batch = await con.QueryFirstOrDefaultAsync<(string Id, string Status, int Total)>(
            "SELECT Id, Status, Total FROM Batches WHERE Id = @Id", new { Id = batchId });
        if (batch.Id is null) return null;

        var items = (await con.QueryAsync<(string DocumentId, string FileName, string FileType, int Version, string Status, string? Error)>(
            """
            SELECT DV.DocumentId, D.FileName, D.FileType, DV.Version, DV.Status, DV.Error
            FROM DocumentVersions DV JOIN Documents D ON D.Id = DV.DocumentId
            WHERE DV.BatchId = @BatchId ORDER BY DV.Version
            """, new { BatchId = batchId })).ToList();

        return new BatchStatusResponse(batch.Id, batch.Status, batch.Total,
            items.Select(i => new BatchItem(i.DocumentId, i.FileName, i.FileType, i.Version, i.Status, i.Error)).ToList());
    }

    /// <summary>Lista documentos com o status da versão mais recente, do alterado há menos tempo ao mais antigo.</summary>
    public async Task<DocumentListResponse> ListDocumentsAsync(string? status, int page, int pageSize, CancellationToken ct)
    {
        const string from = """
            FROM Documents D
            JOIN DocumentVersions DV ON DV.DocumentId = D.Id
             AND DV.Version = (SELECT MAX(Version) FROM DocumentVersions WHERE DocumentId = D.Id)
            WHERE (@Status IS NULL OR DV.Status = @Status)
            """;
        using var con = db.Create();
        con.Open();
        var total = await con.ExecuteScalarAsync<long>(
            new CommandDefinition($"SELECT COUNT(*) {from}", new { Status = status }, cancellationToken: ct));
        var items = await con.QueryAsync<(string DocumentId, string ExternalKey, string FileName, string FileType,
            int Version, string Status, string? Tags, string UpdatedAt)>(new CommandDefinition(
            $"""
            SELECT D.Id, D.ExternalKey, D.FileName, D.FileType, DV.Version, DV.Status, D.Tags, D.UpdatedAt
            {from} ORDER BY D.UpdatedAt DESC, D.rowid DESC LIMIT @Limit OFFSET @Offset
            """, new { Status = status, Limit = pageSize, Offset = (page - 1L) * pageSize }, cancellationToken: ct));
        return new DocumentListResponse(page, pageSize, total,
            items.Select(i => new DocumentListItem(i.DocumentId, i.ExternalKey, i.FileName, i.FileType,
                i.Version, i.Status, i.Tags, i.UpdatedAt)).ToList());
    }

    public async Task<DocumentStatusResponse?> GetDocumentAsync(string id, CancellationToken ct)
    {
        using var con = db.Create();
        con.Open();
        var doc = await con.QueryFirstOrDefaultAsync<(string Id, string ExternalKey, string FileName, string FileType,
            int CurrentVersion, string? Tags)>(
            "SELECT Id, ExternalKey, FileName, FileType, CurrentVersion, Tags FROM Documents WHERE Id = @Id",
            new { Id = id });
        if (doc.Id is null) return null;

        var versions = (await con.QueryAsync<(string VersionId, int Version, string Status, string? Error, int? PageCount, string CreatedAt)>(
            """
            SELECT Id AS VersionId, Version, Status, Error, PageCount, CreatedAt
            FROM DocumentVersions WHERE DocumentId = @Id ORDER BY Version DESC
            """, new { Id = id })).ToList();

        return new DocumentStatusResponse(
            doc.Id, doc.ExternalKey, doc.FileName, doc.FileType, doc.CurrentVersion,
            versions.Count > 0 ? versions[0].Status : "Pending", doc.Tags,
            versions.Select(v => new DocumentVersionItem(v.VersionId, v.Version, v.Status, v.Error, v.PageCount, v.CreatedAt)).ToList());
    }

    /// <summary>Retorna true se encontrou algo para retentar (versão re-enfileirada).</summary>
    public async Task<bool> RetryAsync(string id, Func<string, System.Threading.Tasks.ValueTask> enqueue, CancellationToken ct)
    {
        using var con = db.Create();
        con.Open();

        var version = await con.QueryFirstOrDefaultAsync<(string Id, string BatchId, string Status)>(
            """
            SELECT DV.Id, DV.BatchId, DV.Status FROM DocumentVersions DV
            WHERE DV.Id = @Id AND DV.Status = 'Failed'
            UNION ALL
            SELECT DV.Id, DV.BatchId, DV.Status FROM DocumentVersions DV
            WHERE DV.DocumentId = @Id AND DV.Status = 'Failed'
            ORDER BY Status LIMIT 1
            """, new { Id = id });

        if (version.Id is null) return false;

        await con.ExecuteAsync("UPDATE DocumentVersions SET Status = 'Pending', Error = NULL WHERE Id = @Id",
            new { Id = version.Id });
        await enqueue(version.Id);
        return true;
    }
}
