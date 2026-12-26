using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace SecretVault.Core.Data;

public enum VaultDatabaseProvider
{
    Sqlite,
    PostgreSql,
}

/// <summary>
/// Configuração de persistência. A troca SQLite → PostgreSQL é feita apenas
/// aqui e via configuração — nenhum serviço do domínio conhece o provedor.
/// </summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    public VaultDatabaseProvider Provider { get; set; } = VaultDatabaseProvider.Sqlite;

    public string ConnectionString { get; set; } = "Data Source=secretvault.db";
}

public static class VaultDatabaseExtensions
{
    private static readonly string MigrationsAssembly = typeof(VaultDbContext).Assembly.GetName().Name!;

    public static IServiceCollection AddVaultDatabase(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var options = configuration
            .GetSection(DatabaseOptions.SectionName)
            .Get<DatabaseOptions>() ?? new DatabaseOptions();

        services.AddDbContext<VaultDbContext>(builder => ConfigureDatabase(builder, options));
        return services;
    }

    public static void ConfigureDatabase(DbContextOptionsBuilder builder, DatabaseOptions options)
    {
        switch (options.Provider)
        {
            case VaultDatabaseProvider.Sqlite:
                builder.UseSqlite(
                    options.ConnectionString,
                    sqlite => sqlite.MigrationsAssembly(MigrationsAssembly));
                break;

            case VaultDatabaseProvider.PostgreSql:
                builder.UseNpgsql(
                    options.ConnectionString,
                    npgsql => npgsql.MigrationsAssembly(MigrationsAssembly));
                break;

            default:
                throw new InvalidOperationException($"provedor de banco não suportado: {options.Provider}");
        }
    }
}
