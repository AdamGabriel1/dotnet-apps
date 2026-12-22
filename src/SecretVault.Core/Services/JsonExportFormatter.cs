using System.Text.Json;

namespace SecretVault.Core.Services;

/// <summary>Exportação JSON: objeto plano { "CHAVE": "valor" }, indentado e estável.</summary>
public static class JsonExportFormatter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Format(IReadOnlyDictionary<string, string> secrets) =>
        JsonSerializer.Serialize(secrets, Options);
}
