using System.CommandLine;

namespace SecretVault.Cli.Commands;

/// <summary>vault login — grava URL+token no arquivo local restrito (ou usa --token-stdin).</summary>
internal static class LoginCommand
{
    public static Command Create()
    {
        var urlOption = new Option<string>("--url")
        {
            Description = "URL base da API (ex.: http://localhost:8080)",
            Required = true,
        };
        var tokenOption = new Option<string>("--token")
        {
            Description = "Token de acesso (prefira --token-stdin para não deixar no histórico do shell)",
        };
        var tokenStdinOption = new Option<bool>("--token-stdin")
        {
            Description = "Lê o token da entrada padrão (uma linha)",
        };

        var command = new Command("login", "Configura a URL da API e o token em arquivo local com permissão restrita.");
        command.Options.Add(urlOption);
        command.Options.Add(tokenOption);
        command.Options.Add(tokenStdinOption);

        command.SetAction(async parseResult =>
        {
            var url = parseResult.GetValue(urlOption)?.Trim();
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out _))
            {
                return Ui.Fail("--url inválida: informe a URL base da API (ex.: http://localhost:8080)");
            }

            var token = parseResult.GetValue(tokenOption)?.Trim();
            if (parseResult.GetValue(tokenStdinOption))
            {
                Ui.Info("Cole o token e pressione Enter:");
                token = (await Console.In.ReadLineAsync())?.Trim();
            }

            if (string.IsNullOrWhiteSpace(token))
            {
                return Ui.Fail("forneça o token com --token ou --token-stdin");
            }

            VaultConfig.Save(url, token);

            // Confere a conectividade e as credenciais imediatamente.
            var client = new VaultApiClient(VaultConfig.Load());
            try
            {
                await client.EnsureReachableAsync(CancellationToken.None);
                Ui.Info($"configuração salva em {VaultConfig.DefaultPath} (permissão 0600) — API acessível.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"aviso: não foi possível validar a conexão agora ({ex.Message}).");
                Ui.Info($"configuração mesmo assim salva em {VaultConfig.DefaultPath}.");
                return 0;
            }
        });

        return command;
    }
}
