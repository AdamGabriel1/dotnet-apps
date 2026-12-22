using DocIndexPipeline.Contracts;

namespace DocIndexPipeline.Services;

/// <summary>Diff textual linha a linha (LCS com backtracking). Fallback por prefixo/sufixo em entradas grandes.</summary>
public static class DiffService
{
    private const long MaxCells = 4_000_000; // ~ limite de memória da tabela DP

    public static DiffResponse Compute(string fromVersionId, string toVersionId,
        IReadOnlyList<string> oldLines, IReadOnlyList<string> newLines)
    {
        if ((long)oldLines.Count * newLines.Count > MaxCells)
            return ComputeFallback(fromVersionId, toVersionId, oldLines, newLines);

        var dp = new int[oldLines.Count + 1, newLines.Count + 1];
        for (var i = oldLines.Count - 1; i >= 0; i--)
            for (var j = newLines.Count - 1; j >= 0; j--)
                dp[i, j] = string.Equals(oldLines[i], newLines[j], StringComparison.Ordinal)
                    ? dp[i + 1, j + 1] + 1
                    : Math.Max(dp[i + 1, j], dp[i, j + 1]);

        var lines = new List<DiffLine>();
        var added = 0;
        var removed = 0;
        int x = 0, y = 0;
        while (x < oldLines.Count && y < newLines.Count)
        {
            if (string.Equals(oldLines[x], newLines[y], StringComparison.Ordinal))
            {
                lines.Add(new DiffLine(" ", oldLines[x])); x++; y++;
            }
            else if (dp[x + 1, y] >= dp[x, y + 1])
            {
                lines.Add(new DiffLine("-", oldLines[x])); removed++; x++;
            }
            else
            {
                lines.Add(new DiffLine("+", newLines[y])); added++; y++;
            }
        }
        while (x < oldLines.Count) { lines.Add(new DiffLine("-", oldLines[x])); removed++; x++; }
        while (y < newLines.Count) { lines.Add(new DiffLine("+", newLines[y])); added++; y++; }

        return new DiffResponse(fromVersionId, toVersionId, added, removed, lines);
    }

    private static DiffResponse ComputeFallback(string fromId, string toId,
        IReadOnlyList<string> oldLines, IReadOnlyList<string> newLines)
    {
        var prefix = 0;
        while (prefix < oldLines.Count && prefix < newLines.Count
               && string.Equals(oldLines[prefix], newLines[prefix], StringComparison.Ordinal))
            prefix++;

        var suffix = 0;
        while (suffix < oldLines.Count - prefix && suffix < newLines.Count - prefix
               && string.Equals(oldLines[oldLines.Count - 1 - suffix], newLines[newLines.Count - 1 - suffix], StringComparison.Ordinal))
            suffix++;

        var lines = new List<DiffLine>(prefix + suffix + (oldLines.Count - prefix - suffix) + (newLines.Count - prefix - suffix));
        for (var i = 0; i < prefix; i++) lines.Add(new DiffLine(" ", oldLines[i]));
        for (var i = prefix; i < oldLines.Count - suffix; i++) lines.Add(new DiffLine("-", oldLines[i]));
        for (var j = prefix; j < newLines.Count - suffix; j++) lines.Add(new DiffLine("+", newLines[j]));
        for (var i = oldLines.Count - suffix; i < oldLines.Count; i++) lines.Add(new DiffLine(" ", oldLines[i]));

        var removed = oldLines.Count - prefix - suffix;
        return new DiffResponse(fromId, toId, newLines.Count - prefix - suffix, removed, lines);
    }
}
