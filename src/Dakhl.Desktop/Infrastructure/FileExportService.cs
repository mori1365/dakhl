using Dakhl.Domain;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;
using Microsoft.Win32;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// Writes report tables to the three formats used outside the application:
/// UTF-8 CSV, native Excel workbooks and printable PDF documents. Excel files
/// are produced directly as Open XML packages so no additional office
/// dependency is required, while PDF rendering uses QuestPDF with the bundled
/// Vazirmatn font so Persian text keeps its correct shaping.
/// </summary>
public static class FileExportService
{
    private static readonly CultureInfo Persian = CultureInfo.GetCultureInfo("fa-IR");
    private static readonly object FontLock = new();
    private static bool _fontsRegistered;
    private static string _fontFamily = "Vazirmatn";

    public static string? AskSavePath(string suggestedName, string kind)
    {
        var (filter, extension) = kind switch
        {
            "pdf" => ("PDF (*.pdf)|*.pdf", ".pdf"),
            "xlsx" => ("Excel (*.xlsx)|*.xlsx", ".xlsx"),
            _ => ("CSV (*.csv)|*.csv", ".csv")
        };

        var dialog = new SaveFileDialog
        {
            Title = "Ø°Ø®ÛŒØ±Ù‡ Ú¯Ø²Ø§Ø±Ø´",
            FileName = SanitizeFileName(suggestedName) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmm"),
            DefaultExt = extension,
            Filter = filter,
            AddExtension = true,
            OverwritePrompt = true
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public static void SaveCsv(string path, string title, string subtitle,
        IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine(title);
        if (!string.IsNullOrWhiteSpace(subtitle)) builder.AppendLine(subtitle);
        builder.AppendLine();
        builder.AppendLine(string.Join(",", headers.Select(CsvField)));
        foreach (var row in rows)
            builder.AppendLine(string.Join(",", row.Select(CsvField)));

        File.WriteAllText(path, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public static void SaveExcel(string path, string sheetName, string title, string subtitle,
        IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (File.Exists(path)) File.Delete(path);

        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        AddEntry(zip, "[Content_Types].xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
            </Types>
            """);
        AddEntry(zip, "_rels/.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
            </Relationships>
            """);
        AddEntry(zip, "xl/workbook.xml", $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                      xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <bookViews><workbookView rightToLeft="1"/></bookViews>
              <sheets><sheet name="{Escape(ShortenSheetName(sheetName))}" sheetId="1" r:id="rId1"/></sheets>
            </workbook>
            """);
        AddEntry(zip, "xl/_rels/workbook.xml.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
              <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
            </Relationships>
            """);
        AddEntry(zip, "xl/styles.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <fonts count="3">
                <font><sz val="11"/><name val="Calibri"/></font>
                <font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Calibri"/></font>
                <font><b/><sz val="15"/><color rgb="FF1D4ED8"/><name val="Calibri"/></font>
              </fonts>
              <fills count="3">
                <fill><patternFill patternType="none"/></fill>
                <fill><patternFill patternType="gray125"/></fill>
                <fill><patternFill patternType="solid"><fgColor rgb="FF2563EB"/><bgColor indexed="64"/></patternFill></fill>
              </fills>
              <borders count="2">
                <border><left/><right/><top/><bottom/><diagonal/></border>
                <border>
                  <left style="thin"><color rgb="FFD1D5DB"/></left>
                  <right style="thin"><color rgb="FFD1D5DB"/></right>
                  <top style="thin"><color rgb="FFD1D5DB"/></top>
                  <bottom style="thin"><color rgb="FFD1D5DB"/></bottom>
                </border>
              </borders>
              <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
              <cellXfs count="4">
                <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
                <xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1"><alignment horizontal="right" vertical="center"/></xf>
                <xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
                <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center"/></xf>
              </cellXfs>
              <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
            </styleSheet>
            """);

        var sheet = new StringBuilder();
        sheet.AppendLine("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sheet.AppendLine("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        sheet.AppendLine("""<sheetViews><sheetView rightToLeft="1" workbookViewId="0"/></sheetViews>""");
        sheet.Append("<cols>");
        for (var i = 1; i <= Math.Max(1, headers.Count); i++)
            sheet.Append($"""<col min="{i}" max="{i}" width="{(i == 2 ? 34 : 20)}" customWidth="1"/>""");
        sheet.AppendLine("</cols><sheetData>");

        var rowIndex = 1;
        sheet.Append($"""<row r="{rowIndex}"><c r="A{rowIndex}" t="inlineStr" s="1"><is><t>{Escape(title)}</t></is></c></row>""");
        sheet.AppendLine();
        rowIndex++;
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            sheet.Append($"""<row r="{rowIndex}"><c r="A{rowIndex}" t="inlineStr" s="0"><is><t>{Escape(subtitle)}</t></is></c></row>""");
            sheet.AppendLine();
            rowIndex++;
        }
        rowIndex++;

        sheet.Append($"""<row r="{rowIndex}">""");
        for (var i = 0; i < headers.Count; i++)
            sheet.Append($"""<c r="{ColumnName(i)}{rowIndex}" t="inlineStr" s="2"><is><t>{Escape(headers[i])}</t></is></c>""");
        sheet.AppendLine("</row>");

        foreach (var row in rows)
        {
            rowIndex++;
            sheet.Append($"""<row r="{rowIndex}">""");
            for (var i = 0; i < headers.Count; i++)
            {
                var value = i < row.Count ? row[i] : "";
                sheet.Append($"""<c r="{ColumnName(i)}{rowIndex}" t="inlineStr" s="3"><is><t>{Escape(value)}</t></is></c>""");
            }
            sheet.AppendLine("</row>");
        }

        sheet.AppendLine("</sheetData><pageMargins left=\"0.4\" right=\"0.4\" top=\"0.5\" bottom=\"0.5\" header=\"0.2\" footer=\"0.2\"/></worksheet>");
        AddEntry(zip, "xl/worksheets/sheet1.xml", sheet.ToString());
    }

    public static void SavePdf(string path, string title, string subtitle,
        IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        EnsureFonts();
        QuestPDF.Settings.License = LicenseType.Community;

        Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(28);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontFamily(_fontFamily).FontSize(9).FontColor("#111827"));
                page.ContentFromRightToLeft();

                page.Header().PaddingBottom(12).Column(column =>
                {
                    column.Item().Text(title).FontSize(17).SemiBold().FontColor("#1D4ED8")
                        .DirectionFromRightToLeft();
                    if (!string.IsNullOrWhiteSpace(subtitle))
                        column.Item().PaddingTop(4).Text(subtitle).FontSize(9).FontColor("#6B7280")
                            .DirectionFromRightToLeft();
                    column.Item().PaddingTop(8).LineHorizontal(1).LineColor("#BFDBFE");
                });

                page.Content().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        for (var i = 0; i < Math.Max(1, headers.Count); i++)
                            columns.RelativeColumn(i == 1 ? 2.4f : 1f);
                    });

                    table.Header(header =>
                    {
                        foreach (var text in headers)
                        {
                            header.Cell().ContentFromRightToLeft().Background("#EFF6FF")
                                .BorderBottom(1).BorderColor("#BFDBFE")
                                .PaddingVertical(5).PaddingHorizontal(4)
                                .Text(text).SemiBold().FontColor("#1D4ED8");
                        }
                    });

                    foreach (var row in rows)
                    {
                        for (var i = 0; i < headers.Count; i++)
                        {
                            var value = i < row.Count ? row[i] : "";
                            table.Cell().ContentFromRightToLeft()
                                .BorderBottom(0.5f).BorderColor("#E5E7EB")
                                .PaddingVertical(4).PaddingHorizontal(4)
                                .Text(value);
                        }
                    }
                });

                page.Footer().AlignCenter().Text(text =>
                {
                    text.Span("ØµÙØ­Ù‡ ").FontSize(8).FontColor("#9CA3AF");
                    text.CurrentPageNumber().FontSize(8).FontColor("#9CA3AF");
                    text.Span(" Ø§Ø² ").FontSize(8).FontColor("#9CA3AF");
                    text.TotalPages().FontSize(8).FontColor("#9CA3AF");
                });
            });
        }).GeneratePdf(path);
    }

    private static void EnsureFonts()
    {
        lock (FontLock)
        {
            if (_fontsRegistered) return;
            try
            {
                RegisterFont("Fonts/Vazirmatn-Regular.ttf");
                RegisterFont("Fonts/Vazirmatn-Medium.ttf");
                RegisterFont("Fonts/Vazirmatn-Bold.ttf");
                _fontsRegistered = true;
            }
            catch
            {
                // Without the bundled font the renderer falls back to a system
                // font; exporting should never fail because of a font lookup.
                _fontFamily = "Segoe UI";
            }
        }
    }

    private static void RegisterFont(string relativePath)
    {
        var resource = System.Windows.Application.GetResourceStream(new Uri(relativePath, UriKind.Relative));
        if (resource is null) return;
        using var stream = resource.Stream;
        FontManager.RegisterFont(stream);
    }

    private static void AddEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static string CsvField(string? value)
    {
        value ??= "";
        return value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r')
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }

    private static string Escape(string? value) => SecurityElement.Escape(value ?? "") ?? "";

    private static string SanitizeFileName(string name)
    {
        var safe = string.IsNullOrWhiteSpace(name) ? "report" : name.Trim();
        foreach (var ch in Path.GetInvalidFileNameChars()) safe = safe.Replace(ch, '-');
        return safe;
    }

    private static string ShortenSheetName(string name)
    {
        var safe = SanitizeFileName(name).Replace("'", "").Replace("]", "").Replace("[", "");
        return safe.Length > 31 ? safe[..31] : safe;
    }

    private static string ColumnName(int index)
    {
        var name = "";
        index++;
        while (index > 0)
        {
            var remainder = (index - 1) % 26;
            name = (char)('A' + remainder) + name;
            index = (index - 1) / 26;
        }
        return name;
    }

    public static string Number(decimal value) => Dakhl.Domain.FaText.Number(value);
    public static string Date(DateTime value) =>
        value.Year < 2 ? "" : Dakhl.Domain.FaText.Date(value);
}
