namespace DocIndexPipeline.Infrastructure.Queue;

public sealed record ProcessingJob(string VersionId, string CorrelationId);

public interface IJobQueue
{
    ValueTask EnqueueAsync(ProcessingJob job, CancellationToken ct);
    IAsyncEnumerable<ProcessingJob> DequeueAllAsync(CancellationToken ct);
}
