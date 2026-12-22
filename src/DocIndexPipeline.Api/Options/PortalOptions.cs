namespace DocIndexPipeline.Options;

/// <summary>Integrações do Portal. Tudo é opcional: o que faltar só desliga o recurso correspondente.</summary>
public sealed class PortalOptions
{
    /// <summary>MDFORGE_VAULT_PATH: caminho absoluto do vault.</summary>
    public string? VaultPath { get; set; }

    /// <summary>PORTAL_WATCH_DIR: pasta monitorada. A primeira subpasta vira o setor.</summary>
    public string? WatchDir { get; set; }

    /// <summary>GOSEARCH_URL: endereço local do gosearch-fts. Sem ela, a busca nas notas usa o mdforge.</summary>
    public string? GosearchUrl { get; set; }

    /// <summary>MDFORGE_BIN: executável do mdforge.</summary>
    public string MdforgeBin { get; set; } = "mdforge";
}
