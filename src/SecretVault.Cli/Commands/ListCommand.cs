using System.CommandLine;

namespace SecretVault.Cli.Commands;

/// <summary>vault list &lt;project&gt; &lt;env&gt; — tabela com chaves, versões e datas.</summary>
internal static class ListCommand
{
    public static Command Create()
    {
        var projectArgument = new Argument<string>("project") { Description = "Nome do projeto (slug)." };
        var envArgument = new Argument<string>("env") { Description = "Ambiente: dev, staging ou prod." };
        var includeValuesOption = new Option<bool>("--values")
        {
            Description = "Inclui a coluna de valores (exige token com permissão read:value)",
        };

        var command = new Command("list", "Lista chaves, versões e datas de atualização em tabela.");
        command.Arguments.Add(projectArgument);
        command.Arguments.Add(envArgument);
        command.Options.Add(includeValuesOption);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var project = parseResult.GetValue(projectArgument)!;
            var environment = parseResult.GetValue(envArgument)!;
            var includeValues = parseResult.GetValue(includeValuesOption);

            try
            {
                var client = VaultApiClient.Create();
                var secrets = await client.ListSecretsAsync(project, environment, includeValues, cancellationToken);
                if (secrets.Count == 0)
                {
                    Ui.Info("nenhum segredo ativo neste ambiente.");
                    return 0;
                }

                string[] headers = includeValues
                    ? ["KEY", "VER.", "ATUALIZADO", "ESTADO", "VALOR"]
                    : ["KEY", "VER.", "ATUALIZADO", "ESTADO"];
                var rows = secrets.Select(secret =>
                {
                    var updatedAt = secret.UpdatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                    var state = secret.IsActive ? "ativo" : "revogado";
                    var cells = new List<string> { secret.Key, secret.CurrentVersion.ToString(), updatedAt, state };
                    if (includeValues)
                    {
                        cells.Add(secret.Value ?? "");
                    }

                    return cells.ToArray();
                }).ToList();

                Ui.Table(headers, rows);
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
