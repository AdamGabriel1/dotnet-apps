using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace DocIndexPipeline.IntegrationTests;

public sealed class DocIndexApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "docindex-it-" + Guid.NewGuid().ToString("N"));

    public string DbPath => Path.Combine(_tempDir, "test.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // UseSetting chega antes: Program.cs lê a connection string ao montar os serviços.
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={DbPath}");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Ingest:StoragePath"] = Path.Combine(_tempDir, "storage"),
                ["Ingest:AuthorizedDirectory"] = Path.Combine(_tempDir, "incoming"),
                ["Serilog:MinimumLevel:Default"] = "Warning"
            }));
    }

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_tempDir);
        Directory.CreateDirectory(Path.Combine(_tempDir, "incoming"));
        return Task.CompletedTask;
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* melhor esforço */ }
    }
}
