using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Dakhl.Application;
using Dakhl.Domain;

namespace Dakhl.Desktop.Infrastructure;

public static class ReportDocumentBuilder
{
    private static readonly CultureInfo Fa = CultureInfo.GetCultureInfo("fa-IR");
    private static readonly FontFamily Font = new("Vazirmatn");
    private static readonly Brush Text = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#102A43"));
    private static readonly Brush Muted = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6B7C93"));
    private static readonly Brush Border = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#DDE4EC"));
    private static readonly Brush Header = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F1F5F9"));
    private static readonly Brush Primary = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0E9F6E"));

    public static FlowDocument Ledger(string title, string subtitle, IEnumerable<LedgerRow> rows,
        decimal periodDebit, decimal periodCredit, decimal closing)
    {
        var doc = CreateBase(title, subtitle);
        var table = NewTable(new[] { 2.2, 1.4, 4.2, 1.7, 1.7, 1.8 });

        AddHeader(table, "تاریخ", "شماره سند", "شرح", "بدهکار", "بستانکار", "مانده");
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        var list = rows.ToList();
        var index = 0;
        foreach (var row in list)
        {
            var bg = index++ % 2 == 0 ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FBFCFE"));
            group.Rows.Add(NewRow(table, bg,
                UiFormat.Date(row.Date),
                row.EntryNumber,
                row.Description,
                row.Debit == 0 ? "—" : UiFormat.Money(row.Debit),
                row.Credit == 0 ? "—" : UiFormat.Money(row.Credit),
                UiFormat.Money(Math.Abs(row.Balance)) + (row.Balance < 0 ? " ب" : "")));
        }
        group.Rows.Add(NewRow(table, Header,
            "", "", "جمع دوره", UiFormat.Money(periodDebit), UiFormat.Money(periodCredit), UiFormat.Money(Math.Abs(closing))));

        doc.Blocks.Add(table);
        var note = new Paragraph(new Run("این سند به صورت خودکار توسط سامانه حسابداری دخل تولید شده است."))
        {
            FontSize = 9, Foreground = Muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 18, 0, 0)
        };
        doc.Blocks.Add(note);
        return doc;
    }

    public static FlowDocument TrialBalance(DateTime asOfDate, IEnumerable<TrialBalanceRow> rows,
        decimal totalDebit, decimal totalCredit)
    {
        var doc = CreateBase("تراز آزمایشی", $"تا تاریخ {UiFormat.DateLong(asOfDate)}");
        var table = NewTable(new[] { 1.4, 4.5, 2.0, 2.0 });
        AddHeader(table, "کد حساب", "نام حساب", "بدهکار", "بستانکار");
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        var index = 0;
        foreach (var row in rows)
        {
            var bg = index++ % 2 == 0 ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FBFCFE"));
            group.Rows.Add(NewRow(table, bg, row.Code, row.Name,
                row.Debit == 0 ? "—" : UiFormat.Money(row.Debit),
                row.Credit == 0 ? "—" : UiFormat.Money(row.Credit)));
        }
        group.Rows.Add(NewRow(table, Header, "", "جمع کل", UiFormat.Money(totalDebit), UiFormat.Money(totalCredit)));
        doc.Blocks.Add(table);

        var message = Math.Abs(totalDebit - totalCredit) < 0.01m
            ? "تراز آزمایشی متوازن است."
            : "هشدار: جمع بدهکار و بستانکار برابر نیست.";
        doc.Blocks.Add(new Paragraph(new Run(message))
        {
            FontSize = 10, FontWeight = FontWeights.SemiBold,
            Foreground = Math.Abs(totalDebit - totalCredit) < 0.01m ? Primary : Muted,
            Margin = new Thickness(0, 18, 0, 0)
        });
        return doc;
    }

    public static FlowDocument ProfitLoss(ProfitLossReport report)
    {
        var doc = CreateBase("صورت سود و زیان",
            $"از {UiFormat.DateLong(report.FromDate)} تا {UiFormat.DateLong(report.ToDate)}");
        var table = NewTable(new[] { 1.4, 4.8, 2.0 });
        AddHeader(table, "کد", "نام حساب", "مبلغ");

        var revenueGroup = new TableRowGroup();
        table.RowGroups.Add(revenueGroup);
        revenueGroup.Rows.Add(NewRow(table, Header, "", "درآمدها", ""));
        foreach (var row in report.RevenueAccounts)
            revenueGroup.Rows.Add(NewRow(table, Brushes.White, row.Code, row.Name,
                UiFormat.Money(row.Credit - row.Debit)));
        revenueGroup.Rows.Add(NewRow(table, Header, "", "جمع درآمدها", UiFormat.Money(report.Revenue)));

        var expenseGroup = new TableRowGroup();
        table.RowGroups.Add(expenseGroup);
        expenseGroup.Rows.Add(NewRow(table, Header, "", "هزینه‌ها", ""));
        foreach (var row in report.ExpenseAccounts)
            expenseGroup.Rows.Add(NewRow(table, Brushes.White, row.Code, row.Name,
                UiFormat.Money(row.Debit - row.Credit)));
        expenseGroup.Rows.Add(NewRow(table, Header, "", "جمع هزینه‌ها", UiFormat.Money(report.Expenses)));
        doc.Blocks.Add(table);

        var profit = report.Revenue - report.Expenses;
        doc.Blocks.Add(new Paragraph(new Run((profit >= 0 ? "سود دوره: " : "زیان دوره: ") + UiFormat.MoneyWithUnit(Math.Abs(profit))))
        {
            FontSize = 13, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 18, 0, 0),
            Foreground = profit >= 0 ? Primary : Muted
        });
        return doc;
    }

    public static FlowDocument BalanceSheet(BalanceSheetReport report)
    {
        var doc = CreateBase("ترازنامه", $"در تاریخ {UiFormat.DateLong(report.AsOfDate)}");
        var table = NewTable(new[] { 1.4, 4.8, 2.0 });
        AddHeader(table, "کد", "نام حساب", "مبلغ");

        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        group.Rows.Add(NewRow(table, Header, "", "دارایی‌ها", ""));
        foreach (var row in report.AssetAccounts)
            group.Rows.Add(NewRow(table, Brushes.White, row.Code, row.Name,
                UiFormat.Money(row.Debit - row.Credit)));
        group.Rows.Add(NewRow(table, Header, "", "جمع دارایی‌ها", UiFormat.Money(report.Assets)));

        group.Rows.Add(NewRow(table, Header, "", "بدهی‌ها", ""));
        foreach (var row in report.LiabilityAccounts)
            group.Rows.Add(NewRow(table, Brushes.White, row.Code, row.Name,
                UiFormat.Money(row.Credit - row.Debit)));
        group.Rows.Add(NewRow(table, Header, "", "جمع بدهی‌ها", UiFormat.Money(report.Liabilities)));

        group.Rows.Add(NewRow(table, Header, "", "سرمایه", ""));
        foreach (var row in report.EquityAccounts)
            group.Rows.Add(NewRow(table, Brushes.White, row.Code, row.Name,
                UiFormat.Money(row.Credit - row.Debit)));
        group.Rows.Add(NewRow(table, Header, "", "سود انباشته دوره", UiFormat.Money(report.Profit)));
        group.Rows.Add(NewRow(table, Header, "", "جمع سرمایه و سود", UiFormat.Money(report.Equity + report.Profit)));
        doc.Blocks.Add(table);

        var diff = report.Assets - (report.Liabilities + report.Equity + report.Profit);
        doc.Blocks.Add(new Paragraph(new Run(Math.Abs(diff) < 0.01m
                ? "ترازنامه متوازن است."
                : "اختلاف تراز: " + UiFormat.MoneyWithUnit(diff)))
        {
            FontSize = 10.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 18, 0, 0),
            Foreground = Math.Abs(diff) < 0.01m ? Primary : Muted
        });
        return doc;
    }

    public static FlowDocument Journal(JournalEntry entry)
    {
        var doc = CreateBase("سند حسابداری", $"شماره {entry.Number}   ·   تاریخ {UiFormat.DateLong(entry.EntryDate)}   ·   {entry.StatusName}");

        var info = new Paragraph { FontSize = 10.5, Margin = new Thickness(0, 4, 0, 12) };
        info.Inlines.Add(new Run("منبع: ") { FontWeight = FontWeights.SemiBold });
        info.Inlines.Add(new Run(entry.Source switch
        {
            JournalSource.Manual => "دستی",
            JournalSource.Opening => "افتتاحیه",
            JournalSource.Invoice => "فاکتور",
            JournalSource.Transaction => "تراکنش خزانه",
            JournalSource.Cheque => "چک",
            JournalSource.Installment => "قسط",
            _ => "سایر"
        }));
        if (!string.IsNullOrWhiteSpace(entry.Description))
        {
            info.Inlines.Add(new Run("        شرح: ") { FontWeight = FontWeights.SemiBold });
            info.Inlines.Add(new Run(entry.Description));
        }
        doc.Blocks.Add(info);

        var table = NewTable(new[] { 1.7, 1.1, 4.4, 1.8, 1.8 });
        AddHeader(table, "کد حساب", "طرف حساب", "شرح", "بدهکار", "بستانکار");
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        var index = 0;
        foreach (var line in entry.Lines)
        {
            var bg = index++ % 2 == 0 ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FBFCFE"));
            group.Rows.Add(NewRow(table, bg,
                line.AccountCode,
                line.PartyName ?? "—",
                string.IsNullOrWhiteSpace(line.Description) ? line.AccountName : line.Description,
                line.Debit == 0 ? "—" : UiFormat.Money(line.Debit),
                line.Credit == 0 ? "—" : UiFormat.Money(line.Credit)));
        }
        group.Rows.Add(NewRow(table, Header, "", "", "جمع",
            UiFormat.Money(entry.TotalDebit), UiFormat.Money(entry.TotalCredit)));

        doc.Blocks.Add(table);
        var note = new Paragraph(new Run("دخل — سامانه حسابداری یکپارچه · این سند به صورت خودکار در دفتر روزنامه ثبت شده است."))
        {
            FontSize = 8.5, Foreground = Muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 28, 0, 0)
        };
        doc.Blocks.Add(note);
        return doc;
    }

    public static FlowDocument InvoiceDocument(Invoice invoice, string? companyName = null,
        string? phone = null, string? economicCode = null, string? address = null,
        string? footerNote = null)
    {
        var doc = CreateBase(invoice.Type == InvoiceType.Sale ? "فاکتور فروش" : "فاکتور خرید",
            $"شماره {invoice.Number}   ·   تاریخ {UiFormat.DateLong(invoice.InvoiceDate)}   ·   وضعیت {invoice.StatusName}");

        if (!string.IsNullOrWhiteSpace(companyName))
        {
            doc.Blocks.Add(new Paragraph(new Run(companyName.Trim()))
            {
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = Text,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 2, 0, 2)
            });
        }

        var contact = new List<string>();
        if (!string.IsNullOrWhiteSpace(phone)) contact.Add("تلفن: " + phone.Trim());
        if (!string.IsNullOrWhiteSpace(economicCode)) contact.Add("کد اقتصادی: " + economicCode.Trim());
        if (!string.IsNullOrWhiteSpace(address)) contact.Add(address.Trim());
        if (contact.Count > 0)
        {
            doc.Blocks.Add(new Paragraph(new Run(string.Join("   ·   ", contact)))
            {
                FontSize = 9,
                Foreground = Muted,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            });
        }

        var info = new Paragraph { FontSize = 10.5, Margin = new Thickness(0, 4, 0, 14) };
        info.Inlines.Add(new Run("طرف حساب: ") { FontWeight = FontWeights.SemiBold });
        info.Inlines.Add(new Run(invoice.PartyNameOrWalkIn));
        info.Inlines.Add(new Run("        شیوه پرداخت: ") { FontWeight = FontWeights.SemiBold });
        info.Inlines.Add(new Run(invoice.PaymentTypeName));
        if (invoice.DueDate is not null)
        {
            info.Inlines.Add(new Run("        سررسید: ") { FontWeight = FontWeights.SemiBold });
            info.Inlines.Add(new Run(UiFormat.Date(invoice.DueDate.Value)));
        }
        doc.Blocks.Add(info);

        var table = NewTable(new[] { 3.2, 0.9, 1.7, 1.4, 1.2, 1.8 });
        AddHeader(table, "شرح کالا / خدمت", "تعداد", "مبلغ واحد", "تخفیف", "مالیات", "جمع");
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        var index = 0;
        foreach (var line in invoice.Lines)
        {
            var bg = index++ % 2 == 0 ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FBFCFE"));
            group.Rows.Add(NewRow(table, bg, line.Description,
                line.Quantity.ToString("N0", Fa),
                UiFormat.Money(line.UnitPrice),
                line.Discount == 0 ? "—" : UiFormat.Money(line.Discount),
                line.TaxAmount == 0 ? "—" : UiFormat.Money(line.TaxAmount),
                UiFormat.Money(line.LineTotal)));
        }
        doc.Blocks.Add(table);

        var totals = new Table { CellSpacing = 0, Margin = new Thickness(0, 10, 0, 0) };
        totals.Columns.Add(new TableColumn { Width = new GridLength(160) });
        totals.Columns.Add(new TableColumn { Width = new GridLength(130) });
        var totalGroup = new TableRowGroup();
        totals.RowGroups.Add(totalGroup);
        totalGroup.Rows.Add(TotalRow("جمع اقلام", invoice.Subtotal));
        totalGroup.Rows.Add(TotalRow("مالیات", invoice.TaxAmount));
        var grand = TotalRow("مبلغ قابل پرداخت", invoice.Total);
        grand.FontWeight = FontWeights.Bold;
        grand.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E7F8F1"));
        totalGroup.Rows.Add(grand);
        doc.Blocks.Add(totals);

        if (!string.IsNullOrWhiteSpace(invoice.Description))
        {
            doc.Blocks.Add(new Paragraph(new Run("شرح: " + invoice.Description)) { FontSize = 10, Margin = new Thickness(0, 14, 0, 0) });
        }

        if (!string.IsNullOrWhiteSpace(footerNote))
        {
            doc.Blocks.Add(new Paragraph(new Run(footerNote.Trim()))
            {
                FontSize = 9.5,
                Foreground = Muted,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 16, 0, 0)
            });
        }

        var signatures = new Table { CellSpacing = 0, Margin = new Thickness(0, 54, 0, 0) };
        signatures.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        signatures.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        var sigGroup = new TableRowGroup();
        signatures.RowGroups.Add(sigGroup);
        var sigRow = new TableRow();
        sigRow.Cells.Add(SignatureCell("مهر و امضای فروشنده"));
        sigRow.Cells.Add(SignatureCell("مهر و امضای خریدار"));
        sigGroup.Rows.Add(sigRow);
        doc.Blocks.Add(signatures);

        doc.Blocks.Add(new Paragraph(new Run("دخل — سامانه حسابداری یکپارچه · این فاکتور به صورت خودکار صادر شده است."))
        {
            FontSize = 8.5, Foreground = Muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 30, 0, 0)
        });
        return doc;
    }

    private static TableRow TotalRow(string label, decimal value)
    {
        var row = new TableRow();
        row.Cells.Add(new TableCell(new Paragraph(new Run(label))
        {
            FontSize = 10, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0),
            TextAlignment = TextAlignment.Right
        }) { Padding = new Thickness(9, 6, 9, 6), BorderBrush = Border, BorderThickness = new Thickness(0, 0, 0, 1) });
        row.Cells.Add(new TableCell(new Paragraph(new Run(UiFormat.Money(value)))
        {
            FontSize = 10, Margin = new Thickness(0), FlowDirection = FlowDirection.LeftToRight,
            TextAlignment = TextAlignment.Left
        }) { Padding = new Thickness(9, 6, 9, 6), BorderBrush = Border, BorderThickness = new Thickness(0, 0, 0, 1) });
        return row;
    }

    private static TableCell SignatureCell(string text) =>
        new(new Paragraph(new Run(text))
        {
            FontSize = 9.5, Foreground = Muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 30, 0, 0)
        })
        { Padding = new Thickness(10), BorderBrush = Border, BorderThickness = new Thickness(0, 1, 0, 0) };

    public static FlowDocument CreateBase(string title, string subtitle)
    {
        var doc = new FlowDocument
        {
            FontFamily = Font,
            FontSize = 11,
            Foreground = Text,
            FlowDirection = FlowDirection.RightToLeft,
            PagePadding = new Thickness(38),
            ColumnWidth = double.PositiveInfinity,
            PageWidth = 793,
            PageHeight = 1122,
            Background = Brushes.White
        };

        var brand = new Paragraph();
        brand.Inlines.Add(new Run("دخل") { FontSize = 21, FontWeight = FontWeights.Bold, Foreground = Primary });
        brand.Inlines.Add(new Run("   سامانه حسابداری یکپارچه") { FontSize = 9.5, Foreground = Muted });
        brand.Margin = new Thickness(0, 0, 0, 2);
        doc.Blocks.Add(brand);

        var heading = new Paragraph(new Run(title)) { FontSize = 17, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 7, 0, 3) };
        doc.Blocks.Add(heading);

        var sub = new Paragraph(new Run(subtitle)) { FontSize = 10, Foreground = Muted, Margin = new Thickness(0, 0, 0, 12) };
        doc.Blocks.Add(sub);

        var line = new Paragraph { BorderBrush = Border, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 12) };
        doc.Blocks.Add(line);
        return doc;
    }

    private static Table NewTable(double[] widths)
    {
        var table = new Table { CellSpacing = 0, BorderBrush = Border, BorderThickness = new Thickness(1), Margin = new Thickness(0) };
        foreach (var w in widths) table.Columns.Add(new TableColumn { Width = new GridLength(w, GridUnitType.Star) });
        return table;
    }

    private static void AddHeader(Table table, params string[] headers)
    {
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        var row = new TableRow { Background = Header };
        foreach (var text in headers)
        {
            var cell = new TableCell(new Paragraph(new Run(text))
            {
                FontWeight = FontWeights.SemiBold, FontSize = 9.5, Foreground = Muted,
                TextAlignment = TextAlignment.Center, Margin = new Thickness(0)
            })
            {
                Padding = new Thickness(5, 8, 5, 8), BorderBrush = Border, BorderThickness = new Thickness(0, 0, 0, 1)
            };
            row.Cells.Add(cell);
        }
        group.Rows.Add(row);
    }

    private static TableRow NewRow(Table table, Brush background, params string[] values)
    {
        var row = new TableRow { Background = background };
        for (var i = 0; i < values.Length; i++)
        {
            var paragraph = new Paragraph(new Run(values[i]))
            {
                FontSize = 9.5, Margin = new Thickness(0),
                TextAlignment = i >= 3 ? TextAlignment.Left : TextAlignment.Right,
                FlowDirection = i >= 3 ? FlowDirection.LeftToRight : FlowDirection.RightToLeft
            };
            row.Cells.Add(new TableCell(paragraph)
            {
                Padding = new Thickness(5, 7, 5, 7), BorderBrush = Border,
                BorderThickness = new Thickness(0, 0, 0, 1)
            });
        }
        return row;
    }
}
