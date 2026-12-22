using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DocIndexPipeline.Contracts;
using DocIndexPipeline.Options;
using Microsoft.Extensions.Options;

namespace DocIndexPipeline.Services;

/// <summary>Vault ou ferramenta externa indisponível. A mensagem é mostrada ao usuário.</summary>
public sealed class VaultException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Acesso ao vault do mdforge: arquivos, busca e backlinks.</summary>
public sealed partial class VaultService(IOptions<PortalOptions> options, IHttpClientFactory http, ILogger<VaultService> logger)
{
    private const long MaxNoteBytes = 5 * 1024 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);
    private readonly Lock _gate = new();
    private Task _indexing = Task.CompletedTask;
    private long _indexedAt = long.MinValue;

    public bool Configured => !string.IsNullOrWhiteSpace(options.Value.VaultPath);

    private string Root
    {
        get
        {
            var path = options.Value.VaultPath;
            if (string.IsNullOrWhiteSpace(path)) throw new VaultException("Vault não configurado (MDFORGE_VAULT_PATH).");
            var dir = new DirectoryInfo(Path.GetFullPath(path));
            if (!dir.Exists) throw new VaultException("A pasta do vault não existe ou não está acessível.");
            return (dir.ResolveLinkTarget(true)?.FullName ?? dir.FullName).TrimEnd(Path.DirectorySeparatorChar);
        }
    }

    /// <summary>Resolve uma nota do vault. Recusa caminhos fora dele, inclusive por link simbólico.</summary>
    public string Resolve(string relative)
    {
        var root = Root;
        if (relative.Contains('\0') || Path.IsPathRooted(relative)) throw new VaultException("Caminho de nota inválido.");
        var full = Path.GetFullPath(Path.Combine(root, relative));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || Path.GetExtension(full).ToLowerInvariant() is not (".md" or ".markdown"))
            throw new VaultException("Caminho de nota inválido.");
        for (var p = full; p.Length > root.Length; p = Path.GetDirectoryName(p)!)
            if (new FileInfo(p).LinkTarget is not null)
                throw new VaultException("A nota passa por um link simbólico, que o portal não segue.");
        return full;
    }

    /// <summary>Conteúdo da nota, ou null se ela não existe.</summary>
    public string? Read(string relative)
    {
        var file = new FileInfo(Resolve(relative));
        if (!file.Exists) return null;
        if (file.Length > MaxNoteBytes) throw new VaultException("A nota passa de 5 MB.");
        try { return File.ReadAllText(file.FullName, StrictUtf8); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            throw new VaultException("Não foi possível ler a nota (permissão ou codificação diferente de UTF-8).", ex);
        }
    }

    /// <summary>Grava por arquivo temporário e troca: quem lê nunca vê a nota pela metade.</summary>
    public void Write(string relative, string content)
    {
        var full = Resolve(relative);
        var temp = Path.Combine(Path.GetDirectoryName(full)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(temp, content, StrictUtf8);
            File.Move(temp, full, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw new VaultException("Não foi possível gravar no vault: " + ex.Message, ex);
        }
        lock (_gate) _indexedAt = long.MinValue; // a próxima busca reindexa
    }

    public sealed record NoteHit(string Path, string Snippet, double Score);

    /// <summary>Busca nas notas, em ordem de relevância, com caminhos relativos ao vault.</summary>
    public async Task<List<NoteHit>> SearchAsync(string query, CancellationToken ct)
    {
        var root = Root;
        List<NoteHit> hits;
        try
        {
            hits = string.IsNullOrWhiteSpace(options.Value.GosearchUrl)
                ? JsonSerializer.Deserialize<List<NoteHit>>(await RunAsync(["search", "--json", "--", root, query], ct), JsonSerializerOptions.Web)!
                : await SearchHttpAsync(root, query, ct);
        }
        catch (JsonException ex) { throw new VaultException("Resposta inesperada da busca nas notas.", ex); }
        return hits.Where(h => h.Path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            // O gosearch marca os termos com [[ ]]; um wikilink no trecho também aparece destacado.
            .Select(h => new NoteHit(Path.GetRelativePath(root, h.Path).Replace('\\', '/'),
                h.Snippet.Replace("[[", "<mark>").Replace("]]", "</mark>"), h.Score)).ToList();
    }

    private async Task<List<NoteHit>> SearchHttpAsync(string root, string query, CancellationToken ct)
    {
        if (!Uri.TryCreate(options.Value.GosearchUrl, UriKind.Absolute, out var url) || url.Scheme != "http" || !url.IsLoopback)
            throw new VaultException("GOSEARCH_URL deve ser um endereço http local.");
        Task indexing;
        lock (_gate)
        {
            if (_indexing.IsCompleted && (_indexedAt == long.MinValue || Environment.TickCount64 - _indexedAt > 15_000))
            {
                _indexedAt = Environment.TickCount64;
                _indexing = IndexAsync(url, root);
            }
            indexing = _indexing;
        }
        // Um vault grande continua indexando em segundo plano; a busca usa o índice que houver.
        await Task.WhenAny(indexing, Task.Delay(2000, ct));
        ct.ThrowIfCancellationRequested();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        try
        {
            return (await http.CreateClient("gosearch").GetFromJsonAsync<List<NoteHit>>(
                new Uri(url, "/api/search?ext=.md,.markdown&limit=200&q=" + Uri.EscapeDataString(query)), limit.Token))!;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new VaultException("O gosearch-fts não respondeu.", ex);
        }
    }

    private async Task IndexAsync(Uri url, string root)
    {
        try
        {
            using var response = await http.CreateClient("gosearch").PostAsJsonAsync(new Uri(url, "/api/index"),
                new { dir = root, exts = ".md,.markdown", exclude = ".git,.obsidian,.trash", maxFileSize = MaxNoteBytes });
            if (!response.IsSuccessStatusCode)
                logger.LogWarning("O gosearch-fts recusou a indexação do vault: {Status}", (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            logger.LogWarning("Falha ao indexar o vault no gosearch-fts: {Error}", ex.Message);
        }
    }

    private sealed record BacklinksJson(List<Backlink> Backlinks);

    public async Task<IReadOnlyList<Backlink>> BacklinksAsync(string note, CancellationToken ct)
    {
        try
        {
            return JsonSerializer.Deserialize<BacklinksJson>(await RunAsync(["backlinks", "--json", "--", Root, note], ct),
                JsonSerializerOptions.Web)!.Backlinks;
        }
        catch (JsonException ex) { throw new VaultException("Resposta inesperada do mdforge.", ex); }
    }

    private async Task<string> RunAsync(string[] args, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        // ArgumentList não passa por shell: o texto da busca não vira comando.
        using var process = new Process { StartInfo = new(options.Value.MdforgeBin, args)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        } };
        try { process.Start(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new VaultException("O mdforge não está instalado ou não pôde ser executado (MDFORGE_BIN).", ex);
        }
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            if (process.ExitCode == 0) return await output;
            logger.LogWarning("mdforge {Command} saiu com {Code}: {Error}", args[0], process.ExitCode, await error);
            throw new VaultException("O mdforge não conseguiu responder.");
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            ct.ThrowIfCancellationRequested();
            throw new VaultException("O mdforge demorou demais para responder.");
        }
    }

    /// <summary>Lê os campos simples do frontmatter: "chave: valor", [lista] e lista com hífens.</summary>
    public static Dictionary<string, List<string>> FrontMatter(string text)
    {
        var fields = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        List<string>? last = null;
        foreach (var line in SplitFrontMatter(text).Front)
        {
            if (ItemRegex().Match(line) is { Success: true } item) last?.Add(Unquote(item.Groups[1].Value));
            else if (FieldRegex().Match(line) is { Success: true } field)
            {
                var value = field.Groups[2].Value.Trim();
                fields[field.Groups[1].Value] = last = value.Length == 0 ? []
                    : value[0] == '[' ? value.Trim('[', ']').Split(',').Select(Unquote).Where(v => v.Length > 0).ToList()
                    : [Unquote(value)];
            }
        }
        return fields;
    }

    public static (string[] Front, string Body) SplitFrontMatter(string text)
    {
        var m = FrontRegex().Match(text);
        return m.Success ? (m.Groups[1].Value.Split('\n', StringSplitOptions.RemoveEmptyEntries), text[m.Length..]) : ([], text);
    }

    private static string Unquote(string s)
    {
        s = s.Trim();
        if (s.Length > 1 && s[0] == '"')
            try { return JsonSerializer.Deserialize<string>(s) ?? ""; } catch (JsonException) { }
        return s.Trim('"', '\'');
    }

    [GeneratedRegex(@"\A---[ \t]*\n(.*?)^---[ \t]*(?:\n|\z)", RegexOptions.Singleline | RegexOptions.Multiline)] private static partial Regex FrontRegex();
    [GeneratedRegex(@"^([\w-]+):(.*)$")] private static partial Regex FieldRegex();
    [GeneratedRegex(@"^\s*-\s+(.+)$")] private static partial Regex ItemRegex();
}
