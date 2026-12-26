using Dapper;

namespace DocIndexPipeline.Infrastructure.Database;

public static class DbInitializer
{
    /// <summary>Cria tabelas, índice FTS5 e triggers (todos idempotentes, IF NOT EXISTS).</summary>
    public static async Task InitializeAsync(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<ISqliteConnectionFactory>();
        using var con = factory.Create();
        con.Open();
        await con.ExecuteAsync(Ddl.Tables);
        await con.ExecuteAsync(Ddl.FtsAndTriggers);
        await con.ExecuteAsync(Ddl.Portal);
        var existing = (await con.QueryAsync<string>("SELECT name FROM pragma_table_info('Documents')")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, type) in Ddl.DocumentColumns.Where(c => !existing.Contains(c.Name)))
            await con.ExecuteAsync($"ALTER TABLE Documents ADD COLUMN {name} {type}");

        scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
            .CreateLogger("DbInitializer")
            .LogInformation("Banco de dados inicializado (tabelas + FTS5)");
    }
}
