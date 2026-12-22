using System.Threading.Channels;

namespace DocIndexPipeline.Infrastructure.Queue;

/// <summary>Fila in-process via Channel. Para produção, troque por uma implementação RabbitMQ mantendo IJobQueue.</summary>
public sealed class ChannelJobQueue : IJobQueue
{
    private readonly Channel<ProcessingJob> _channel = Channel.CreateBounded<ProcessingJob>(new BoundedChannelOptions(10_000)
    {
        SingleReader = true,
        SingleWriter = false,
        FullMode = BoundedChannelFullMode.Wait
    });

    public ValueTask EnqueueAsync(ProcessingJob job, CancellationToken ct) => _channel.Writer.WriteAsync(job, ct);

    public IAsyncEnumerable<ProcessingJob> DequeueAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}
