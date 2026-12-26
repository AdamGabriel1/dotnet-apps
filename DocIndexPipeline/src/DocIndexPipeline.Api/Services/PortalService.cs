using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using DocIndexPipeline.Contracts;
using DocIndexPipeline.Domain;
using DocIndexPipeline.Infrastructure.Database;

namespace DocIndexPipeline.Services;

/// <summary>Portal de Atas, Leis e Memorandos: busca unificada, detalhes, auditoria e notas no vault.</summary>
public sealed partial class PortalService(ISqliteConnectionFactory db, VaultService vault, ILogger<PortalService> logger)
{
    // O portal trabalha com a última versão indexada; as anteriores ficam no histórico e no diff.
    private const string From = """
        FROM Documents D JOIN DocumentVersions DV ON DV.DocumentId = D.Id
         AND DV.Version = (SELECT MAX(Version) FROM DocumentVersions WHERE DocumentId = D.Id AND Status = 'Indexed')
        """;
    private const string Fields = """
        D.Id AS DocumentId, DV.Id AS VersionId, D.FileName, D.Tipo, D.Numero, D.Ano, D.DataDocumento AS Data,
        D.Origem, D.Tags, DV.Version AS Versao, DV.ContentHash AS Hash, D.Nota, D.UpdatedAt AS AtualizadoEm
        """;
    private const string Marcador = "<!-- portal:inicio (este bloco é refeito pelo portal; escreva fora dele) -->";
    private const string MarcadorFim = "<!-- portal:fim -->";
    private static readonly string[] Gerenciados = ["id", "tipo", "numero", "ano", "versao", "hash", "data", "origem", "tags"];
    private static readonly JsonSerializerOptions Yaml = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly SemaphoreSlim NoteGate = new(1);

    /// <summary>Registra um evento de auditoria.</summary>
    public static void Audit(IDbConnection con, string acao, string? documentId, string? versionId, string detalhe) =>
        con.Execute("INSERT INTO AuditLog (Acao, DocumentId, VersionId, Detalhe) VALUES (@acao, @documentId, @versionId, @detalhe)",
            new { acao, documentId, versionId, detalhe });

    private static (string Sql, string Order, object Args) Query(PortalFilter f, int limit = 0, long offset = 0)
    {
        var fts = BuildFts(f.Q);
        var where = new List<string>();
        if (fts is not null) where.Add("DocumentFts MATCH @fts");
        if (f.Tipo is not null) where.Add("D.Tipo = @Tipo");
        if (f.Ano is not null) where.Add("D.Ano = @Ano");
        if (f.Setor is not null) where.Add("instr(lower(D.Origem), lower(@Setor)) > 0");
        if (f.Tag is not null) where.Add("instr(',' || lower(replace(D.Tags, ', ', ',')) || ',', ',' || lower(@Tag) || ',') > 0");
        return ($"{From} {(fts is null ? "" : "JOIN DocumentFts ON DocumentFts.VersionId = DV.Id")}"
                + (where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where)),
            fts is null ? "ORDER BY D.Ano DESC, D.DataDocumento DESC, D.UpdatedAt DESC, D.Id" : $"ORDER BY {Rank}, D.Id",
            new { fts, f.Tipo, f.Ano, f.Setor, f.Tag, limit, offset });
    }

    // Chave e nome do arquivo pesam mais: procurar "lei 14/2019" traz a lei antes de quem a cita.
    private const string Rank = "bm25(DocumentFts, 0, 0, 5, 3, 1)";

    public async Task<PortalSearchResponse> SearchAsync(PortalFilter f, int page, int pageSize, CancellationToken ct)
    {
        var (sql, order, args) = Query(f, pageSize, (page - 1L) * pageSize);
        var ranked = BuildFts(f.Q) is not null;
        using var con = db.Create();
        con.Open();
        var total = await con.ExecuteScalarAsync<long>(new CommandDefinition("SELECT COUNT(*) " + sql, args, cancellationToken: ct));
        var items = (await con.QueryAsync<PortalHit>(new CommandDefinition($"""
            SELECT {Fields}, {(ranked
                ? $"snippet(DocumentFts, 4, '<mark>', '</mark>', ' … ', 24) AS Snippet, {Rank} AS Score"
                : "substr(DV.ExtractedText, 1, 220) AS Snippet, 0.0 AS Score")}
            {sql} {order} LIMIT @limit OFFSET @offset
            """, args, cancellationToken: ct))).ToList();

        // As notas acompanham só a primeira página: têm lista e relevância próprias.
        var notes = page == 1 && ranked ? await SearchNotesAsync(f, ct) : new NotesResult(vault.Configured ? "ok" : "desativado", null, []);
        return new PortalSearchResponse(page, pageSize, total, items, notes);
    }

    private async Task<NotesResult> SearchNotesAsync(PortalFilter f, CancellationToken ct)
    {
        if (!vault.Configured) return new("desativado", "Vault não configurado (MDFORGE_VAULT_PATH).", []);
        try
        {
            var found = new List<PortalNote>();
            foreach (var hit in await vault.SearchAsync(f.Q!, ct))
            {
                string? text;
                try { text = vault.Read(hit.Path); }
                catch (VaultException) { continue; } // link simbólico, sem permissão etc.
                if (text is null) continue;
                var meta = VaultService.FrontMatter(text.Replace("\r\n", "\n"));
                string? Field(string name) => meta.GetValueOrDefault(name)?.FirstOrDefault();
                if (f.Tipo is not null && !string.Equals(Field("tipo"), f.Tipo, StringComparison.OrdinalIgnoreCase)) continue;
                if (f.Ano is not null && Field("ano") != f.Ano.Value.ToString(CultureInfo.InvariantCulture)) continue;
                if (f.Setor is not null && Field("origem")?.Contains(f.Setor, StringComparison.OrdinalIgnoreCase) != true) continue;
                if (f.Tag is not null && meta.GetValueOrDefault("tags")?.Contains(f.Tag, StringComparer.OrdinalIgnoreCase) != true
                    && !Regex.IsMatch(text, $@"(?<!\S)#{Regex.Escape(f.Tag)}(?![\w/-])", RegexOptions.IgnoreCase)) continue;
                found.Add(new PortalNote(hit.Path, hit.Snippet, hit.Score, Field("id")));
                if (found.Count == 20) break;
            }
            return new("ok", null, found);
        }
        catch (VaultException ex)
        {
            logger.LogWarning("Busca nas notas indisponível: {Error}", ex.Message);
            return new("indisponivel", ex.Message, []);
        }
    }

    /// <summary>Consulta livre em expressão FTS5 segura. "14/2019" também encontra "014/2019". Null se não há o que buscar.</summary>
    public static string? BuildFts(string? q)
    {
        static string Phrase(string t) => $"\"{t.Replace("\"", "\"\"")}\" *";
        var terms = (q ?? "").Split(default(char[]), StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Any(char.IsLetterOrDigit))
            .Select(t => NumeroAnoRegex().Match(t) is { Success: true } m
                ? "(" + string.Join(" OR ", new[] { m.Groups[1].Value, m.Groups[1].Value.PadLeft(3, '0') }.Distinct()
                    .Select(n => Phrase($"{n}/{m.Groups[2].Value}"))) + ")"
                : Phrase(t));
        var text = string.Join(" AND ", terms);
        return text.Length == 0 ? null : text;
    }

    /// <summary>Linhas filtradas para exportação, sem carregar tudo em memória.</summary>
    public async IAsyncEnumerable<PortalExportRow> ExportAsync(PortalFilter f)
    {
        var (sql, order, args) = Query(f);
        using var con = (Microsoft.Data.Sqlite.SqliteConnection)db.Create();
        con.Open();
        await foreach (var row in con.QueryUnbufferedAsync<PortalExportRow>($"SELECT {Fields} {sql} {order}", args))
            yield return row;
    }

    public PortalDocument? Get(string id)
    {
        using var con = db.Create();
        con.Open();
        var doc = con.QueryFirstOrDefault<PortalDocument>("""
            SELECT Id AS DocumentId, ExternalKey, FileName, Tipo, Numero, Ano, DataDocumento AS Data, Origem, Tags, Nota
            FROM Documents WHERE Id = @id
            """, new { id });
        if (doc is not null)
            doc.Versoes = con.Query<PortalVersion>("""
                SELECT Id AS VersionId, Version AS Versao, Status, Error AS Erro, ContentHash AS Hash, CreatedAt AS CriadaEm
                FROM DocumentVersions WHERE DocumentId = @id ORDER BY Version DESC
                """, new { id }).ToList();
        return doc;
    }

    public string? GetText(string id, int? versao)
    {
        using var con = db.Create();
        con.Open();
        return con.QueryFirstOrDefault<string>("""
            SELECT ExtractedText FROM DocumentVersions
            WHERE DocumentId = @id AND Status = 'Indexed' AND (@versao IS NULL OR Version = @versao)
            ORDER BY Version DESC LIMIT 1
            """, new { id, versao });
    }

    /// <summary>Substitui a classificação inteira. Devolve false se o documento não existe.</summary>
    public bool UpdateMetadata(string id, DocMetadata? m, string? tags)
    {
        using var con = db.Create();
        con.Open();
        using var tx = con.BeginTransaction();
        if (con.Execute("""
            UPDATE Documents SET Tipo = @Tipo, Numero = @Numero, Ano = @Ano, DataDocumento = @Data, Origem = @Origem,
                Tags = @tags, UpdatedAt = datetime('now') WHERE Id = @id
            """, new { id, Tipo = m?.Tipo ?? "outro", m?.Numero, m?.Ano, m?.Data, m?.Origem, tags }, tx) == 0) return false;
        con.Execute("INSERT INTO AuditLog (Acao, DocumentId, Detalhe) VALUES ('metadados', @id, @d)",
            new { id, d = $"tipo={m?.Tipo ?? "outro"}; numero={m?.Numero}; ano={m?.Ano}; data={m?.Data}; origem={m?.Origem}; tags={tags}" }, tx);
        tx.Commit();
        return true;
    }

    public IReadOnlyList<AuditEntry> GetAudit(string? documentId, int page)
    {
        using var con = db.Create();
        con.Open();
        return con.Query<AuditEntry>("""
            SELECT Id, CriadoEm, Acao, DocumentId, VersionId, Detalhe FROM AuditLog
            WHERE @documentId IS NULL OR DocumentId = @documentId ORDER BY Id DESC LIMIT 100 OFFSET @offset
            """, new { documentId, offset = (page - 1L) * 100 }).ToList();
    }

    public async Task<BacklinksResponse?> BacklinksAsync(string id, CancellationToken ct)
    {
        var doc = Get(id);
        if (doc is null) return null;
        if (!vault.Configured) return new("desativado", "Vault não configurado (MDFORGE_VAULT_PATH).", null, []);
        if (doc.Nota is null) return new("sem-nota", "Gere a nota deste documento para ver quem o cita.", null, []);
        try { return new("ok", null, doc.Nota, await vault.BacklinksAsync(doc.Nota, ct)); }
        catch (VaultException ex) { return new("indisponivel", ex.Message, doc.Nota, []); }
    }

    /// <summary>
    /// Cria ou atualiza a nota do documento. Só o bloco entre os marcadores e os campos do portal no
    /// frontmatter são refeitos; o resto da nota é do usuário. Null se o documento não tem versão indexada.
    /// </summary>
    public async Task<NoteExport?> ExportNoteAsync(string id, CancellationToken ct)
    {
        await NoteGate.WaitAsync(ct);
        try
        {
            using var con = db.Create();
            con.Open();
            var doc = con.QueryFirstOrDefault<PortalHit>($"SELECT {Fields} {From} WHERE D.Id = @id", new { id });
            if (doc is null) return null;
            var text = GetText(id, doc.Versao) ?? "";

            var name = NoteName(doc);
            // Um arquivo com esse nome que não seja deste documento nunca é tocado.
            var path = doc.Nota ?? $"portal/{name}.md";
            var old = vault.Read(path);
            if (old is not null && Owner(old) != id)
            {
                path = $"portal/{name}-{id[..8]}.md";
                old = vault.Read(path);
                if (old is not null && Owner(old) != id)
                    throw new VaultException($"Já existe uma nota de outra origem em {path}.");
            }
            vault.Write(path, Merge(old, doc, Compose(doc, text, Related(con, doc, text))));
            con.Execute("UPDATE Documents SET Nota = @path WHERE Id = @id", new { path, id });
            Audit(con, "nota", id, doc.VersionId, $"{(old is null ? "criada" : "atualizada")}: {path}");
            logger.LogInformation("Nota {Path} gravada para o documento {DocId} v{Version}", path, id, doc.Versao);
            return new NoteExport(path, old is null, doc.Versao);
        }
        finally { NoteGate.Release(); }
    }

    private static string? Owner(string note) =>
        VaultService.FrontMatter(note.Replace("\r\n", "\n")).GetValueOrDefault("id")?.FirstOrDefault();

    private static string NoteName(PortalHit d)
    {
        if (d.Nota is not null) return Path.GetFileNameWithoutExtension(d.Nota);
        var name = new DocMetadata(d.Tipo, d.Numero, d.Ano, d.Data, d.Origem).Key ?? DocMetadata.Slug(Path.GetFileNameWithoutExtension(d.FileName));
        return name.Length == 0 ? "documento" : name;
    }

    private static string Title(PortalHit d) => d.Tipo == "outro" || d.Numero is null
        ? Path.GetFileNameWithoutExtension(d.FileName)
        : $"{char.ToUpperInvariant(d.Tipo[0])}{d.Tipo[1..]} {d.Numero}{(d.Ano is null ? "" : "/" + d.Ano)}";

    /// <summary>Normas citadas no texto, como "Lei nº 14/2019" ou "Decreto nº 7, de 2 de maio de 2020".</summary>
    private static List<(string Label, string? Note)> Related(IDbConnection con, PortalHit doc, string text)
    {
        var found = new Dictionary<string, (string, string?)>();
        foreach (Match m in CitacaoRegex().Matches(text))
        {
            var (tipo, numero) = (m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value.TrimEnd('.'));
            var ano = int.Parse(m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value, CultureInfo.InvariantCulture);
            var pad = DocMetadata.PadNumero(numero);
            if (found.ContainsKey($"{tipo}{pad}{ano}") || found.Count == 100) continue;
            var target = con.Query<PortalHit>("""
                SELECT Id AS DocumentId, FileName, Tipo, Numero, Ano, DataDocumento AS Data, Origem, Nota
                FROM Documents WHERE Tipo = @tipo AND Ano = @ano AND Numero IS NOT NULL
                """, new { tipo, ano }).Where(d => DocMetadata.PadNumero(d.Numero!) == pad)
                .OrderBy(d => d.Origem != doc.Origem).FirstOrDefault(); // no mesmo setor primeiro
            if (target?.DocumentId == doc.DocumentId) continue;
            found[$"{tipo}{pad}{ano}"] = ($"{char.ToUpperInvariant(tipo[0])}{tipo[1..]} {numero}/{ano}", target is null ? null : NoteName(target));
        }
        return found.Values.ToList();
    }

    private static string Compose(PortalHit d, string text, List<(string Label, string? Note)> related)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var ementa = lines.FirstOrDefault(l => EmentaRegex().IsMatch(l));
        var trechos = lines.Where(l => l.Length >= 25 && l != ementa).Take(3)
            .Concat(lines.Where(l => DestaqueRegex().IsMatch(l)).Take(5)).Distinct();
        var sb = new StringBuilder();
        sb.Append($"# {Escape(Title(d))}\n\n");
        if (ementa is not null) sb.Append($"**Ementa:** {Escape(ementa)}\n\n");
        sb.Append($"- Arquivo: {Escape(d.FileName)}\n- Versão: {d.Versao}\n");
        if (d.Data is not null) sb.Append($"- Data: {d.Data}\n");
        if (d.Origem is not null) sb.Append($"- Origem: {Escape(d.Origem)}\n");
        if (d.Tags is not null)
            sb.Append("- Tags: " + string.Join(' ', Tags(d).Select(t => "#" + NaoTagRegex().Replace(t, "-"))) + "\n");
        sb.Append("\n## Trechos\n\n");
        foreach (var t in trechos) sb.Append($"> {Escape(t)}\n\n");
        if (related.Count > 0)
        {
            sb.Append("## Normas citadas\n\n");
            foreach (var (label, note) in related)
                sb.Append(note is null ? $"- {label} (fora da base)\n" : $"- [[{note}|{label}]]\n");
        }
        return sb.ToString().TrimEnd();
    }

    private static string Merge(string? old, PortalHit d, string content)
    {
        string Y(string? s) => s is null ? "null" : JsonSerializer.Serialize(s, Yaml); // texto JSON é YAML válido
        var front = new StringBuilder("---\n")
            .Append($"id: {Y(d.DocumentId)}\ntipo: {d.Tipo}\nnumero: {Y(d.Numero)}\nano: {d.Ano?.ToString(CultureInfo.InvariantCulture) ?? "null"}\n")
            .Append($"versao: {d.Versao}\nhash: {Y(d.Hash)}\ndata: {Y(d.Data)}\norigem: {Y(d.Origem)}\n")
            .Append($"tags: [{string.Join(", ", Tags(d).Select(Y))}]\n");
        var crlf = old?.Contains("\r\n") == true;
        var (lines, body) = VaultService.SplitFrontMatter(old?.Replace("\r\n", "\n") ?? "");
        var mine = false;
        foreach (var line in lines)
        {
            // Linhas de continuação (recuo ou "- item") seguem o campo a que pertencem.
            if (line.Length > 0 && line[0] is not (' ' or '\t' or '-')) mine = Gerenciados.Contains(line.Split(':')[0]);
            if (!mine) front.Append(line).Append('\n');
        }
        var block = $"{Marcador}\n{content}\n{MarcadorFim}";
        var start = body.IndexOf("<!-- portal:inicio", StringComparison.Ordinal);
        var end = start < 0 ? -1 : body.IndexOf(MarcadorFim, start, StringComparison.Ordinal);
        body = end >= 0 ? body[..start] + block + body[(end + MarcadorFim.Length)..]
            : $"\n{block}\n" + (string.IsNullOrWhiteSpace(body) ? "\n## Anotações\n\n" : "\n" + body.TrimStart('\n'));
        var note = front.Append("---\n").Append(body).ToString();
        return crlf ? note.Replace("\n", "\r\n") : note;
    }

    private static IEnumerable<string> Tags(PortalHit d) =>
        (d.Tags ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // Texto do documento não pode criar links, tags, títulos nem fechar o bloco do portal.
    private static string Escape(string s) =>
        EspecialRegex().Replace((s.Length > 400 ? s[..400] + "…" : s).Replace('\n', ' ').Replace('\r', ' '), @"\$0");

    [GeneratedRegex(@"[\\\[\]#<>*`]")] private static partial Regex EspecialRegex();
    [GeneratedRegex(@"[^\p{L}\d_/-]+")] private static partial Regex NaoTagRegex();
    [GeneratedRegex(@"^0*(\d+)/(\d{4})$")] private static partial Regex NumeroAnoRegex();
    [GeneratedRegex(@"^(ementa|súmula|assunto|pauta|dispõe|institui|altera|revoga|autoriza|regulamenta|estabelece|cria)\b", RegexOptions.IgnoreCase)]
    private static partial Regex EmentaRegex();
    [GeneratedRegex(@"^(art\.?\s*1\b|art\.?\s*1º|resolve|decreta|delibera|ficou decidido|fica[m]? (revogad|alterad|instituíd))", RegexOptions.IgnoreCase)]
    private static partial Regex DestaqueRegex();
    [GeneratedRegex(@"\b(ata|lei|decreto|portaria|memorando)(?:\s+(?:municipal|estadual|federal|complementar))*\s+(?:n[ºo°.]*\s*)?(\d[\d.]{0,9})(?:\s*/\s*(\d{4})\b|\s*,?\s+de\s+\d{1,2}[ºo°]?\s+de\s+\p{L}+\s+de\s+(\d{4})\b)", RegexOptions.IgnoreCase)]
    private static partial Regex CitacaoRegex();
}
