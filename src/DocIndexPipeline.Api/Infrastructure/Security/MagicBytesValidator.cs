using System.Text;

namespace DocIndexPipeline.Infrastructure.Security;

public static class MagicBytesValidator
{
    public const int HeaderSize = 16;

    public static bool IsValid(string fileType, ReadOnlySpan<byte> head) => fileType switch
    {
        "pdf" => head.Length >= 5 && head.StartsWith("%PDF-"u8),
        "docx" => head.Length >= 2 && head[0] == 0x50 && head[1] == 0x4B, // ZIP (DOCX é um pacote OpenXML/ZIP)
        "csv" => LooksLikeText(head),
        _ => false
    };

    private static bool LooksLikeText(ReadOnlySpan<byte> head)
    {
        if (head.IsEmpty) return true;
        if (head.IndexOf((byte)0) >= 0) return false; // binário (BOM UTF-16/BMP)
        // flush: false tolera um caractere acentuado cortado no fim do cabeçalho.
        Span<char> chars = stackalloc char[HeaderSize + 1];
        var n = Encoding.UTF8.GetDecoder().GetChars(head, chars, flush: false);
        return !chars[..n].Contains('\uFFFD');
    }
}
