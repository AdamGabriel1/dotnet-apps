using Dapper;
using DocIndexPipeline.Contracts;
using DocIndexPipeline.Domain;
using DocIndexPipeline.Infrastructure.Database;
using DocIndexPipeline.Infrastructure.Hashing;
using DocIndexPipeline.Infrastructure.Queue;
using DocIndexPipeline.Infrastructure.Security;
using DocIndexPipeline.Infrastructure.Storage;
using DocIndexPipeline.Options;
using Microsoft.Extensions.Options;

namespace DocIndexPipeline.Services;

public sealed record IngestFileInput(
    string FileName,
    string? ExternalKey,
    string? Tags,
    Func<CancellationToken, Task<Stream>> OpenStream,
    DocMetadata? Metadata = null,      // informado: também define a chave da norma
    string? FallbackKey = null);       // chave quando não há outra; padrão: nome do arquivo

public sealed class IngestionService(
    ISqliteConnectionFactory db,
    IJobQueue queue,
    FileStorage storage,
    Sha256HashCalculator hashCalculator,
    IOptions<IngestOptions> options,
    ILogger<IngestionService> logger)
{
    public async Task<IngestResult> IngestAsync(IReadOnlyList<IngestFileInput> inputs, CancellationToken ct)
    {
        var batchId = Guid.NewGuid().ToString("N");
        using (var con = db.Create())
        {
            con.Open();
            con.Execute("INSERT INTO Batches (Id, Status, Total) VALUES (@Id, 'Pending', @Total)",
                new { Id = batchId, Total = inputs.Count });
        }

        var results = new List<IngestResultItem>(inputs.Count);
        foreach (var input in inputs)
        {
            ct.ThrowIfCancellationRequested();
            results.Add(await ProcessOneAsync(batchId, input, ct));
        }

        logger.LogInformation("Lote {BatchId} aceito: {Count} arquivo(s)", batchId, results.Count);
        return new IngestResult(batchId, results);
    }

    private async Task<IngestResultItem> ProcessOneAsync(string batchId, IngestFileInput input, CancellationToken ct)
    {
        var fileName = Path.GetFileName(input.FileName);
        var inferred = DocMetadata.FromFileName(fileName);
        var meta = input.Metadata?.Or(inferred) ?? inferred;
        var externalKey = input.ExternalKey ?? (input.Metadata is null ? null : FindKey(meta)) ?? input.FallbackKey ?? fileName;
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var fileType = ext.TrimStart('.');
        var docId = Guid.NewGuid().ToString("N");
        var tempPath = Path.Combine(storage.RootPath, docId + ".tmp");

        try
        {
            if (!options.Value.AllowedExtensions.Contains(ext))
                throw new InvalidDataException($"Extensão '{ext}' não permitida (permitidas: {string.Join(", ", options.Value.AllowedExtensions)}).");

            // 1) streaming para disco temporário + SHA-256 incremental + limite de tamanho
            string hash;
            await using (var src = await input.OpenStream(ct))
            await using (var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None,
                             64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                hash = await HashAndCopyWithLimitAsync(src, dst, options.Value.MaxFileSizeBytes, ct);
            }

            // 2) magic bytes
            var head = new byte[MagicBytesValidator.HeaderSize];
            int headLen;
            await using (var fs = File.OpenRead(tempPath))
                headLen = await fs.ReadAsync(head.AsMemory(0, head.Length), ct);
            if (!MagicBytesValidator.IsValid(fileType, head.AsSpan(0, headLen)))
                throw new InvalidDataException($"Conteúdo não corresponde ao tipo '{fileType}' (magic bytes inválidos).");

            using var con = db.Create();
            con.Open();

            // 3) duplicata exata por hash → não reprocessa
            var hashOwner = con.QueryFirstOrDefault<(string Id, string DocumentId, int Version)>(
                "SELECT Id, DocumentId, Version FROM DocumentVersions WHERE ContentHash = @Hash ORDER BY CreatedAt LIMIT 1",
                new { Hash = hash });
            if (hashOwner.Id is not null)
            {
                File.Delete(tempPath);
                logger.LogInformation("Duplicata exata detectada (hash) para {FileName}", fileName);
                PortalService.Audit(con, "duplicata", hashOwner.DocumentId, hashOwner.Id, fileName);
                return new IngestResultItem(hashOwner.DocumentId, hashOwner.Id, hashOwner.Version, "Duplicate");
            }

            // 4) versionamento por externalKey
            var doc = con.QueryFirstOrDefault<(string Id, int CurrentVersion)>(
                "SELECT Id, CurrentVersion FROM Documents WHERE ExternalKey = @ExternalKey",
                new { ExternalKey = externalKey });

            int version;
            if (doc.Id is null)
            {
                con.Execute("""
                    INSERT INTO Documents (Id, ExternalKey, FileName, FileType, ContentHash, Tags, CreatedAt, UpdatedAt)
                    VALUES (@Id, @ExternalKey, @FileName, @FileType, @Hash, @Tags, datetime('now'), datetime('now'))
                    """, new { Id = docId, ExternalKey = externalKey, FileName = fileName, FileType = fileType, Hash = hash, Tags = input.Tags });
                version = 1;
            }
            else
            {
                docId = doc.Id;
                version = doc.CurrentVersion + 1;
                con.Execute("""
                    UPDATE Documents SET CurrentVersion = @Version, ContentHash = @Hash, FileName = @FileName,
                        FileType = @FileType, Tags = COALESCE(@Tags, Tags), UpdatedAt = datetime('now')
                    WHERE Id = @Id
                    """, new { Id = docId, Version = version, Hash = hash, FileName = fileName, FileType = fileType, Tags = input.Tags });
            }

            // 5) persiste arquivo e registra versão
            var relativePath = storage.MoveIntoPlace(tempPath, docId, version, fileName);
            var versionId = Guid.NewGuid().ToString("N");
            con.Execute("""
                INSERT INTO DocumentVersions (Id, DocumentId, BatchId, Version, StoragePath, ContentHash, Status)
                VALUES (@Id, @DocumentId, @BatchId, @Version, @StoragePath, @Hash, 'Pending')
                """, new { Id = versionId, DocumentId = docId, BatchId = batchId, Version = version, StoragePath = relativePath, Hash = hash });

            // Numa nova versão, o nome do arquivo não reclassifica: só vale o que foi informado.
            if (doc.Id is null || input.Metadata is not null)
                SaveMetadata(con, docId, doc.Id is null ? meta : input.Metadata!);
            PortalService.Audit(con, version == 1 ? "ingestao" : "versao", docId, versionId, $"{fileName} (v{version}, sha256 {hash})");

            // 6) enfileira processamento assíncrono
            await queue.EnqueueAsync(new ProcessingJob(versionId, Guid.NewGuid().ToString("N")), ct);

            logger.LogInformation("Documento {DocId} v{Version} enfileirado ({FileName})", docId, version, fileName);
            return new IngestResultItem(docId, versionId, version, "Pending");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            TryDelete(tempPath);
            logger.LogWarning(ex, "Falha na ingestão de {FileName}", fileName);
            return await RegisterFailureAsync(batchId, fileName, fileType, externalKey, input.Tags, meta, ex.Message, ct);
        }
    }

    private async Task<IngestResultItem> RegisterFailureAsync(string batchId, string fileName, string fileType,
        string externalKey, string? tags, DocMetadata meta, string error, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var con = db.Create();
        con.Open();
        var doc = con.QueryFirstOrDefault<string>("SELECT Id FROM Documents WHERE ExternalKey = @ExternalKey",
            new { ExternalKey = externalKey });
        var docId = doc ?? Guid.NewGuid().ToString("N");
        if (doc is null)
        {
            con.Execute("""
                INSERT INTO Documents (Id, ExternalKey, FileName, FileType, ContentHash, Tags, CreatedAt, UpdatedAt)
                VALUES (@Id, @ExternalKey, @FileName, @FileType, 'n/a', @Tags, datetime('now'), datetime('now'))
                """, new { Id = docId, ExternalKey = externalKey, FileName = fileName, FileType = fileType, Tags = tags });
            SaveMetadata(con, docId, meta);
        }

        var versionId = Guid.NewGuid().ToString("N");
        con.Execute("""
            INSERT INTO DocumentVersions (Id, DocumentId, BatchId, Version, StoragePath, ContentHash, Status, Error)
            VALUES (@Id, @DocumentId, @BatchId,
                COALESCE((SELECT MAX(Version) FROM DocumentVersions WHERE DocumentId = @DocumentId), 0) + 1,
                '', 'n/a', 'Failed', @Error)
            """, new { Id = versionId, DocumentId = docId, BatchId = batchId, Error = error });
        PortalService.Audit(con, "falha", docId, versionId, $"{fileName}: {error}");
        return new IngestResultItem(docId, versionId, 0, "Failed", error);
    }

    /// <summary>Uma nova versão só altera os campos que informar.</summary>
    private static void SaveMetadata(System.Data.IDbConnection con, string docId, DocMetadata m) => con.Execute("""
        UPDATE Documents SET Tipo = COALESCE(@Tipo, Tipo), Numero = COALESCE(@Numero, Numero), Ano = COALESCE(@Ano, Ano),
            DataDocumento = COALESCE(@Data, DataDocumento), Origem = COALESCE(@Origem, Origem) WHERE Id = @docId
        """, new { docId, m.Tipo, m.Numero, m.Ano, m.Data, m.Origem });

    /// <summary>Chave da norma. Se ela já existe na base com outra chave, devolve essa, para virar nova versão.</summary>
    private string? FindKey(DocMetadata m)
    {
        if (m.Key is null) return null;
        using var con = db.Create();
        con.Open();
        return con.Query<(string ExternalKey, string Numero, string? Origem)>(
                "SELECT ExternalKey, Numero, Origem FROM Documents WHERE Tipo = @Tipo AND Ano = @Ano AND Numero IS NOT NULL ORDER BY CreatedAt",
                new { m.Tipo, m.Ano })
            .Where(d => (m with { Numero = d.Numero, Origem = d.Origem }).Key == m.Key)
            .Select(d => d.ExternalKey).FirstOrDefault() ?? m.Key;
    }

    private static async Task<string> HashAndCopyWithLimitAsync(Stream src, Stream dst, long maxBytes, CancellationToken ct)
    {
        using var hasher = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long total = 0;
        int read;
        while ((read = await src.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
        {
            total += read;
            if (total > maxBytes)
                throw new InvalidDataException($"Arquivo excede o limite de {maxBytes:N0} bytes.");
            hasher.AppendData(buffer.AsSpan(0, read));
            await dst.WriteAsync(buffer.AsMemory(0, read), ct);
        }
        return Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* melhor esforço */ }
    }
}
