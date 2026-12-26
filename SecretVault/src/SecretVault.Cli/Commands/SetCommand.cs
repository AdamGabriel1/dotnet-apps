using System.CommandLine;
using System.Text.RegularExpressions;

namespace SecretVault.Cli.Commands;

/// <summary>
/// vault set &lt;project&gt; &lt;env&gt; KEY=VALUE
/// Com --stdin, o valor vem da entrada padrão (não fica no histórico do shell).
/// </summary>
internal static partial class SetCommand
{
    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_.-]{0,255}$", RegexOptions.Compiled)]
    private static partial Regex KeyPattern();

    public static Command Create()
    {
        var projectArgument = new Argument<string>("project") { Description = "Nome do projeto (slug)." };
        var envArgument = new Argument<string>("env") { Description = "Ambiente: dev, staging ou prod." };
        var pairArgument = new Argument<string?>("KEY=VALUE")
        {
            Description = "Par chave=valor (ou apenas KEY com --stdin para ler o valor da entrada padrão)",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var stdinOption = new Option<bool>("--stdin")
        {
            Description = "Lê o valor da entrada padrão (recomendado para não expor o segredo no shell)",
        };

        var command = new Command("set", "Cria ou atualiza um segredo (sempre gera a versão N+1).");
        command.Arguments.Add(projectArgument);
        command.Arguments.Add(envArgument);
        command.Arguments.Add(pairArgument);
        command.Options.Add(stdinOption);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var project = parseResult.GetValue(projectArgument)!;
            var environment = parseResult.GetValue(envArgument)!;
            var pair = parseResult.GetValue(pairArgument);
            var readFromStdin = parseResult.GetValue(stdinOption);

            string key;
            string? inlineValue = null;
            if (pair is null)
            {
                if (!readFromStdin)
                {
                    return Ui.Fail("informe KEY=VALUE (ou use --stdin para ler o valor da entrada padrão)");
                }

                Ui.Info("Informe o segredo no formato CHAVE e o valor via stdin (Ctrl+D para encerrar).");
                key = (await Console.In.ReadLineAsync(cancellationToken))?.Trim() ?? string.Empty;
            }
            else
            {
                var separator = pair.IndexOf('=');
                if (separator <= 0)
                {
                    if (!readFromStdin)
                    {
                        return Ui.Fail("formato esperado: KEY=VALUE (ou KEY com --stdin)");
                    }

                    key = pair;
                }
                else
                {
                    key = pair[..separator];
                    inlineValue = pair[(separator + 1)..];
                }
            }

            if (!KeyPattern().IsMatch(key))
            {
                return Ui.Fail("nome de chave inválido: use letras, dígitos, '_', '.', '-' (iniciando por letra ou '_')");
            }

            string value;
            if (readFromStdin && inlineValue is null)
            {
                value = await Console.In.ReadToEndAsync(cancellationToken);
            }
            else
            {
                value = inlineValue ?? string.Empty;
            }

            try
            {
                var client = VaultApiClient.Create();
                var result = await client.SetSecretAsync(project, environment, key, value, cancellationToken);
                Ui.Info($"ok: {result.Key} → versão {result.Version} ({result.UpdatedAtUtc:yyyy-MM-dd HH:mm} UTC)");
                return 0;
            }
            catch (Exception ex)
            {
                return Ui.Fail(ex.Message);
            }
        });

        return command;
    }
}
