using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Dakhl.Desktop.Infrastructure;

public static class XlsxImport
{
    public static (string[] Headers, List<string[]> Rows) Read(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var shared = ReadSharedStrings(zip);
        var sheetEntry = zip.GetEntry("xl/worksheets/sheet1.xml") ?? zip.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml"));
        if (sheetEntry is null) return (Array.Empty<string>(), new List<string[]>());
        using var stream = sheetEntry.Open();
        var doc = XDocument.Load(stream);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var rows = new List<string[]>();
        foreach (var row in doc.Descendants(ns + "row"))
        {
            var cells = new Dictionary<int, string>();
            foreach (var c in row.Elements(ns + "c"))
            {
                var r = (string?)c.Attribute("r") ?? "";
                var col = ColumnIndex(r);
                var t = (string?)c.Attribute("t");
                string value;
                if (string.Equals(t, "inlineStr", StringComparison.OrdinalIgnoreCase))
                    value = c.Element(ns + "is")?.Element(ns + "t")?.Value ?? "";
                else
                {
                    var v = c.Element(ns + "v")?.Value ?? "";
                    if (string.Equals(t, "s", StringComparison.OrdinalIgnoreCase) && int.TryParse(v, out var si) && si >= 0 && si < shared.Count)
                        value = shared[si];
                    else value = v;
                }
                if (col >= 0) cells[col] = value?.Trim() ?? "";
            }
            if (cells.Count == 0) continue;
            var max = cells.Keys.Max();
            var arr = new string[max + 1];
            foreach (var kv in cells) arr[kv.Key] = kv.Value;
            for (var i = 0; i < arr.Length; i++) arr[i] ??= "";
            rows.Add(arr);
        }
        if (rows.Count == 0) return (Array.Empty<string>(), new List<string[]>());
        var headers = rows[0].Select(x => (x ?? "").Trim().TrimStart('\uFEFF').ToLowerInvariant()).ToArray();
        var data = rows.Skip(1).Where(r => r.Any(x => !string.IsNullOrWhiteSpace(x))).ToList();
        return (headers, data);
    }

    private static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry is null) return new List<string>();
        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var list = new List<string>();
        foreach (var si in doc.Descendants(ns + "si"))
        {
            // can contain multiple <t>
            var text = string.Concat(si.Descendants(ns + "t").Select(t => t.Value));
            list.Add(text);
        }
        return list;
    }

    private static int ColumnIndex(string cellRef)
    {
        var col = 0; var found = false;
        foreach (var ch in cellRef)
        {
            if (ch < 'A' || ch > 'Z') { if (found) break; continue; }
            found = true;
            col = col * 26 + (ch - 'A' + 1);
        }
        return found ? col - 1 : -1;
    }
}
