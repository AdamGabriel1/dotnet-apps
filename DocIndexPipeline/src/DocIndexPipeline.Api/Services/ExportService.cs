using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using CsvHelper;
using CsvHelper.Configuration;
using Dapper;
using DocIndexPipeline.Contracts;
using DocIndexPipeline.Infrastructure.Database;
using Microsoft.AspNetCore.Http;

namespace DocIndexPipeline.Services;

public sealed class ExportService(ISqliteConnectionFactory db)
{
    private const string SelectAll = """
        SELECT D.Id AS DocumentId, D.ExternalKey, D.FileName, D.FileType,
               DV.Version, DV.Status, D.Tags, DV.CreatedAt
        FROM DocumentVersions DV JOIN Documents D ON D.Id = DV.DocumentId
        """;

    /// <summary>Leitura não-bufferizada — mantém memória constante independentemente do volume.</summary>
    public async IAsyncEnumerable<ExportRow> GetRowsAsync(string? ftsQuery,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var sql = ftsQuery is null
            ? $"{SelectAll} ORDER BY DV.CreatedAt"
            : $"""
              {SelectAll} JOIN DocumentFts ON DocumentFts.VersionId = DV.Id
              WHERE DocumentFts MATCH @Q ORDER BY bm25(DocumentFts)
              """;

        using var con = (Microsoft.Data.Sqlite.SqliteConnection)db.Create();
        con.Open();
        var args = ftsQuery is null ? null : new { Q = SearchService.BuildFtsQuery(ftsQuery) };
        await foreach (var row in con.QueryUnbufferedAsync<ExportRow>(sql, args))
        {
            ct.ThrowIfCancellationRequested();
            yield return row;
        }
    }

    public Task ExportCsvAsync(Stream output, string? ftsQuery, CancellationToken ct) =>
        WriteCsvAsync(output, GetRowsAsync(ftsQuery, ct), ct);

    public Task ExportNdJsonAsync(Stream output, string? ftsQuery, CancellationToken ct) =>
        WriteNdJsonAsync(output, GetRowsAsync(ftsQuery, ct), ct);

    public static async Task WriteCsvAsync<T>(Stream output, IAsyncEnumerable<T> rows, CancellationToken ct)
    {
        await using var writer = new StreamWriter(output, leaveOpen: true);
        // Escape: um nome de arquivo como "=cmd()" não vira fórmula na planilha.
        await using var csv = new CsvWriter(writer, new CsvConfiguration(CultureInfo.InvariantCulture) { InjectionOptions = InjectionOptions.Escape });
        csv.WriteHeader<T>();
        await csv.NextRecordAsync();
        await csv.WriteRecordsAsync(rows, ct);
    }

    public static async Task WriteNdJsonAsync<T>(Stream output, IAsyncEnumerable<T> rows, CancellationToken ct)
    {
        await using var writer = new StreamWriter(output, leaveOpen: true);
        await foreach (var row in rows.WithCancellation(ct))
            await writer.WriteLineAsync(JsonSerializer.Serialize(row));
    }
}
