namespace SecretVault.Cli;

/// <summary>Saída de console padronizada do CLI (tabelas, erros, avisos).</summary>
internal static class Ui
{
    public static int Fail(string message)
    {
        Console.Error.WriteLine($"erro: {message}");
        return 1;
    }

    public static void Info(string message) => Console.WriteLine(message);

    /// <summary>Renderiza uma tabela alinhada por colunas.</summary>
    public static void Table(string[] headers, IReadOnlyList<string[]> rows)
    {
        var width = headers.Length;
        var widths = new int[width];
        for (var i = 0; i < width; i++)
        {
            widths[i] = headers[i].Length;
            foreach (var row in rows)
            {
                widths[i] = Math.Max(widths[i], row[i].Length);
            }
        }

        void Print(IReadOnlyList<string> cells)
        {
            for (var i = 0; i < width; i++)
            {
                var padding = new string(' ', widths[i] - cells[i].Length + 2);
                Console.Write(cells[i] + padding);
            }

            Console.WriteLine();
        }

        Print(headers);
        Print(widths.Select(w => new string('-', Math.Min(w, 40))).ToArray());
        foreach (var row in rows)
        {
            Print(row);
        }
    }
}
