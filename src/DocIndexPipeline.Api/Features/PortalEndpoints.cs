using System.Globalization;
using DocIndexPipeline.Contracts;
using DocIndexPipeline.Domain;
using DocIndexPipeline.Services;

namespace DocIndexPipeline.Features;

public static class PortalEndpoints
{
    public static IEndpointRouteBuilder MapPortalEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/portal").WithTags("Portal");
        // Entradas inválidas e vault fora do ar viram mensagens, não erro 500.
        g.AddEndpointFilter(async (ctx, next) =>
        {
            try { return await next(ctx); }
            catch (FormatException ex) { return Results.Problem(title: ex.Message, statusCode: 400); }
            catch (VaultException ex) { return Results.Problem(title: ex.Message, statusCode: 503); }
        });

        g.MapGet("/search", async (string? q, string? tipo, string? ano, string? setor, string? tag, string? page, string? pageSize,
            PortalService svc, CancellationToken ct) =>
            Results.Ok(await svc.SearchAsync(Filter(q, tipo, ano, setor, tag), Number(page, 1, 1, 100_000, "page"),
                Number(pageSize, 20, 1, 100, "pageSize"), ct)))
            .WithSummary("Busca unificada em documentos e notas do vault. Sem q, lista pelos filtros.");

        g.MapGet("/export", async (string? format, string? q, string? tipo, string? ano, string? setor, string? tag,
            PortalService svc, HttpResponse response, CancellationToken ct) =>
        {
            var rows = svc.ExportAsync(Filter(q, tipo, ano, setor, tag));
            var csv = (format ?? "csv").ToLowerInvariant() switch
            {
                "csv" => true,
                "ndjson" => false,
                _ => throw new FormatException("format deve ser csv ou ndjson."),
            };
            response.ContentType = csv ? "text/csv; charset=utf-8" : "application/x-ndjson; charset=utf-8";
            response.Headers.ContentDisposition = $"attachment; filename=\"portal.{(csv ? "csv" : "ndjson")}\"";
            await (csv ? ExportService.WriteCsvAsync(response.Body, rows, ct) : ExportService.WriteNdJsonAsync(response.Body, rows, ct));
        }).WithSummary("Exporta os documentos filtrados em CSV ou NDJSON");

        g.MapGet("/documents/{id}", (string id, PortalService svc) => svc.Get(id) is { } d ? Results.Ok(d) : NotFound());

        g.MapGet("/documents/{id}/text", (string id, string? versao, PortalService svc) =>
            svc.GetText(id, versao is null ? null : Number(versao, 1, 1, int.MaxValue, "versao")) is { } t
                ? Results.Text(t, "text/plain; charset=utf-8") : NotFound());

        g.MapPut("/documents/{id}/metadata", (string id, MetadataPayload p, PortalService svc) =>
            svc.UpdateMetadata(id, DocMetadata.Parse(p.Tipo, p.Numero, p.Ano, p.DataDocumento, p.Origem), DocMetadata.CleanTags(p.Tags))
                ? Results.NoContent() : NotFound())
            .WithSummary("Substitui a classificação do documento (campos vazios são apagados)");

        g.MapPost("/documents/{id}/export-mdforge", async (string id, PortalService svc, CancellationToken ct) =>
            await svc.ExportNoteAsync(id, ct) is { } note ? Results.Ok(note)
                : svc.Get(id) is null ? NotFound()
                : Results.Problem(title: "O documento ainda não tem versão indexada.", statusCode: 409))
            .WithSummary("Cria ou atualiza a nota do documento no vault do mdforge");

        g.MapGet("/documents/{id}/backlinks", async (string id, PortalService svc, CancellationToken ct) =>
            await svc.BacklinksAsync(id, ct) is { } b ? Results.Ok(b) : NotFound())
            .WithSummary("Notas do vault que citam o documento");

        g.MapGet("/notes", (string path, VaultService vault) =>
            vault.Read(path) is { } text ? Results.Text(text, "text/plain; charset=utf-8")
                : Results.Problem(title: "Nota não encontrada.", statusCode: 404))
            .WithSummary("Conteúdo de uma nota do vault");

        g.MapGet("/audit", (string? documentId, string? page, PortalService svc) =>
            Results.Ok(svc.GetAudit(string.IsNullOrWhiteSpace(documentId) ? null : documentId, Number(page, 1, 1, 100_000, "page"))))
            .WithSummary("Registro de ingestões, versões, classificações e notas");
        return app;
    }

    private static PortalFilter Filter(string? q, string? tipo, string? ano, string? setor, string? tag)
    {
        static string? N(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        if (q is { Length: > 512 }) throw new FormatException("q deve ter até 512 caracteres.");
        var m = DocMetadata.Parse(tipo, null, ano, null, null);
        return new(N(q), m?.Tipo, m?.Ano, N(setor), N(tag));
    }

    private static int Number(string? s, int fallback, int min, int max, string name) =>
        string.IsNullOrWhiteSpace(s) ? fallback
        : int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max ? n
        : throw new FormatException($"{name} deve estar entre {min} e {max}.");

    private static IResult NotFound() => Results.Problem(title: "Documento não encontrado.", statusCode: 404);
}
