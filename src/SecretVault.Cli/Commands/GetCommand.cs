using System.CommandLine;

namespace SecretVault.Cli.Commands;

/// <summary>vault get &lt;project&gt; &lt;env&gt; KEY [--version N] — imprime o valor (use --quiet para pipes).</summary>
internal static class GetCommand
{
    public static Command Create()
    {
        var projectArgument = new Argument<string>("project") { Description = "Nome do projeto (slug)." };
        var envArgument = new Argument<string>("env") { Description = "Ambiente: dev, staging ou prod." };
        var keyArgument = new Argument<string>("key") { Description = "Nome da chave do segredo." };
        var versionOption = new Option<int?>("--version") { Description = "Versão específica (padrão: última ativa)." };
        var quietOption = new Option<bool>("--quiet") { Description = "Imprime apenas o valor (útil para pipes)." };

        var command = new Command("get", "Exibe o valor de um segredo (descriptografado).");
        command.Arguments.Add(projectArgument);
        command.Arguments.Add(envArgument);
        command.Arguments.Add(keyArgument);
        command.Options.Add(versionOption);
        command.Options.Add(quietOption);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var project = parseResult.GetValue(projectArgument)!;
            var environment = parseResult.GetValue(envArgument)!;
            var key = parseResult.GetValue(keyArgument)!;
            var version = parseResult.GetValue(versionOption);
            var quiet = parseResult.GetValue(quietOption);

            try
            {
                var client = VaultApiClient.Create();
                var secret = await client.GetSecretAsync(project, environment, key, version, cancellationToken);
                if (quiet)
                {
                    Console.Write(secret.Value);
                    if (!secret.Value.EndsWith('\n'))
                    {
                        Console.WriteLine();
                    }
                }
                else
                {
                    var updatedAt = secret.UpdatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                    Ui.Info($"{secret.Key} (versão {secret.Version}, atualizado {updatedAt}):");
                    Console.WriteLine(secret.Value);
                }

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
