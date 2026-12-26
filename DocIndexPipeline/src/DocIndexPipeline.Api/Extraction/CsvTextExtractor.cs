using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using DocIndexPipeline.Options;
using Microsoft.Extensions.Options;

namespace DocIndexPipeline.Extraction;

/// <summary>Detecção de delimitador + leitura em streaming linha a linha (limite de linhas configurável).</summary>
public sealed class CsvTextExtractor(IOptions<IngestOptions> options) : ITextExtractor
{
    private readonly IngestOptions _options = options.Value;
    public string FileType => "csv";

    public async Task<ExtractionResult> ExtractAsync(string fullPath, CancellationToken ct)
    {
        string? headerLine;
        await using (var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 8192,
                         FileOptions.SequentialScan | FileOptions.Asynchronous))
        using (var headReader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            headerLine = await headReader.ReadLineAsync(ct);
        }

        var delimiter = DetectDelimiter(headerLine);
        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = delimiter.ToString(),
            HasHeaderRecord = false,
            BadDataFound = null,
            TrimOptions = TrimOptions.None
        };

        var sb = new StringBuilder();
        var rows = 0;
        await using (var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 8192,
                         FileOptions.SequentialScan | FileOptions.Asynchronous))
        using (var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        using (var csv = new CsvReader(reader, config))
        {
            while (rows < _options.MaxCsvRows && await csv.ReadAsync() && !ct.IsCancellationRequested)
            {
                sb.AppendJoin(delimiter, csv.Parser.Record ?? []).Append('\n');
                rows++;
            }
        }
        return new ExtractionResult(sb.ToString(), rows);
    }

    public static char DetectDelimiter(string? headerLine)
    {
        char[] candidates = [';', ',', '\t', '|'];
        return candidates
            .Select(c => (Delimiter: c, Count: headerLine?.Count(ch => ch == c) ?? 0))
            .OrderByDescending(x => x.Count)
            .First()
            .Delimiter;
    }
}
