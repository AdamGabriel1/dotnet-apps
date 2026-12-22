using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SecretVault.Core.Data;
using SecretVault.Core.Options;
using SecretVault.Core.Services;

namespace SecretVault.Api.Infrastructure;

public static class VaultInitializer
{
    /// <summary>
    /// Bootstrap do banco: aplica migrations e sincroniza o token raiz com a
    /// variável de ambiente SECRETVAULT_ROOT_TOKEN (se definida). Idempotente.
    /// </summary>
    public static async Task InitializeVaultAsync(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<VaultDbContext>();
        var vaultOptions = scope.ServiceProvider.GetRequiredService<IOptions<VaultOptions>>().Value;
        var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();

        await database.Database.MigrateAsync(CancellationToken.None);
        await tokens.EnsureRootTokenAsync(vaultOptions.RootToken, CancellationToken.None);
    }
}
