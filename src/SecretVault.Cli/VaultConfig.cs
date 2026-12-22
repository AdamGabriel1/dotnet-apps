using System.Text.Json;

namespace SecretVault.Cli;

/// <summary>
/// Configuração persistida do CLI: ~/.secretvault/config.json (0600).
/// Precedência: variáveis SECRETVAULT_URL/SECRETVAULT_TOKEN > arquivo.
/// O caminho do arquivo pode ser trocado com SECRETVAULT_CONFIG.
/// </summary>
public sealed class VaultConfig
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string Url { get; set; } = string.Empty;

    public string Token { get; set; } = string.Empty;

    public static string DefaultPath
    {
        get
        {
            var overridePath = Environment.GetEnvironmentVariable("SECRETVAULT_CONFIG");
            if (!string.IsNullOrWhiteSpace(overridePath))
            {
                return overridePath;
            }

            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(profile, ".secretvault", "config.json");
        }
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Url) && !string.IsNullOrWhiteSpace(Token);

    /// <summary>Carrega a configuração (env vars têm precedência sobre o arquivo).</summary>
    public static VaultConfig Load()
    {
        var url = Environment.GetEnvironmentVariable("SECRETVAULT_URL");
        var token = Environment.GetEnvironmentVariable("SECRETVAULT_TOKEN");

        if ((string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(token)) && File.Exists(DefaultPath))
        {
            try
            {
                var stored = JsonSerializer.Deserialize<VaultConfig>(File.ReadAllText(DefaultPath), JsonOptions);
                url ??= stored?.Url;
                token ??= stored?.Token;
            }
            catch (JsonException)
            {
                // arquivo corrompido: segue apenas com as variáveis de ambiente
            }
        }

        return new VaultConfig { Url = url ?? string.Empty, Token = token ?? string.Empty };
    }

    /// <summary>Salva a configuração com permissões restritas (0700 dir, 0600 arquivo).</summary>
    public static void Save(string url, string token)
    {
        var path = DefaultPath;
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        RestrictPermissions(directory, isDirectory: true);

        File.WriteAllText(path, JsonSerializer.Serialize(new VaultConfig { Url = url, Token = token }, JsonOptions));
        RestrictPermissions(path, isDirectory: false);
    }

    private static void RestrictPermissions(string path, bool isDirectory)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return; // Windows: ACLs do usuário via %USERPROFILE%
        }

        var mode = isDirectory
            ? System.IO.UnixFileMode.UserRead | System.IO.UnixFileMode.UserWrite | System.IO.UnixFileMode.UserExecute
            : System.IO.UnixFileMode.UserRead | System.IO.UnixFileMode.UserWrite;
        File.SetUnixFileMode(path, mode);
    }
}
