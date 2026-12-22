using System.Security.Cryptography;
using System.Text;
using DocIndexPipeline.Options;
using Microsoft.Extensions.Options;

namespace DocIndexPipeline.Infrastructure.Queue;

/// <summary>
/// Publica cada versão como job http_webhook no gopulse-jobs, que chama de volta
/// POST /internal/process com retry e DLQ. Se ele não aceitar o job, a versão vai
/// para a fila local: o upload já foi gravado e não pode ficar parado.
/// </summary>
public sealed class GopulseJobQueue(
    HttpClient http,
    IOptions<GopulseOptions> options,
    ILogger<GopulseJobQueue> logger) : IJobQueue
{
    public const string SignatureHeader = "X-Job-Signature";
    private readonly ChannelJobQueue _local = new();

    public async ValueTask EnqueueAsync(ProcessingJob job, CancellationToken ct)
    {
        var o = options.Value;
        try
        {
            using var response = await http.PostAsJsonAsync($"{o.Url!.TrimEnd('/')}/api/v1/jobs", new
            {
                type = "http_webhook",
                idempotencyKey = $"docindex-{job.CorrelationId}",
                payload = new
                {
                    url = $"{o.CallbackUrl!.TrimEnd('/')}/internal/process",
                    method = "POST",
                    headers = new Dictionary<string, string> { [SignatureHeader] = Sign(o.Secret!, job) },
                    body = job,
                },
            }, ct);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "gopulse-jobs indisponível; versão {VersionId} vai para a fila local", job.VersionId);
            await _local.EnqueueAsync(job, ct);
        }
    }

    public IAsyncEnumerable<ProcessingJob> DequeueAllAsync(CancellationToken ct) => _local.DequeueAllAsync(ct);

    /// <summary>O payload fica visível no gopulse; por isso vai a assinatura do job, não o segredo.</summary>
    public static string Sign(string secret, ProcessingJob job) => Convert.ToHexString(
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{job.VersionId}:{job.CorrelationId}")));
}
