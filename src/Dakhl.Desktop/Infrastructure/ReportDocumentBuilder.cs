using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Dakhl.Application;
using Dakhl.Domain;

namespace Dakhl.Desktop.Infrastructure;

public static class ReportDocumentBuilder
{
    private static readonly CultureInfo Fa = CultureInfo.GetCultureInfo("fa-IR");
    private static readonly FontFamily Font = new("Vazirmatn");
    private static readonly Brush Text = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#141824"));
    private static readonly Brush Muted = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6B7280"));
    private static readonly Brush Border = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E5E8F0"));
    private static readonly Brush Header = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F8F9FC"));
    private static readonly Brush Primary = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2563EB"));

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
            var bg = index++ % 2 == 0 ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FAFBFD"));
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
            var bg = index++ % 2 == 0 ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FAFBFD"));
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

    public static FlowDocument Vat(VatReport report)
    {
        var doc = CreateBase("گزارش مالیات بر ارزش افزوده",
            $"از {UiFormat.DateLong(report.FromDate)} تا {UiFormat.DateLong(report.ToDate)}");
        var table = NewTable(new[] { 1.5, 1.7, 2.1, 3.4, 1.8, 1.8 });
        AddHeader(table, "تاریخ", "شماره", "نوع", "طرف حساب", "مبلغ پایه", "مالیات");

        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        var index = 0;
        foreach (var row in report.Rows)
        {
            var bg = index++ % 2 == 0 ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FAFBFD"));
            group.Rows.Add(NewRow(table, bg,
                UiFormat.Date(row.Date),
                row.Number,
                row.TypeName,
                row.PartyName ?? "—",
                UiFormat.Money(row.SignedTax == 0 ? row.BaseAmount : row.BaseAmount * (row.IsReturn ? -1 : 1)),
                UiFormat.Money(row.SignedTax)));
        }
        group.Rows.Add(NewRow(table, Header, "", "", "", "مالیات فروش (خروجی)", UiFormat.Money(report.OutputTax)));
        group.Rows.Add(NewRow(table, Header, "", "", "", "مالیات خرید (ورودی)", UiFormat.Money(report.InputTax)));
        group.Rows.Add(NewRow(table, Header, "", "", "",
            report.Payable >= 0 ? "مالیات قابل پرداخت" : "اعتبار مالیاتی",
            UiFormat.Money(Math.Abs(report.Payable))));
        doc.Blocks.Add(table);

        doc.Blocks.Add(new Paragraph(new Run(report.Payable >= 0
                ? "مانده مالیات قابل پرداخت: " + UiFormat.MoneyWithUnit(report.Payable)
                : "مانده اعتبار مالیاتی: " + UiFormat.MoneyWithUnit(Math.Abs(report.Payable))))
        {
            FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 18, 0, 0),
            Foreground = Primary
        });
        return doc;
    }

    public static FlowDocument Tabular(string title, string subtitle, IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var doc = CreateBase(title, subtitle);
        var widths = Enumerable.Repeat(2.2, Math.Max(1, headers.Count)).ToArray();
        var table = NewTable(widths);
        AddHeader(table, headers.ToArray());
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        var index = 0;
        foreach (var row in rows)
        {
            var bg = index++ % 2 == 0 ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FAFBFD"));
            group.Rows.Add(NewRow(table, bg, row.ToArray()));
        }
        doc.Blocks.Add(table);
        return doc;
    }

    public static FlowDocument Journal(JournalEntry entry)
    {
        var doc = CreateBase("سند حسابداری", $"شماره {FaText.Digits(entry.Number)}   ·   تاریخ {UiFormat.DateLong(entry.EntryDate)}   ·   {entry.StatusName}");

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
            JournalSource.Closing => "بستن سال",
            JournalSource.Depreciation => "استهلاک",
            JournalSource.Payroll => "حقوق و دستمزد",
            _ => "سایر"
        }));
        if (!string.IsNullOrWhiteSpace(entry.Description))
        {
            info.Inlines.Add(new Run("        شرح: ") { FontWeight = FontWeights.SemiBold });
            info.Inlines.Add(new Run(FaText.Digits(entry.Description)));
        }
        doc.Blocks.Add(info);

        var table = NewTable(new[] { 1.7, 1.1, 4.4, 1.8, 1.8 });
        AddHeader(table, "کد حساب", "طرف حساب", "شرح", "بدهکار", "بستانکار");
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        var index = 0;
        foreach (var line in entry.Lines)
        {
            var bg = index++ % 2 == 0 ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FAFBFD"));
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

    public static FlowDocument TransactionReceipt(CashTransaction tx, string? companyName = null,
        string? phone = null, string? address = null, System.Windows.Media.Imaging.BitmapSource? logo = null, bool compact = false)
    {
        var title = tx.Type switch
        {
            CashTransactionType.Receipt => "رسید دریافت",
            CashTransactionType.Payment => "رسید پرداخت",
            CashTransactionType.Transfer => "رسید انتقال وجه",
            CashTransactionType.Deposit => "رسید واریز",
            CashTransactionType.Withdrawal => "رسید برداشت",
            _ => "رسید تراکنش"
        };
        var doc = CreateBase(title, $"شماره {FaText.Digits(tx.Number)}   ·   تاریخ {UiFormat.DateLong(tx.TransactionDate)}");
        if (logo is not null && !compact)
        {
            doc.Blocks.Add(new BlockUIContainer(new Image { Source = logo, Height = 54, Stretch = Stretch.Uniform })
            { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 2, 0, 6) });
        }
        if (!string.IsNullOrWhiteSpace(companyName))
            doc.Blocks.Add(new Paragraph(new Run(FaText.Digits(companyName.Trim()))) { FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Text, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 2, 0, 2) });
        var contact = new List<string>();
        if (!string.IsNullOrWhiteSpace(phone)) contact.Add("تلفن: " + FaText.Digits(phone.Trim()));
        if (!string.IsNullOrWhiteSpace(address)) contact.Add("نشانی: " + FaText.Digits(address.Trim()));
        if (contact.Count > 0)
            doc.Blocks.Add(new Paragraph(new Run(FaText.Digits(string.Join("   ·   ", contact)))) { FontSize = 9, Foreground = Muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 8) });

        var info = new Table { CellSpacing = 0, BorderBrush = Border, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 12) };
        info.Columns.Add(new TableColumn { Width = new GridLength(130) });
        info.Columns.Add(new TableColumn());
        var rg = new TableRowGroup();
        info.RowGroups.Add(rg);
        void AddRow(string label, string value)
        {
            var row = new TableRow();
            row.Cells.Add(new TableCell(new Paragraph(new Run(FaText.Digits(label))) { FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Muted, Margin = new Thickness(8, 6, 8, 6) }) { BorderBrush = Border, BorderThickness = new Thickness(0, 0, 0, 1), Background = Header });
            row.Cells.Add(new TableCell(new Paragraph(new Run(FaText.Digits(value))) { FontSize = 10.5, Foreground = Text, Margin = new Thickness(8, 6, 8, 6) }) { BorderBrush = Border, BorderThickness = new Thickness(0, 0, 0, 1) });
            rg.Rows.Add(row);
        }
        AddRow("نوع تراکنش", tx.TypeName);
        AddRow("طرف حساب", string.IsNullOrWhiteSpace(tx.PartyName) ? "—" : tx.PartyName);
        AddRow("حساب/صندوق", !string.IsNullOrWhiteSpace(tx.BankName) ? tx.BankName : (string.IsNullOrWhiteSpace(tx.CashboxName) ? "—" : tx.CashboxName));
        if (!string.IsNullOrWhiteSpace(tx.InvoiceNumber)) AddRow("فاکتور مرتبط", tx.InvoiceNumber!);
        if (!string.IsNullOrWhiteSpace(tx.Reference)) AddRow("مرجع", tx.Reference!);
        AddRow("شرح", string.IsNullOrWhiteSpace(tx.Description) ? "—" : tx.Description!);
        doc.Blocks.Add(info);

        var amountTable = new Table { CellSpacing = 0, BorderBrush = Border, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 10) };
        amountTable.Columns.Add(new TableColumn());
        amountTable.Columns.Add(new TableColumn { Width = new GridLength(180) });
        var arg = new TableRowGroup();
        amountTable.RowGroups.Add(arg);
        var arow = new TableRow();
        arow.Cells.Add(new TableCell(new Paragraph(new Run("مبلغ")) { FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Muted, Margin = new Thickness(10, 10, 10, 10) }) { Background = Header });
        arow.Cells.Add(new TableCell(new Paragraph(new Run(UiFormat.Money(tx.Amount) + " ریال")) { FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Text, TextAlignment = TextAlignment.Left, Margin = new Thickness(10, 10, 10, 10) }) { Background = Header });
        arg.Rows.Add(arow);
        doc.Blocks.Add(amountTable);
        if (!compact)
            doc.Blocks.Add(new Paragraph(new Run("امضا دریافت‌کننده: ................................    امضا پرداخت‌کننده: ................................"))
            { FontSize = 9.5, Foreground = Muted, Margin = new Thickness(0, 22, 0, 0), TextAlignment = TextAlignment.Center });
        else
            doc.Blocks.Add(new Paragraph(new Run("مهر / امضا: ................................"))
            { FontSize = 9, Foreground = Muted, Margin = new Thickness(0, 10, 0, 0), TextAlignment = TextAlignment.Center });
        return doc;
    }
    public static FlowDocument BarcodeLabels(Product product, int copies = 12, string? companyName = null)
    {
        copies = Math.Clamp(copies, 1, 60);
        var code = string.IsNullOrWhiteSpace(product.Barcode) ? product.Code : product.Barcode!;
        var encoded = NormalizeCode39(code);
        var doc = CreateBase("برچسب بارکد کالا", $"کالا: {product.Name}   ·   کد: {product.Code}");
        if (!string.IsNullOrWhiteSpace(companyName))
            doc.Blocks.Add(new Paragraph(new Run(FaText.Digits(companyName.Trim())))
            { FontSize = 10, Foreground = Muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 8) });

        var table = new Table { CellSpacing = 0, BorderBrush = Border, BorderThickness = new Thickness(1), Margin = new Thickness(0) };
        for (var i = 0; i < 3; i++) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        var barcodeSource = BarcodeImage(encoded);

        for (var index = 0; index < copies; index += 3)
        {
            var row = new TableRow();
            for (var col = 0; col < 3; col++)
            {
                if (index + col >= copies)
                {
                    row.Cells.Add(new TableCell { BorderBrush = Border, BorderThickness = new Thickness(0.5) });
                    continue;
                }
                var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(3) };
                panel.Children.Add(new TextBlock
                {
                    Text = FaText.Digits(product.Name.Length > 34 ? product.Name[..34] + "…" : product.Name),
                    FontSize = 8.5, FontWeight = FontWeights.SemiBold, Foreground = Text,
                    TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 165
                });
                panel.Children.Add(new TextBlock
                {
                    Text = UiFormat.Money(product.SalePrice) + " ریال",
                    FontSize = 8, Foreground = Muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 1, 0, 2)
                });
                panel.Children.Add(new Image { Source = barcodeSource, Height = 42, Width = 168, Stretch = Stretch.Uniform });
                panel.Children.Add(new TextBlock
                {
                    Text = FaText.Digits(code), FontSize = 7.5, Foreground = Text,
                    TextAlignment = TextAlignment.Center, FlowDirection = FlowDirection.LeftToRight
                });
                row.Cells.Add(new TableCell(new BlockUIContainer(panel))
                {
                    BorderBrush = Border, BorderThickness = new Thickness(0.5), Padding = new Thickness(2)
                });
            }
            group.Rows.Add(row);
        }
        doc.Blocks.Add(table);
        doc.Blocks.Add(new Paragraph(new Run("بارکد با استاندارد Code 39 تولید شده است؛ چاپ در اندازه واقعی (بدون مقیاس) توصیه می‌شود."))
        { FontSize = 8, Foreground = Muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 10, 0, 0) });
        return doc;
    }

    private static readonly Dictionary<char, string> Code39Patterns = new()
    {
        ['0'] = "nnnwwnwnn", ['1'] = "wnnwnnnnw", ['2'] = "nnwwnnnnw", ['3'] = "wnwwnnnnn",
        ['4'] = "nnnwwnnnw", ['5'] = "wnnwwnnnn", ['6'] = "nnwwwnnnn", ['7'] = "nnnwnnwnw",
        ['8'] = "wnnwnnwnn", ['9'] = "nnwwnnwnn",
        ['A'] = "wnnnnwnnw", ['B'] = "nnwnnwnnw", ['C'] = "wnwnnwnnn", ['D'] = "nnnnwwnnw",
        ['E'] = "wnnnwwnnn", ['F'] = "nnwnwwnnn", ['G'] = "nnnnnwwnw", ['H'] = "wnnnnwwnn",
        ['I'] = "nnwnnwwnn", ['J'] = "nnnnwwwnn", ['K'] = "wnnnnnnww", ['L'] = "nnwnnnnww",
        ['M'] = "wnwnnnnwn", ['N'] = "nnnnwnnww", ['O'] = "wnnnwnnwn", ['P'] = "nnwnwnnwn",
        ['Q'] = "nnnnnnwww", ['R'] = "wnnnnnwwn", ['S'] = "nnwnnnwwn", ['T'] = "nnnnwnwwn",
        ['U'] = "wwnnnnnnw", ['V'] = "nwwnnnnnw", ['W'] = "wwwnnnnnn", ['X'] = "nwnnwnnnw",
        ['Y'] = "wwnnwnnnn", ['Z'] = "nwwnwnnnn",
        ['-'] = "nwnnnnwnw", ['.'] = "wwnnnnwnn", [' '] = "nwwnnnwnn", ['$'] = "nwnwnwnnn",
        ['/'] = "nwnwnnnwn", ['+'] = "nwnnnwnwn", ['%'] = "nnnwnwnwn", ['*'] = "nwnnwnwnn"
    };

    private static string NormalizeCode39(string? input)
    {
        var value = (input ?? "").Trim().ToUpperInvariant();
        var filtered = new string(value.Where(ch => Code39Patterns.ContainsKey(ch) && ch != '*').ToArray());
        if (filtered.Length > 24) filtered = filtered[..24];
        if (filtered.Length == 0) filtered = "000000";
        return "*" + filtered + "*";
    }

    private static DrawingImage BarcodeImage(string encoded)
    {
        const double narrow = 1.0, wide = 2.6, gap = 1.0, height = 40;
        var gestures = new List<Rect>();
        var x = 0d;
        foreach (var ch in encoded)
        {
            if (!Code39Patterns.TryGetValue(ch, out var pattern)) continue;
            var isBar = true;
            foreach (var element in pattern)
            {
                var width = element == 'w' ? wide : narrow;
                if (isBar) gestures.Add(new Rect(x, 0, width, height));
                x += width;
                isBar = !isBar;
            }
            x += gap; // inter-character gap
        }
        var totalWidth = Math.Max(1, x + 8);
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, totalWidth, height))));
        var bars = new GeometryGroup();
        foreach (var rect in gestures) bars.Children.Add(new RectangleGeometry(new Rect(rect.X + 4, 0, rect.Width, height)));
        group.Children.Add(new GeometryDrawing(Brushes.Black, null, bars));
        return new DrawingImage(group);
    }

    public static FlowDocument ChequeDocument(Cheque cheque, string? companyName = null, string? phone = null,
        string? address = null, System.Windows.Media.Imaging.BitmapSource? logo = null)
    {
        var doc = CreateBase("برگه چک " + (cheque.Direction == ChequeDirection.Received ? "دریافتی" : "پرداختی"),
            $"شماره {FaText.Digits(cheque.Number)}   ·   سررسید {UiFormat.DateLong(cheque.DueDate)}");

        if (logo is not null)
            doc.Blocks.Add(new BlockUIContainer(new Image { Source = logo, Height = 54, Stretch = Stretch.Uniform })
            { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 2, 0, 6) });
        if (!string.IsNullOrWhiteSpace(companyName))
            doc.Blocks.Add(new Paragraph(new Run(FaText.Digits(companyName.Trim())))
            { FontSize = 13, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 2, 0, 2) });
        var contact = new List<string>();
        if (!string.IsNullOrWhiteSpace(phone)) contact.Add("تلفن: " + FaText.Digits(phone.Trim()));
        if (!string.IsNullOrWhiteSpace(address)) contact.Add("نشانی: " + FaText.Digits(address.Trim()));
        if (contact.Count > 0)
            doc.Blocks.Add(new Paragraph(new Run(FaText.Digits(string.Join("   ·   ", contact))))
            { FontSize = 9, Foreground = Muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 8) });

        var info = new Table { CellSpacing = 0, BorderBrush = Border, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 12) };
        info.Columns.Add(new TableColumn { Width = new GridLength(140) });
        info.Columns.Add(new TableColumn());
        var rg = new TableRowGroup();
        info.RowGroups.Add(rg);
        void AddRow(string label, string value)
        {
            var row = new TableRow();
            row.Cells.Add(new TableCell(new Paragraph(new Run(FaText.Digits(label)))
            { FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Muted, Margin = new Thickness(8, 6, 8, 6) })
            { BorderBrush = Border, BorderThickness = new Thickness(0, 0, 0, 1), Background = Header });
            row.Cells.Add(new TableCell(new Paragraph(new Run(FaText.Digits(value)))
            { FontSize = 10.5, Foreground = Text, Margin = new Thickness(8, 6, 8, 6), FlowDirection = FlowDirection.RightToLeft })
            { BorderBrush = Border, BorderThickness = new Thickness(0, 0, 0, 1) });
            rg.Rows.Add(row);
        }
        AddRow("شماره چک", cheque.Number);
        if (!string.IsNullOrWhiteSpace(cheque.SayadId)) AddRow("شناسه صیاد", cheque.SayadId!);
        if (!string.IsNullOrWhiteSpace(cheque.Serial)) AddRow("سری / شناسه", cheque.Serial!);
        AddRow("بانک", string.IsNullOrWhiteSpace(cheque.BankName) ? "—" : cheque.BankName);
        if (!string.IsNullOrWhiteSpace(cheque.AccountNumber)) AddRow("شماره حساب", cheque.AccountNumber!);
        AddRow("طرف حساب", string.IsNullOrWhiteSpace(cheque.PartyName) ? "—" : cheque.PartyName);
        AddRow("مبلغ", UiFormat.Money(cheque.Amount) + " ریال");
        AddRow("مبلغ به حروف", AmountToPersianWords(cheque.Amount) + " ریال");
        AddRow("تاریخ صدور", UiFormat.DateLong(cheque.IssueDate));
        AddRow("تاریخ سررسید", UiFormat.DateLong(cheque.DueDate));
        AddRow("وضعیت", cheque.StatusName);
        if (!string.IsNullOrWhiteSpace(cheque.InvoiceNumber)) AddRow("فاکتور مرتبط", cheque.InvoiceNumber!);
        if (!string.IsNullOrWhiteSpace(cheque.Description)) AddRow("توضیحات", cheque.Description!);
        doc.Blocks.Add(info);

        doc.Blocks.Add(new Paragraph(new Run("امضا صادرکننده: ................................    امضا دریافت‌کننده: ................................"))
        { FontSize = 9.5, Foreground = Muted, Margin = new Thickness(0, 26, 0, 0), TextAlignment = TextAlignment.Center });
        return doc;
    }

    private static string AmountToPersianWords(decimal amount)
    {
        var rial = (long)Math.Round(Math.Abs(amount), 0, MidpointRounding.AwayFromZero);
        if (rial == 0) return "صفر";

        string[] ones = { "", "یک", "دو", "سه", "چهار", "پنج", "شش", "هفت", "هشت", "نه" };
        string[] teens = { "ده", "یازده", "دوازده", "سیزده", "چهارده", "پانزده", "شانزده", "هفده", "هجده", "نوزده" };
        string[] tens = { "", "", "بیست", "سی", "چهل", "پنجاه", "شصت", "هفتاد", "هشتاد", "نود" };
        string[] hundreds = { "", "یکصد", "دویست", "سیصد", "چهارصد", "پانصد", "ششصد", "هفتصد", "هشتصد", "نهصد" };
        string[] scales = { "", "هزار", "میلیون", "میلیارد", "تریلیون" };

        string ThreeDigits(int n)
        {
            var parts = new List<string>();
            if (n >= 100)
            {
                parts.Add(hundreds[n / 100]);
                n %= 100;
            }
            if (n >= 20)
            {
                parts.Add(tens[n / 10]);
                if (n % 10 > 0) parts.Add("و " + ones[n % 10]);
            }
            else if (n >= 10)
            {
                parts.Add(teens[n - 10]);
            }
            else if (n > 0)
            {
                parts.Add(ones[n]);
            }
            return string.Join(" و ", parts);
        }

        var groups = new List<string>();
        var scale = 0;
        while (rial > 0 && scale < scales.Length)
        {
            var chunk = (int)(rial % 1000);
            if (chunk > 0)
                groups.Add(ThreeDigits(chunk) + (scale > 0 ? " " + scales[scale] : ""));
            rial /= 1000;
            scale++;
        }
        groups.Reverse();
        var text = string.Join(" و ", groups);
        return (amount < 0 ? "منفی " : "") + text;
    }

    public static FlowDocument InvoiceDocument(Invoice invoice, string? companyName = null,
        string? phone = null, string? economicCode = null, string? address = null,
        string? footerNote = null, System.Windows.Media.Imaging.BitmapSource? logo = null, bool compact = false)
    {
        var titlePrefix = invoice.Status == InvoiceStatus.Proforma ? "پیش‌فاکتور" : "فاکتور";
        var doc = CreateBase($"{titlePrefix} {invoice.TypeName}",
            $"شماره {FaText.Digits(invoice.Number)}   ·   تاریخ {UiFormat.DateLong(invoice.InvoiceDate)}   ·   وضعیت {invoice.StatusName}");

        if (logo is not null && !compact)
        {
            doc.Blocks.Add(new BlockUIContainer(new Image
            {
                Source = logo,
                Height = 62,
                Stretch = Stretch.Uniform
            })
            {
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 2, 0, 6)
            });
        }

        if (!string.IsNullOrWhiteSpace(companyName))
        {
            doc.Blocks.Add(new Paragraph(new Run(FaText.Digits(companyName.Trim())))
            {
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = Text,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 2, 0, 2)
            });
        }

        var contact = new List<string>();
        if (!string.IsNullOrWhiteSpace(phone)) contact.Add("تلفن: " + FaText.Digits(phone.Trim()));
        if (!string.IsNullOrWhiteSpace(economicCode)) contact.Add("کد اقتصادی: " + FaText.Digits(economicCode.Trim()));
        if (!string.IsNullOrWhiteSpace(address)) contact.Add(FaText.Digits(address.Trim()));
        if (contact.Count > 0)
        {
            doc.Blocks.Add(new Paragraph(new Run(FaText.Digits(string.Join("   ·   ", contact))))
            {
                FontSize = 9,
                Foreground = Muted,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            });
        }

        var info = new Paragraph { FontSize = 10.5, Margin = new Thickness(0, 4, 0, 14) };
        info.Inlines.Add(new Run("طرف حساب: ") { FontWeight = FontWeights.SemiBold });
        info.Inlines.Add(new Run(FaText.Digits(invoice.PartyNameOrWalkIn)));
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
            var bg = index++ % 2 == 0 ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FAFBFD"));
            group.Rows.Add(NewRow(table, bg, line.Description,
                UiFormat.Number(line.Quantity, "N0"),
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
        grand.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#EFF6FF"));
        totalGroup.Rows.Add(grand);
        doc.Blocks.Add(totals);

        if (!string.IsNullOrWhiteSpace(invoice.Description))
        {
            doc.Blocks.Add(new Paragraph(new Run("شرح: " + FaText.Digits(invoice.Description))) { FontSize = 10, Margin = new Thickness(0, 14, 0, 0) });
        }

        if (!string.IsNullOrWhiteSpace(footerNote))
        {
            doc.Blocks.Add(new Paragraph(new Run(FaText.Digits(footerNote.Trim())))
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

        var heading = new Paragraph(new Run(FaText.Digits(title))) { FontSize = 17, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 7, 0, 3) };
        doc.Blocks.Add(heading);

        var sub = new Paragraph(new Run(FaText.Digits(subtitle))) { FontSize = 10, Foreground = Muted, Margin = new Thickness(0, 0, 0, 12) };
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
            var paragraph = new Paragraph(new Run(FaText.Digits(values[i])))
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

    public static FlowDocument PayrollSlip(PayrollEntry entry)
    {
        var doc = CreateBase("فیش حقوقی", $"{entry.PartyName} — {UiFormat.DateLong(entry.PayDate)}");
        var info = NewTable(new[] { 3.0, 7.0 });
        var ig = new TableRowGroup(); info.RowGroups.Add(ig);
        void Row(string k, string v) => ig.Rows.Add(NewRow(info, Brushes.White, k, v));
        Row("نام پرسنل", entry.PartyName);
        Row("تاریخ پرداخت", UiFormat.DateLong(entry.PayDate));
        Row("شرح", string.IsNullOrWhiteSpace(entry.Description) ? "—" : entry.Description!);
        doc.Blocks.Add(info);

        doc.Blocks.Add(new Paragraph(new Run("جزئیات حقوق و مزایا")) { FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) });
        var t = NewTable(new[] { 6.0, 4.0 });
        AddHeader(t, "عنوان", "مبلغ (ریال)");
        var g = new TableRowGroup(); t.RowGroups.Add(g);
        var i = 0;
        void Amt(string name, decimal amount, bool bold = false, Brush? bg = null)
        {
            var row = NewRow(t, bg ?? (i++ % 2 == 0 ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FAFBFD"))), name, UiFormat.Money(amount));
            if (bold) foreach (var cell in row.Cells) foreach (var b in cell.Blocks.OfType<Paragraph>()) b.FontWeight = FontWeights.SemiBold;
            g.Rows.Add(row);
        }
        Amt("حقوق پایه", entry.BaseSalary);
        Amt("مزایا", entry.Allowances);
        Amt("اضافه‌کار", entry.Overtime);
        Amt("جمع ناخالص", entry.Gross, true, Header);
        Amt("بیمه", entry.Insurance);
        Amt("مالیات", entry.Tax);
        Amt("سایر کسورات", entry.Deductions);
        Amt("جمع کسورات", entry.TotalDeductions, true, Header);
        Amt("خالص پرداختی", entry.Net, true, new SolidColorBrush((Color)ColorConverter.ConvertFromString("#EEF7F1")));
        doc.Blocks.Add(t);
        doc.Blocks.Add(new Paragraph(new Run("این فیش توسط سیستم دخل تولید شده است.")) { FontSize = 9, Foreground = Muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 18, 0, 0) });
        return doc;
    }

    public static FlowDocument PayrollInsuranceReport(IEnumerable<PayrollEntry> entries, DateTime? from, DateTime? to)
    {
        var list = entries.OrderBy(x => x.PayDate).ThenBy(x => x.PartyName).ToList();
        var period = (from.HasValue || to.HasValue)
            ? $"از {UiFormat.DateLong(from ?? list.First().PayDate)} تا {UiFormat.DateLong(to ?? list.Last().PayDate)}"
            : "همه دوره‌ها";
        var doc = CreateBase("گزارش بیمه حقوق و دستمزد", period);
        var table = NewTable(new[] { 1.8, 3.0, 2.0, 2.0, 2.0, 2.0 });
        AddHeader(table, "تاریخ", "پرسنل", "حقوق پایه", "مزایا+اضافه‌کار", "بیمه", "خالص");
        var g = new TableRowGroup(); table.RowGroups.Add(g);
        var idx = 0;
        foreach (var e in list)
        {
            var bg = idx++ % 2 == 0 ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FAFBFD"));
            g.Rows.Add(NewRow(table, bg,
                UiFormat.Date(e.PayDate), e.PartyName,
                UiFormat.Money(e.BaseSalary), UiFormat.Money(e.Allowances + e.Overtime),
                UiFormat.Money(e.Insurance), UiFormat.Money(e.Net)));
        }
        g.Rows.Add(NewRow(table, Header, "", "جمع",
            UiFormat.Money(list.Sum(x => x.BaseSalary)),
            UiFormat.Money(list.Sum(x => x.Allowances + x.Overtime)),
            UiFormat.Money(list.Sum(x => x.Insurance)),
            UiFormat.Money(list.Sum(x => x.Net))));
        doc.Blocks.Add(table);
        return doc;
    }
}

