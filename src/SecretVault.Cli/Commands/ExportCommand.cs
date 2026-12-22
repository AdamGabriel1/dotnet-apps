using System.CommandLine;

namespace SecretVault.Cli.Commands;

/// <summary>
/// vault export &lt;project&gt; &lt;env&gt; --format env|json --out .env [--dry-run]
/// Sem --out, escreve no stdout. O arquivo gerado recebe permissão 0600.
/// </summary>
internal static class ExportCommand
{
    public static Command Create()
    {
        var projectArgument = new Argument<string>("project") { Description = "Nome do projeto (slug)." };
        var envArgument = new Argument<string>("env") { Description = "Ambiente: dev, staging ou prod." };
        var formatOption = new Option<string>("--format", ["-f"])
        {
            Description = "Formato: env ou json (padrão: env)",
        };
        formatOption.DefaultValueFactory = _ => "env";
        var outOption = new Option<string>("--out", ["-o"]) { Description = "Arquivo de saída (permissão 0600)." };
        var dryRunOption = new Option<bool>("--dry-run")
        {
            Description = "Não grava arquivo: apenas imprime o que seria gerado",
        };

        var command = new Command("export", "Gera o arquivo .env (ou JSON) com os segredos ativos.");
        command.Arguments.Add(projectArgument);
        command.Arguments.Add(envArgument);
        command.Options.Add(formatOption);
        command.Options.Add(outOption);
        command.Options.Add(dryRunOption);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var project = parseResult.GetValue(projectArgument)!;
            var environment = parseResult.GetValue(envArgument)!;
            var format = parseResult.GetValue(formatOption)?.Trim().ToLowerInvariant();
            var outPath = parseResult.GetValue(outOption);
            var dryRun = parseResult.GetValue(dryRunOption);

            if (format is not ("env" or "json"))
            {
                return Ui.Fail("--format inválido: use 'env' ou 'json'");
            }

            if (dryRun && string.IsNullOrWhiteSpace(outPath))
            {
                Ui.Info("dry-run sem --out: a saída já iria para stdout.");
            }

            try
            {
                var client = VaultApiClient.Create();
                var content = await client.ExportAsync(project, environment, format, cancellationToken);

                if (string.IsNullOrWhiteSpace(outPath))
                {
                    Console.Write(content);
                    return 0;
                }

                if (dryRun)
                {
                    Ui.Info($"[dry-run] conteúdo que seria gravado em {outPath}:");
                    Console.Write(content);
                    return 0;
                }

                var target = Path.GetFullPath(outPath);
                await File.WriteAllTextAsync(target, content, cancellationToken);
                RestrictFilePermissions(target);
                Ui.Info($"ok: {content.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length - 1} segredos exportados para {target} (permissão 0600)");
                return 0;
            }
            catch (Exception ex)
            {
                return Ui.Fail(ex.Message);
            }
        });

        return command;
    }

    private static void RestrictFilePermissions(string path)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            File.SetUnixFileMode(path, System.IO.UnixFileMode.UserRead | System.IO.UnixFileMode.UserWrite);
        }
    }
}
