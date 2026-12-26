using System.Security.Cryptography;
using System.Text;
using Dapper;
using DocIndexPipeline.Infrastructure.Database;
using DocIndexPipeline.Infrastructure.Queue;
using DocIndexPipeline.Options;
using DocIndexPipeline.Processing;
using Microsoft.Extensions.Options;

namespace DocIndexPipeline.Features;

public static class JobEndpoints
{
    // Um por vez, como o worker local. Uma repetição espera a execução em curso e
    // encontra a versão já indexada.
    private static readonly SemaphoreSlim Gate = new(1);

    /// <summary>Recebe os jobs do gopulse-jobs. 5xx pede nova tentativa.</summary>
    public static IEndpointRouteBuilder MapJobEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/internal/process", async (ProcessingJob job, HttpRequest request, IOptions<GopulseOptions> options,
            DocumentProcessingService processing, ISqliteConnectionFactory db, IHostApplicationLifetime lifetime) =>
        {
            var o = options.Value;
            var given = request.Headers[GopulseJobQueue.SignatureHeader].ToString();
            if (!o.Enabled || !CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(GopulseJobQueue.Sign(o.Secret!, job))))
                return Results.Unauthorized();

            // Usa o encerramento do servidor, não a conexão: um documento longo termina
            // mesmo que o gopulse desista de esperar.
            var ct = lifetime.ApplicationStopping;
            await Gate.WaitAsync(ct);
            try
            {
                await processing.HandleAsync(job, ct);
            }
            finally
            {
                Gate.Release();
            }

            using var con = db.Create();
            con.Open();
            var (status, error) = con.QueryFirstOrDefault<(string?, string?)>(
                "SELECT Status, Error FROM DocumentVersions WHERE Id = @Id", new { Id = job.VersionId });
            return status == "Failed"
                ? Results.Problem(title: "Falha ao processar.", detail: error, statusCode: StatusCodes.Status500InternalServerError)
                : Results.Ok(new { status });
        }).ExcludeFromDescription();
        return app;
    }
}
