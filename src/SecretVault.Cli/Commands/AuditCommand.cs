using System.CommandLine;

namespace SecretVault.Cli.Commands;

/// <summary>vault audit &lt;project&gt; — últimos eventos de auditoria do projeto.</summary>
internal static class AuditCommand
{
    public static Command Create()
    {
        var projectArgument = new Argument<string>("project") { Description = "Filtro por projeto (slug)." };
        var envOption = new Option<string>("--env") { Description = "Filtro por ambiente (dev/staging/prod)." };
        var limitOption = new Option<int>("--limit") { Description = "Máximo de eventos (padrão 20, máx. 200)." };
        limitOption.DefaultValueFactory = _ => 20;

        var command = new Command("audit", "Mostra os últimos eventos de auditoria de um projeto.");
        command.Arguments.Add(projectArgument);
        command.Options.Add(envOption);
        command.Options.Add(limitOption);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var project = parseResult.GetValue(projectArgument)!;
            var environment = parseResult.GetValue(envOption);
            var limit = Math.Clamp(parseResult.GetValue(limitOption), 1, 200);

            try
            {
                var client = VaultApiClient.Create();
                var result = await client.QueryAuditAsync(project, environment, page: 1, pageSize: limit, cancellationToken);
                if (result.Items.Count == 0)
                {
                    Ui.Info("nenhum evento de auditoria para os filtros informados.");
                    return 0;
                }

                string[] headers = ["HORÁRIO (UTC)", "EVENTO", "AMBIENTE", "CHAVE", "ATOR", "DETALHE"];
                var rows = result.Items
                    .Select(entry => new string[]
                    {
                        entry.OccurredAtUtc.ToString("yyyy-MM-dd HH:mm:ss"),
                        entry.Event,
                        entry.Environment ?? "-",
                        entry.SecretKey ?? "-",
                        entry.ActorLabel ?? entry.ActorId ?? "-",
                        entry.Detail ?? "-",
                    })
                    .ToList();

                Ui.Table(headers, rows);
                Ui.Info($"mostrando {result.Items.Count} de {result.Total} eventos (página 1 de {Math.Max(result.TotalPages, 1)})");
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
