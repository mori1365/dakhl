using System.IO;
using System.Text;

namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// Minimal, dependency-free CSV reader used by the bulk import screens.
/// It accepts comma or semicolon separated files, an optional UTF-8 BOM,
/// quoted fields and both Persian and Latin digits in numeric columns.
/// </summary>
public static class CsvImport
{
    public static (string[] Headers, List<string[]> Rows) Read(string path)
    {
        var lines = File.ReadAllLines(path, Encoding.UTF8);
        while (lines.Length > 0 && string.IsNullOrWhiteSpace(lines[0]))
            lines = lines.Skip(1).ToArray();
        if (lines.Length == 0) return (Array.Empty<string>(), new List<string[]>());

        var delimiter = DetectDelimiter(lines[0]);
        var headers = ParseLine(lines[0], delimiter)
            .Select(x => x.Trim().TrimStart('\uFEFF').ToLowerInvariant())
            .ToArray();
        var rows = new List<string[]>();
        foreach (var line in lines.Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var fields = ParseLine(line, delimiter);
            if (fields.All(string.IsNullOrWhiteSpace)) continue;
            rows.Add(fields.ToArray());
        }
        return (headers, rows);
    }

    public static int IndexOf(string[] headers, params string[] names)
    {
        foreach (var name in names)
        {
            var index = Array.IndexOf(headers, name);
            if (index >= 0) return index;
        }
        return -1;
    }

    public static string Text(string[] row, int index) =>
        index >= 0 && index < row.Length ? row[index].Trim() : "";

    public static decimal Amount(string[] row, int index) => UiFormat.ParseAmount(Text(row, index));

    public static bool Bool(string[] row, int index, bool fallback = true)
    {
        var value = Text(row, index).ToLowerInvariant();
        if (value.Length == 0) return fallback;
        return value is "1" or "true" or "yes" or "y" or "بله" or "فعال" or "دارد";
    }

    private static char DetectDelimiter(string headerLine)
    {
        var comma = headerLine.Count(c => c == ',');
        var semicolon = headerLine.Count(c => c == ';');
        return semicolon > comma ? ';' : ',';
    }

    private static List<string> ParseLine(string line, char delimiter)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    current.Append(ch);
                }
                continue;
            }

            if (ch == '"')
            {
                quoted = true;
            }
            else if (ch == delimiter)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        result.Add(current.ToString());
        return result;
    }
}
