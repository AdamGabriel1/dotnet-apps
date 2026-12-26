using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DocIndexPipeline.Domain;

/// <summary>Classificação de um documento. Campos nulos significam "não informado".</summary>
public sealed partial record DocMetadata(string? Tipo, string? Numero, int? Ano, string? Data, string? Origem)
{
    public static readonly string[] Tipos = ["ata", "lei", "decreto", "portaria", "memorando", "outro"];

    /// <summary>Valida a entrada do usuário. Aceita número como "014" ou "014/2019". Lança FormatException.</summary>
    public static DocMetadata? Parse(string? tipo, string? numero, string? ano, string? data, string? origem)
    {
        tipo = Clean(tipo)?.ToLowerInvariant();
        numero = Clean(numero);
        ano = Clean(ano);
        data = Clean(data);
        origem = Clean(origem);
        if ((tipo ?? numero ?? ano ?? data ?? origem) is null) return null;

        if (tipo is not null && !Tipos.Contains(tipo))
            throw new FormatException($"tipo deve ser um de: {string.Join(", ", Tipos)}.");
        if (numero is not null)
        {
            var m = NumeroRegex().Match(numero);
            if (!m.Success) throw new FormatException("numero deve ser como 14, 014-A ou 014/2019.");
            numero = m.Groups[1].Value;
            if (m.Groups[2].Success)
            {
                if (ano is not null && ano != m.Groups[2].Value)
                    throw new FormatException("O ano em numero é diferente do campo ano.");
                ano = m.Groups[2].Value;
            }
        }
        if (data is not null && !DateOnly.TryParseExact(data, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new FormatException("data_documento deve ser uma data válida no formato AAAA-MM-DD.");
        ano ??= data?[..4];
        int? year = null;
        if (ano is not null)
            year = int.TryParse(ano, NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y is >= 1500 and <= 2200
                ? y : throw new FormatException("ano deve estar entre 1500 e 2200.");
        if (origem is { Length: > 120 }) throw new FormatException("origem deve ter até 120 caracteres.");
        return new(tipo, numero, year, data, origem);
    }

    /// <summary>Deduz a classificação de nomes como "Lei 014-2019.pdf" ou "ata-2024-03-12.docx".</summary>
    public static DocMetadata FromFileName(string fileName, string? origem = null)
    {
        var name = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        string? tipo = null, numero = null, data = null;
        int? ano = null;
        if (TipoRegex().Match(name) is { Success: true } t) tipo = t.Value;
        if (DataRegex().Match(name) is { Success: true } d
            && DateOnly.TryParseExact(d.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            (data, ano) = (d.Value, date.Year);
        else if (tipo is not null && NomeRegex().Match(name) is { Success: true } n)
            (numero, ano) = (n.Groups[1].Value, int.Parse(n.Groups[2].Value, CultureInfo.InvariantCulture));
        origem = Clean(origem);
        return new(tipo, numero, ano, data, origem is { Length: > 120 } ? origem[..120] : origem);
    }

    /// <summary>Completa o que falta com outra fonte. Número e ano só valem se os tipos não divergirem.</summary>
    public DocMetadata Or(DocMetadata other)
    {
        var same = Tipo is null || Tipo == other.Tipo;
        return new(Tipo ?? other.Tipo, Numero ?? (same ? other.Numero : null), Ano ?? (same ? other.Ano : null),
            Data ?? other.Data, Origem ?? other.Origem);
    }

    /// <summary>Chave da norma (lei-014-2019), ou null se faltar tipo, número ou ano.</summary>
    public string? Key => Tipo is null or "outro" || Numero is null || Ano is null ? null
        : Slug($"{Tipo}-{PadNumero(Numero)}-{Ano}" + (NumeradoPorSetor(Tipo) ? "-" + Origem : ""));

    /// <summary>Leis e decretos têm numeração única; os demais recomeçam em cada setor.</summary>
    public static bool NumeradoPorSetor(string tipo) => tipo is not ("lei" or "decreto");

    /// <summary>"14", "014" e "0.014" são o mesmo número.</summary>
    public static string PadNumero(string numero)
    {
        var m = DigitosRegex().Match(numero.Replace(".", "").ToLowerInvariant());
        return m.Success ? m.Groups[1].Value.PadLeft(3, '0') + m.Groups[2].Value : numero.ToLowerInvariant();
    }

    public static string Slug(string text)
    {
        var plain = new string(text.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        var slug = NaoSlugRegex().Replace(plain.ToLowerInvariant(), "-").Trim('-');
        return slug.Length > 80 ? slug[..80].TrimEnd('-') : slug;
    }

    public static string? CleanTags(string? tags)
    {
        var list = (tags ?? "").Split(',').Select(Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);
        var text = string.Join(",", list);
        if (text.Length > 500) throw new FormatException("tags devem somar até 500 caracteres.");
        return text.Length == 0 ? null : text;
    }

    private static string? Clean(string? s)
    {
        s = s is null ? "" : string.Join(' ', s.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        s = new string(s.Where(c => !char.IsControl(c)).ToArray());
        return s.Length == 0 ? null : s;
    }

    [GeneratedRegex(@"^(\d[\d.]{0,9}(?:-?[A-Za-z]{1,3})?)(?:/(\d{4}))?$")] private static partial Regex NumeroRegex();
    [GeneratedRegex(@"(?<!\p{L})(ata|lei|decreto|portaria|memorando)(?!\p{L})")] private static partial Regex TipoRegex();
    [GeneratedRegex(@"(?<!\d)\d{4}-\d{2}-\d{2}(?!\d)")] private static partial Regex DataRegex();
    [GeneratedRegex(@"(?:ata|lei|decreto|portaria|memorando)[\s_-]*(?:n[ºo°]?[\s._-]*)?(\d{1,6})[\s_.-]+(?:de[\s_-]+)?((?:1[5-9]|20|21)\d{2})(?!\d)")] private static partial Regex NomeRegex();
    [GeneratedRegex(@"^0*(\d+)(.*)$")] private static partial Regex DigitosRegex();
    [GeneratedRegex("[^a-z0-9]+")] private static partial Regex NaoSlugRegex();
}
