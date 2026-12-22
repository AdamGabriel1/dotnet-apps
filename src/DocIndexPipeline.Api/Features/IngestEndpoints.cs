using DocIndexPipeline.Domain;
using DocIndexPipeline.Options;
using DocIndexPipeline.Services;
using Microsoft.Extensions.Options;

namespace DocIndexPipeline.Features;

public static class IngestEndpoints
{
    public static IEndpointRouteBuilder MapIngestEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/documents").WithTags("Documents");

        g.MapPost("/ingest", async (HttpRequest request, IngestionService svc,
            IOptions<IngestOptions> opts, CancellationToken ct) =>
        {
            var inputs = new List<IngestFileInput>();
            DocMetadata? meta = null;

            if (request.HasFormContentType)
            {
                var form = await request.ReadFormAsync(ct);
                string? tags;
                try
                {
                    tags = DocMetadata.CleanTags(form["tags"]);
                    meta = DocMetadata.Parse(form["tipo"], form["numero"], form["ano"], form["data_documento"], form["origem"]);
                }
                catch (FormatException ex)
                {
                    return Results.Problem(title: ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
                var externalKey = form["externalKey"].ToString();
                foreach (var file in form.Files)
                {
                    var key = form.Files.Count == 1 && !string.IsNullOrWhiteSpace(externalKey) ? externalKey : null;
                    var captured = file;
                    inputs.Add(new IngestFileInput(captured.FileName, key, tags,
                        _ => Task.FromResult(captured.OpenReadStream()), meta));
                }
                var dir = form["directoryPath"].ToString();
                if (!string.IsNullOrWhiteSpace(dir))
                    AddDirectory(inputs, dir, form["pattern"].ToString(), tags, opts.Value);
            }
            else
            {
                var payload = await request.ReadFromJsonAsync<Contracts.DirectoryIngestPayload>(ct);
                if (payload is not null)
                    AddDirectory(inputs, payload.DirectoryPath, payload.Pattern, payload.Tags, opts.Value);
            }

            if (inputs.Count == 0)
                return Results.Problem(title: "Nenhum arquivo enviado.", statusCode: StatusCodes.Status400BadRequest);

            if (inputs.Count > 1 && meta?.Numero is not null)
                return Results.Problem(title: "numero só vale para um arquivo por envio.", statusCode: StatusCodes.Status400BadRequest);

            var result = await svc.IngestAsync(inputs, ct);
            return Results.Accepted($"/api/v1/batches/{result.BatchId}", result);
        })
        .DisableAntiforgery()
        .WithName("IngestDocuments")
        .WithSummary("Ingestão de lote de documentos (multipart ou diretório autorizado)").WithDescription("Calcula SHA-256, detecta duplicatas, versiona por externalKey e enfileira o processamento. Retorna 202 Accepted com batchId.");

        return app;
    }

    private static void AddDirectory(List<IngestFileInput> inputs, string directoryPath,
        string? pattern, string? tags, IngestOptions opts)
    {
        // Anti path traversal: o alvo deve estar dentro do diretório autorizado.
        var root = Path.GetFullPath(opts.AuthorizedDirectory);
        var target = Path.GetFullPath(directoryPath);
        if (!target.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase) && !string.Equals(target, root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Diretório '{directoryPath}' fora da área autorizada '{root}'.");

        foreach (var file in Directory.EnumerateFiles(target, string.IsNullOrWhiteSpace(pattern) ? "*" : pattern))
        {
            var path = file;
            inputs.Add(new IngestFileInput(Path.GetFileName(path), null, tags,
                _ => Task.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    64 * 1024, FileOptions.SequentialScan | FileOptions.Asynchronous))));
        }
    }
}
