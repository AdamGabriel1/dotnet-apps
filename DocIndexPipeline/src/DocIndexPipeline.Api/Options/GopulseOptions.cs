namespace DocIndexPipeline.Options;

/// <summary>Processamento via gopulse-jobs. Sem Url, a fila é só em memória.</summary>
public sealed class GopulseOptions
{
    public const string SectionName = "Gopulse";

    /// <summary>Endereço do gopulse-jobs, ex.: http://127.0.0.1:18081.</summary>
    public string? Url { get; set; }

    /// <summary>Endereço desta API visto pelo gopulse-jobs.</summary>
    public string? CallbackUrl { get; set; }

    /// <summary>Segredo que assina as chamadas de volta (16+ caracteres).</summary>
    public string? Secret { get; set; }

    public bool Enabled => !string.IsNullOrWhiteSpace(Url);

    public bool IsValid() => !Enabled ||
        (IsHttp(Url) && IsHttp(CallbackUrl) && Secret is { Length: >= 16 });

    private static bool IsHttp(string? s) =>
        Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";
}
