using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using SecretVault.Core.Data;

namespace SecretVault.Core.Data;

/// <summary>
/// Fábrica de design-time para o dotnet-ef (migrações), permitindo trocar
/// provedor sem um host ASP.NET:
///   dotnet ef migrations add InitialCreate \
///     --project src/SecretVault.Core --startup-project src/SecretVault.Core \
///     --output-dir Data/Migrations
///   dotnet ef migrations add PgInitial -- ... -- --provider PostgreSql --connection "Host=...;..."
/// </summary>
public sealed class VaultDbContextFactory : IDesignTimeDbContextFactory<VaultDbContext>
{
    public VaultDbContext CreateDbContext(string[] args)
    {
        var provider = ParseArg(args, "--provider")?.Equals("PostgreSql", StringComparison.OrdinalIgnoreCase) is true
            ? VaultDatabaseProvider.PostgreSql
            : VaultDatabaseProvider.Sqlite;
        var connection = ParseArg(args, "--connection")
            ?? (provider == VaultDatabaseProvider.Sqlite ? "Data Source=secretvault.db" : "Host=localhost;Database=secretvault;Username=postgres;Password=postgres");

        var builder = new DbContextOptionsBuilder<VaultDbContext>();
        VaultDatabaseExtensions.ConfigureDatabase(builder, new DatabaseOptions
        {
            Provider = provider,
            ConnectionString = connection,
        });
        return new VaultDbContext(builder.Options);
    }

    private static string? ParseArg(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
