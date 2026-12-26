using Dapper;
using DocIndexPipeline.Domain;
using DocIndexPipeline.Infrastructure.Database;
using DocIndexPipeline.Options;
using DocIndexPipeline.Services;
using Microsoft.Extensions.Options;

namespace DocIndexPipeline.Processing;

/// <summary>
/// Ingere os arquivos de PORTAL_WATCH_DIR, sem movê-los nem apagá-los. Usa varredura periódica,
/// que também pega o que chegou com o serviço parado.
/// </summary>
public sealed class WatchFolderService(
    IOptions<PortalOptions> portal,
    IOptions<IngestOptions> ingest,
    IServiceScopeFactory scopes,
    ISqliteConnectionFactory db,
    ILogger<WatchFolderService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    // Links simbólicos ficam de fora: poderiam apontar para fora da pasta.
    private static readonly EnumerationOptions Walk = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System,
    };

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(portal.Value.WatchDir)) return;
        var root = Path.GetFullPath(portal.Value.WatchDir);
        var seen = new Dictionary<string, string>(); // caminho -> estado na varredura anterior
        var warned = false;
        using var timer = new PeriodicTimer(Interval);
        try
        {
            do
            {
                try
                {
                    seen = await ScanAsync(root, seen, ct);
                    warned = false;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (!warned) logger.LogWarning(ex, "Pasta monitorada {Dir} indisponível; nova tentativa em instantes", root);
                    warned = true;
                }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private async Task<Dictionary<string, string>> ScanAsync(string root, Dictionary<string, string> before, CancellationToken ct)
    {
        var now = new Dictionary<string, string>();
        using var con = db.Create();
        con.Open();
        var done = con.Query<(string Path, string State)>("SELECT Path, State FROM WatchedFiles")
            .ToDictionary(x => x.Path, x => x.State);
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", Walk))
        {
            if (!ingest.Value.AllowedExtensions.Contains(file.Extension.ToLowerInvariant())) continue;
            var path = file.FullName;
            var state = $"{file.Length}:{file.LastWriteTimeUtc.Ticks}";
            now[path] = state;
            // Só ingere quando duas varreduras seguidas concordam: antes disso a cópia pode estar no meio.
            if (done.GetValueOrDefault(path) == state || before.GetValueOrDefault(path) != state) continue;

            var relative = Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar);
            var meta = DocMetadata.FromFileName(file.Name, relative.Length > 1 ? relative[0] : null);
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IngestionService>().IngestAsync(
                [new IngestFileInput(file.Name, null, null, _ => Task.FromResult<Stream>(file.OpenRead()), meta, string.Join('/', relative))], ct);
            con.Execute("INSERT INTO WatchedFiles (Path, State) VALUES (@path, @state) ON CONFLICT(Path) DO UPDATE SET State = @state",
                new { path, state });
        }
        return now;
    }
}
