namespace DocIndexPipeline.Contracts;

public sealed record PortalFilter(string? Q, string? Tipo, int? Ano, string? Setor, string? Tag);

public class PortalExportRow
{
    public string DocumentId { get; set; } = "";
    public string VersionId { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Tipo { get; set; } = "outro";
    public string? Numero { get; set; }
    public int? Ano { get; set; }
    public string? Data { get; set; }
    public string? Origem { get; set; }
    public string? Tags { get; set; }
    public int Versao { get; set; }
    public string Hash { get; set; } = "";
    public string? Nota { get; set; }
    public string AtualizadoEm { get; set; } = "";
}

public sealed class PortalHit : PortalExportRow
{
    public string? Snippet { get; set; }
    public double Score { get; set; }
}

/// <summary>Status: ok, desativado (sem vault) ou indisponivel (falha; a busca em documentos segue valendo).</summary>
public sealed record NotesResult(string Status, string? Mensagem, IReadOnlyList<PortalNote> Items);
public sealed record PortalNote(string Path, string Snippet, double Score, string? DocumentId);
public sealed record PortalSearchResponse(int Page, int PageSize, long Total, IReadOnlyList<PortalHit> Items, NotesResult Notas);

public sealed class PortalDocument
{
    public string DocumentId { get; set; } = "";
    public string ExternalKey { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Tipo { get; set; } = "outro";
    public string? Numero { get; set; }
    public int? Ano { get; set; }
    public string? Data { get; set; }
    public string? Origem { get; set; }
    public string? Tags { get; set; }
    public string? Nota { get; set; }
    public IReadOnlyList<PortalVersion> Versoes { get; set; } = [];
}

public sealed class PortalVersion
{
    public string VersionId { get; set; } = "";
    public int Versao { get; set; }
    public string Status { get; set; } = "";
    public string? Erro { get; set; }
    public string Hash { get; set; } = "";
    public string CriadaEm { get; set; } = "";
}

public sealed record MetadataPayload(string? Tipo, string? Numero, string? Ano, string? DataDocumento, string? Origem, string? Tags);
public sealed record NoteExport(string Path, bool Criada, int Versao);
public sealed record Backlink(string Source, string Title, int Line, string? Context);

/// <summary>Status: ok, sem-nota, desativado ou indisponivel.</summary>
public sealed record BacklinksResponse(string Status, string? Mensagem, string? Nota, IReadOnlyList<Backlink> Items);

public sealed class AuditEntry
{
    public long Id { get; set; }
    public string CriadoEm { get; set; } = "";
    public string Acao { get; set; } = "";
    public string? DocumentId { get; set; }
    public string? VersionId { get; set; }
    public string Detalhe { get; set; } = "";
}
