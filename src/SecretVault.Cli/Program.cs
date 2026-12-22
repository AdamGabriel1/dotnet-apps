using System.CommandLine;
using SecretVault.Cli.Commands;

var rootCommand = new RootCommand(
    """
    SecretVault CLI — cliente do Cofre de Segredos e Configuração Versionada.

    Uso típico:
      vault login --url http://localhost:8080 --token-stdin
      vault set meu-app dev DATABASE_HOST=db-interno
      vault get meu-app dev DATABASE_HOST
      vault list meu-app dev
      vault export meu-app prod --format env --out .env
      vault audit meu-app --limit 20

    Configuração: ~/.secretvault/config.json (permissão 0600) ou as variáveis
    SECRETVAULT_URL / SECRETVAULT_TOKEN.
    """);

rootCommand.Subcommands.Add(LoginCommand.Create());
rootCommand.Subcommands.Add(SetCommand.Create());
rootCommand.Subcommands.Add(GetCommand.Create());
rootCommand.Subcommands.Add(ListCommand.Create());
rootCommand.Subcommands.Add(ExportCommand.Create());
rootCommand.Subcommands.Add(AuditCommand.Create());

var parseResult = rootCommand.Parse(args);

return await parseResult.InvokeAsync(
    new InvocationConfiguration
    {
        EnableDefaultExceptionHandler = true,
    },
    CancellationToken.None);
