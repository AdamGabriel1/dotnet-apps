using System.Text;
using System.Text.RegularExpressions;

namespace SecretVault.Core.Services;

/// <summary>
/// Serialização de segredos no formato .env, com escape correto:
/// - valores "seguros" (sem espaços, quebras de linha, aspas, '#' etc.) vão crus;
/// - qualquer outro valor é envolto em aspas duplas com escapes de
///   barra invertida (\\), aspas ("), LF (\n), CR (\r), TAB (\t) e cifrão (\$,
///   evita expansão de variável em shells que fazem source do arquivo);
/// - vazio vira "".
/// </summary>
public static partial class EnvFileFormatter
{
    [GeneratedRegex("^[A-Za-z0-9_@%+=:,./~^!?:-]+$", RegexOptions.Compiled)]
    private static partial Regex SafeUnquotedRegex();

    public static string Format(IReadOnlyDictionary<string, string> secrets)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# Gerado pelo SecretVault. NÃO versione este arquivo.");

        foreach (var (key, value) in secrets.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            builder.Append(key).Append('=');
            builder.AppendLine(
                value.Length == 0 ? "\"\""
                : SafeUnquotedRegex().IsMatch(value) ? value
                : Quote(value));
        }

        return builder.ToString();
    }

    private static string Quote(string value) => '"'
        + value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n")
            .Replace("\t", "\\t")
            .Replace("$", "\\$")
        + '"';
}
