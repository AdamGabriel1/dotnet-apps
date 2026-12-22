using DocIndexPipeline.Infrastructure.Queue;
using DocIndexPipeline.Services;

namespace DocIndexPipeline.Features;

public static class StatusEndpoints
{
    public static IEndpointRouteBuilder MapStatusEndpoints(this IEndpointRouteBuilder app)
    {
        var docs = app.MapGroup("/api/v1/documents").WithTags("Documents");

        docs.MapGet("/", async (string? status, int? page, int? pageSize, StatusService svc, CancellationToken ct) =>
        {
            var (p, size) = (page ?? 1, pageSize ?? 20);
            if (p < 1 || size is < 1 or > 100)
                return Results.Problem(title: "page deve ser >= 1 e pageSize deve estar entre 1 e 100.",
                    statusCode: StatusCodes.Status400BadRequest);
            return Results.Ok(await svc.ListDocumentsAsync(string.IsNullOrWhiteSpace(status) ? null : status, p, size, ct));
        }).WithName("ListDocuments")
          .WithSummary("Lista documentos com o status da versão mais recente (filtro: status)");

        docs.MapGet("/{id}", async (string id, StatusService svc, CancellationToken ct) =>
        {
            var doc = await svc.GetDocumentAsync(id, ct);
            return doc is null
                ? Results.Problem(title: "Documento não encontrado.", statusCode: StatusCodes.Status404NotFound)
                : Results.Ok(doc);
        }).WithName("GetDocumentStatus");

        docs.MapPost("/{id}/retry", async (string id, StatusService svc, IJobQueue queue, CancellationToken ct) =>
        {
            var enqueued = await svc.RetryAsync(id,
                async versionId => await queue.EnqueueAsync(new ProcessingJob(versionId, Guid.NewGuid().ToString("N")), ct), ct);
            return enqueued
                ? Results.Accepted(value: new { id, status = "Pending" })
                : Results.Problem(title: "Não há versão com falha para este identificador.",
                    statusCode: StatusCodes.Status409Conflict);
        }).WithName("RetryDocument");

        app.MapGet("/api/v1/batches/{batchId}", async (string batchId, StatusService svc, CancellationToken ct) =>
        {
            var batch = await svc.GetBatchAsync(batchId, ct);
            return batch is null
                ? Results.Problem(title: "Lote não encontrado.", statusCode: StatusCodes.Status404NotFound)
                : Results.Ok(batch);
        }).WithName("GetBatchStatus");

        return app;
    }
}
