using Dapper;
using DocIndexPipeline.Contracts;
using DocIndexPipeline.Infrastructure.Database;

namespace DocIndexPipeline.Services;

public sealed class SearchService(ISqliteConnectionFactory db)
{
    private const string BaseFrom = """
        FROM DocumentFts
        JOIN Documents D ON D.Id = DocumentFts.DocumentId
        JOIN DocumentVersions DV ON DV.Id = DocumentFts.VersionId
        """;

    public async Task<SearchResponse> SearchAsync(SearchQuery query, CancellationToken ct)
    {
        var ftsQuery = BuildFtsQuery(query.Q);
        using var con = db.Create();
        con.Open();

        var where = "WHERE DocumentFts MATCH @Q"
            + (query.FileType is null ? "" : " AND D.FileType = @FileType")
            + (query.From is null ? "" : " AND DV.CreatedAt >= @From")
            + (query.To is null ? "" : " AND DV.CreatedAt <= @To")
            + (query.Tag is null ? "" : " AND D.Tags LIKE '%' || @Tag || '%'");

        var total = await con.ExecuteScalarAsync<long>(
            $"SELECT COUNT(*) {BaseFrom} {where}",
            new { Q = ftsQuery, query.FileType, query.From, query.To, query.Tag });

        var offset = (query.Page - 1) * query.PageSize;
        var hits = await con.QueryAsync<(string VersionId, string DocumentId, string ExternalKey, string FileName,
            string FileType, int Version, string CreatedAt, string Snippet, double Score)>(
            $"""
            SELECT DocumentFts.VersionId, DocumentFts.DocumentId, DocumentFts.ExternalKey, DocumentFts.FileName, D.FileType, DV.Version, DV.CreatedAt,
                   snippet(DocumentFts, 4, '<mark>', '</mark>', ' … ', 24) AS Snippet,
                   bm25(DocumentFts) AS Score
            {BaseFrom} {where}
            ORDER BY bm25(DocumentFts)
            LIMIT @Limit OFFSET @Offset
            """,
            new { Q = ftsQuery, query.FileType, query.From, query.To, query.Tag, Limit = query.PageSize, Offset = offset });

        return new SearchResponse(query.Q, query.Page, query.PageSize, total,
            hits.Select(h => new SearchHit(h.VersionId, h.DocumentId, h.ExternalKey, h.FileName,
                h.FileType, h.Version, h.CreatedAt, h.Snippet, h.Score)).ToList());
    }

    /// <summary>Converte consulta livre em expressão FTS5 segura: tokens com prefixo, escape de aspas, AND implícito.</summary>
    public static string BuildFtsQuery(string q)
    {
        var terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(" AND ", terms.Select(t => $"\"{t.Replace("\"", "\"\"")}\" *"));
    }
}
