using Dapper;
using DocIndexPipeline.Extraction;
using DocIndexPipeline.Infrastructure.Database;
using DocIndexPipeline.Infrastructure.Queue;
using DocIndexPipeline.Infrastructure.Storage;

namespace DocIndexPipeline.Processing;

/// <summary>Executa o pipeline de extração + indexação para uma versão. Idempotente e com cancelamento cooperativo.</summary>
public sealed class DocumentProcessingService(
    ISqliteConnectionFactory db,
    TextExtractorFactory extractors,
    FileStorage storage,
    ILogger<DocumentProcessingService> logger)
{
    public async Task HandleAsync(ProcessingJob job, CancellationToken ct)
    {
        using var _ = Serilog.Context.LogContext.PushProperty("CorrelationId", job.CorrelationId);
        using var con = db.Create();
        con.Open();

        var row = con.QueryFirstOrDefault<(string Id, string DocumentId, string BatchId, string FileType,
            string StoragePath, string Status)>(
            "SELECT Id, DocumentId, BatchId, @FileType AS FileType, StoragePath, Status FROM DocumentVersions WHERE Id = @Id",
            new { Id = job.VersionId, FileType = GetFileType(con, job.VersionId) });

        if (row.Id is null)
        {
            logger.LogWarning("Job {VersionId} não encontrado — possivelmente removido.", job.VersionId);
            return;
        }
        if (row.Status is "Indexed" or "Duplicate")
        {
            logger.LogDebug("Versão {VersionId} já está em estado terminal {Status}", row.Id, row.Status);
            return;
        }

        con.Execute("UPDATE DocumentVersions SET Status = 'Processing' WHERE Id = @Id", new { Id = row.Id });
        UpdateBatchStatus(con, row.BatchId);
        logger.LogInformation("Processando versão {VersionId} (tipo {FileType})", row.Id, row.FileType);

        try
        {
            ct.ThrowIfCancellationRequested();
            var extractor = extractors.Get(row.FileType);
            var fullPath = storage.ResolveFullPath(row.StoragePath);
            var result = await extractor.ExtractAsync(fullPath, ct);

            con.Execute("""
                UPDATE DocumentVersions SET Status = 'Indexed', ExtractedText = @Text,
                    PageCount = @Pages, Error = NULL WHERE Id = @Id
                """, new { Id = row.Id, Text = result.Text, Pages = result.PageCount });
            // o trigger TRG_DV_AU sincroniza o FTS5 automaticamente

            logger.LogInformation("Versão {VersionId} indexada ({Chars} caracteres extraídos)",
                row.Id, result.Text.Length);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            logger.LogInformation("Processamento da versão {VersionId} cancelado", row.Id);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Falha ao processar versão {VersionId}", row.Id);
            con.Execute("UPDATE DocumentVersions SET Status = 'Failed', Error = @Error WHERE Id = @Id",
                new { Id = row.Id, Error = ex.Message.Truncate(2000) });
        }
        finally
        {
            UpdateBatchStatus(con, row.BatchId);
        }
    }

    private static string GetFileType(System.Data.IDbConnection con, string versionId) =>
        con.QueryFirstOrDefault<string>(
            "SELECT D.FileType FROM DocumentVersions DV JOIN Documents D ON D.Id = DV.DocumentId WHERE DV.Id = @Id",
            new { Id = versionId }) ?? "";

    public static void UpdateBatchStatus(System.Data.IDbConnection con, string batchId) =>
        con.Execute("""
            UPDATE Batches SET Status =
                CASE
                    WHEN NOT EXISTS (SELECT 1 FROM DocumentVersions WHERE BatchId = @BatchId AND Status IN ('Pending','Processing'))
                        THEN CASE WHEN EXISTS (SELECT 1 FROM DocumentVersions WHERE BatchId = @BatchId AND Status = 'Failed')
                                  THEN 'Failed' ELSE 'Indexed' END
                    ELSE 'Processing'
                END
            WHERE Id = @BatchId
            """, new { BatchId = batchId });
}

internal static class StringExtensions
{
    public static string Truncate(this string s, int max) =>
        s.Length <= max ? s : s[..max];
}
