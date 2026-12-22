using DocIndexPipeline.Infrastructure.Queue;

namespace DocIndexPipeline.Processing;

public sealed class DocumentProcessor(
    IJobQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<DocumentProcessor> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Worker de processamento iniciado");
        try
        {
            await foreach (var job in queue.DequeueAllAsync(stoppingToken))
            {
                using var scope = scopeFactory.CreateScope();
                var handler = scope.ServiceProvider.GetRequiredService<DocumentProcessingService>();
                await handler.HandleAsync(job, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Worker de processamento encerrando (cancelamento solicitado)");
        }
    }
}
