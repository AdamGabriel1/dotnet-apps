using DocIndexPipeline.Services;

namespace DocIndexPipeline.Features;

public static class ExportEndpoints
{
    public static IEndpointRouteBuilder MapExportEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/documents").WithTags("Export");

        g.MapGet("/export", async (string? format, string? q, ExportService svc,
            HttpResponse response, CancellationToken ct) =>
        {
            format = (format ?? "csv").ToLowerInvariant();
            switch (format)
            {
                case "csv":
                    response.ContentType = "text/csv; charset=utf-8";
                    response.Headers.ContentDisposition = "attachment; filename=\"documents.csv\"";
                    await svc.ExportCsvAsync(response.Body, q, ct);
                    break;
                case "json":
                case "ndjson":
                    response.ContentType = "application/x-ndjson; charset=utf-8";
                    response.Headers.ContentDisposition = "attachment; filename=\"documents.ndjson\"";
                    await svc.ExportNdJsonAsync(response.Body, q, ct);
                    break;
                default:
                    response.StatusCode = StatusCodes.Status400BadRequest;
                    await response.WriteAsJsonAsync(new
                    {
                        type = "https://tools.ietf.org/html/rfc7231#section-6.5.1",
                        title = "Bad Request",
                        status = 400,
                        detail = "format deve ser 'csv' ou 'json' (ndjson)."
                    }, ct);
                    return;
            }
        })
        .WithName("ExportDocuments")
        .WithSummary("Exportação em streaming (CSV ou NDJSON) via IAsyncEnumerable").WithDescription("Baixo consumo de memória: leitura não-bufferizada do SQLite com escrita incremental no response stream.");

        return app;
    }
}
