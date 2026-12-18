using Dakhl.Application;
using Dakhl.Domain;
using Microsoft.Data.Sqlite;

namespace Dakhl.MobileSync;

public sealed class MainPage : ContentPage
{
    public MainPage(ISyncService sync, IMaintenanceService maintenance)
    {
        Title = "دخل همراه";
        BackgroundColor = Color.FromArgb("#F8FAFC");
        var dbPath = Path.Combine(FileSystem.AppDataDirectory, "dakhl.db");

        Button Nav(string text, Func<Page> page)
        {
            var b = new Button { Text = text, BackgroundColor = Colors.White, TextColor = Color.FromArgb("#1F2937"), BorderColor = Color.FromArgb("#D1D5DB"), BorderWidth = 1, CornerRadius = 10, HeightRequest = 48, FontSize = 14 };
            b.Clicked += async (_, _) => await Navigation.PushAsync(page());
            return b;
        }

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16,
                Spacing = 10,
                Children =
                {
                    new Label { Text = "دخل همراه", FontSize = 26, FontAttributes = FontAttributes.Bold },
                    new Label { Text = "برای مشاهده داده‌ها، اول از صفحه همگام‌سازی «دریافت از گیت‌هاب» را بزنید.", FontSize = 13, TextColor = Colors.Gray },
                    Nav("🔄  همگام‌سازی", () => new SyncPage(sync, maintenance, dbPath) { Title = "همگام‌سازی" }),
                    new Label { Text = "مشاهده اطلاعات ثبت‌شده", FontSize = 16, FontAttributes = FontAttributes.Bold, Margin = new Thickness(0,8,0,0) },
                    Nav("📒  حساب‌ها", () => new DataListPage("حساب‌ها", dbPath, DataQueries.Accounts) { Title = "حساب‌ها" }),
                    Nav("👤  اشخاص", () => new DataListPage("اشخاص", dbPath, DataQueries.Parties) { Title = "اشخاص" }),
                    Nav("📦  کالا و خدمات", () => new DataListPage("کالا و خدمات", dbPath, DataQueries.Products) { Title = "کالا و خدمات" }),
                    Nav("🧾  فاکتورها", () => new DataListPage("فاکتورها", dbPath, DataQueries.Invoices) { Title = "فاکتورها" }),
                    Nav("💳  تراکنش‌ها", () => new DataListPage("تراکنش‌ها", dbPath, DataQueries.Transactions) { Title = "تراکنش‌ها" }),
                    Nav("🧮  سندهای حسابداری", () => new DataListPage("سندهای حسابداری", dbPath, DataQueries.Journals) { Title = "سندهای حسابداری" }),
                    Nav("🏦  چک‌ها", () => new DataListPage("چک‌ها", dbPath, DataQueries.Cheques) { Title = "چک‌ها" }),
                    Nav("📅  اقساط", () => new DataListPage("اقساط", dbPath, DataQueries.Installments) { Title = "اقساط" }),
                    Nav("بانک‌ها", () => new BankCashPage("بانک‌ها", dbPath, isBank: true) { Title = "بانک‌ها" }),
                    Nav("صندوق‌ها", () => new BankCashPage("صندوق‌ها", dbPath, isBank: false) { Title = "صندوق‌ها" }),
                }
            }
        };
    }
}

internal static class DataQueries
{
    public static Task<List<string>> Accounts(string dbPath) => QueryAsync(dbPath,
        "SELECT code, name, type FROM accounts ORDER BY code LIMIT 500",
        r => $"{FaText.Digits(S(r,0))} - {S(r,1)}");

    public static Task<List<string>> Parties(string dbPath) => QueryAsync(dbPath,
        "SELECT name, COALESCE(mobile,''), COALESCE(phone,'') FROM parties ORDER BY id DESC LIMIT 500",
        r => { var phone = !string.IsNullOrWhiteSpace(S(r,1)) ? S(r,1) : S(r,2); return string.IsNullOrWhiteSpace(phone) ? S(r,0) : $"{S(r,0)} ({FaText.Digits(phone)})"; });

    public static Task<List<string>> Products(string dbPath) => QueryAsync(dbPath,
        "SELECT name, COALESCE(code,''), COALESCE(sale_price,0) FROM products ORDER BY id DESC LIMIT 500",
        r => $"{S(r,0)} | کد: {FaText.Digits(S(r,1))} | فروش: {Money(S(r,2))} ریال");

    public static Task<List<string>> Invoices(string dbPath) => QueryAsync(dbPath,
        @"SELECT i.number, COALESCE(i.invoice_date,''), COALESCE(i.total,0), COALESCE(p.name,'')
          FROM invoices i LEFT JOIN parties p ON p.id = i.party_id
          ORDER BY i.id DESC LIMIT 500",
        r => $"فاکتور {FaText.Digits(S(r,0))} | {FaText.Digits(S(r,1))} | {S(r,3)} | {Money(S(r,2))} ریال");

    public static Task<List<string>> Transactions(string dbPath) => QueryAsync(dbPath,
        @"SELECT l.id, COALESCE(e.entry_date,''), COALESCE(e.description,''), COALESCE(a.name,''), COALESCE(l.debit,0), COALESCE(l.credit,0)
          FROM journal_lines l
          LEFT JOIN journal_entries e ON e.id = l.entry_id
          LEFT JOIN accounts a ON a.id = l.account_id
          ORDER BY l.id DESC LIMIT 500",
        r =>
        {
            var debit = Money(S(r,4)); var credit = Money(S(r,5));
            var side = debit != "0" ? $"بدهکار: {debit}" : $"بستانکار: {credit}";
            return $"#{FaText.Digits(S(r,0))} | {FaText.Digits(S(r,1))} | {S(r,3)} | {side} ریال | {S(r,2)}";
        });

    public static Task<List<string>> Journals(string dbPath) => QueryAsync(dbPath,
        "SELECT number, COALESCE(entry_date,''), COALESCE(description,''), COALESCE(status,0) FROM journal_entries ORDER BY id DESC LIMIT 500",
        r => $"سند {FaText.Digits(S(r,0))} | {FaText.Digits(S(r,1))} | وضعیت: {FaText.Digits(S(r,3))} | {S(r,2)}");

    public static Task<List<string>> Cheques(string dbPath) => QueryAsync(dbPath,
        @"SELECT COALESCE(c.number,''), COALESCE(c.due_date,''), COALESCE(c.amount,0), COALESCE(c.status,0), COALESCE(p.name,'')
          FROM cheques c LEFT JOIN parties p ON p.id = c.party_id
          ORDER BY c.id DESC LIMIT 500",
        r => $"چک {FaText.Digits(S(r,0))} | سررسید: {FaText.Digits(S(r,1))} | {S(r,4)} | {Money(S(r,2))} ریال | وضعیت: {FaText.Digits(S(r,3))}");

    public static Task<List<string>> Installments(string dbPath) => QueryAsync(dbPath,
        @"SELECT ip.id, COALESCE(ip.number,''), COALESCE(ip.total_amount,0), COALESCE(ip.status,0), COALESCE(p.name,'')
          FROM installment_plans ip LEFT JOIN parties p ON p.id = ip.party_id
          ORDER BY ip.id DESC LIMIT 500",
        r => $"اقساط {FaText.Digits(S(r,1))} | {S(r,4)} | {Money(S(r,2))} ریال | وضعیت: {FaText.Digits(S(r,3))}");

    private static string S(SqliteDataReader r, int i) => r.IsDBNull(i) ? "" : Convert.ToString(r.GetValue(i)) ?? "";
    private static string Money(string raw) => decimal.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) ? FaText.Digits(d.ToString("N0")) : FaText.Digits(raw);

    private static async Task<List<string>> QueryAsync(string dbPath, string sql, Func<SqliteDataReader, string> map)
    {
        var list = new List<string>();
        if (!File.Exists(dbPath)) return list;
        try
        {
            await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadOnly }.ToString());
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                try { list.Add(map(reader)); } catch { }
            }
        }
        catch (Exception ex)
        {
            list.Add("خطا در خواندن: " + ex.Message);
        }
        return list;
    }
}

internal sealed class DataListPage : ContentPage
{
    private readonly string _dbPath;
    private readonly Func<string, Task<List<string>>> _loader;
    private readonly ListView _list = new() { HasUnevenRows = true };
    private readonly Label _status = new() { Text = "در حال بارگذاری...", FontSize = 12, TextColor = Colors.Gray };

    public DataListPage(string title, string dbPath, Func<string, Task<List<string>>> loader)
    {
        _dbPath = dbPath; _loader = loader;
        var refresh = new Button { Text = "بروزرسانی", BackgroundColor = Color.FromArgb("#2563EB"), TextColor = Colors.White, CornerRadius = 10 };
        refresh.Clicked += async (_, _) => await LoadAsync();
        _list.ItemTemplate = new DataTemplate(() =>
        {
            var lbl = new Label { FontSize = 13, Margin = new Thickness(8, 10) };
            lbl.SetBinding(Label.TextProperty, ".");
            return new ViewCell { View = lbl };
        });
        var grid = new Grid { Padding = 12, RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) }, RowSpacing = 8 };
        grid.Add(new Label { Text = title, FontSize = 20, FontAttributes = FontAttributes.Bold }, 0, 0);
        grid.Add(new VerticalStackLayout { Spacing = 6, Children = { refresh, _status } }, 0, 1);
        grid.Add(_list, 0, 2);
        Content = grid;
    }

    protected override async void OnAppearing() { base.OnAppearing(); await LoadAsync(); }
    private async Task LoadAsync()
    {
        try
        {
            _status.Text = "در حال بارگذاری...";
            var items = await _loader(_dbPath);
            _list.ItemsSource = items;
            _status.Text = items.Count == 0 ? "داده‌ای پیدا نشد (ابتدا همگام‌سازی/دریافت را انجام دهید)." : FaText.Digits($"تعداد: {items.Count}");
        }
        catch (Exception ex) { _status.Text = "خطا: " + ex.Message; _list.ItemsSource = Array.Empty<string>(); }
    }
}

internal sealed class SyncPage : ContentPage
{
    private readonly ISyncService _sync;
    private readonly IMaintenanceService _maintenance;
    private readonly string _dbPath;
    private readonly Entry _owner = new() { Placeholder = "owner", Text = "mori1365" };
    private readonly Entry _repo = new() { Placeholder = "repo", Text = "dakhl" };
    private readonly Entry _branch = new() { Placeholder = "branch", Text = "main" };
    private readonly Entry _path = new() { Placeholder = "backups/dakhl-latest.db.dkbak", Text = "backups/dakhl-latest.db.dkbak" };
    private readonly Entry _token = new() { Placeholder = "GitHub token", IsPassword = true };
    private readonly Entry _password = new() { Placeholder = "رمز رمزنگاری بکاپ", IsPassword = true };
    private readonly Switch _enabled = new() { IsToggled = true };
    private readonly Switch _autoPull = new() { IsToggled = true };
    private readonly Switch _autoPush = new() { IsToggled = true };
    private readonly Label _status = new() { Text = "آماده", LineBreakMode = LineBreakMode.WordWrap, FontSize = 12 };
    private readonly Label _summary = new() { Text = "در حال خواندن اطلاعات محلی...", LineBreakMode = LineBreakMode.WordWrap, FontSize = 12 };
    private readonly Button _saveBtn = new() { Text = "ذخیره تنظیمات" };
    private readonly Button _testBtn = new() { Text = "آزمایش اتصال" };
    private readonly Button _pullBtn = new() { Text = "دریافت از گیت‌هاب" };
    private readonly Button _pushBtn = new() { Text = "ارسال به گیت‌هاب" };
    private readonly Button _refreshBtn = new() { Text = "بروزرسانی وضعیت" };

    public SyncPage(ISyncService sync, IMaintenanceService maintenance, string dbPath)
    {
        _sync = sync; _maintenance = maintenance; _dbPath = dbPath;
        _saveBtn.Clicked += async (_, _) => await SaveAsync();
        _testBtn.Clicked += async (_, _) => await TestAsync();
        _pullBtn.Clicked += async (_, _) => await PullAsync();
        _pushBtn.Clicked += async (_, _) => await PushAsync();
        _refreshBtn.Clicked += async (_, _) => await LoadAsync();
        StyleButton(_saveBtn, "#2563EB"); StyleButton(_testBtn, "#0F766E"); StyleButton(_pullBtn, "#7C3AED"); StyleButton(_pushBtn, "#EA580C"); StyleButton(_refreshBtn, "#475569");
        Content = new ScrollView { Content = new VerticalStackLayout { Padding = 16, Spacing = 10, Children = {
            new Label { Text = "همگام‌سازی", FontSize = 24, FontAttributes = FontAttributes.Bold },
            new Label { Text = "داده‌ها را با نسخه ویندوز از طریق GitHub سینک کنید.", FontSize = 13, TextColor = Colors.Gray },
            Card("وضعیت داده محلی", _summary), Card("وضعیت همگام‌سازی", _status), Section("تنظیمات GitHub"),
            Row("فعال", _enabled), Field("Owner", _owner), Field("Repository", _repo), Field("Branch", _branch), Field("مسیر فایل در ریپو", _path),
            Field("GitHub Token", _token), Field("رمز رمزنگاری بکاپ", _password),
            Row("Auto Pull (دسکتاپ)", _autoPull), Row("Auto Push (دسکتاپ)", _autoPush),
            _saveBtn, _testBtn, _pullBtn, _pushBtn, _refreshBtn,
            new Label { Text = FaText.Digits($"مسیر داده محلی: {_dbPath}"), FontSize = 11, TextColor = Colors.Gray }
        }}};
    }

    protected override async void OnAppearing() { base.OnAppearing(); await LoadAsync(); }
    private static void StyleButton(Button btn, string color) { btn.BackgroundColor = Color.FromArgb(color); btn.TextColor = Colors.White; btn.CornerRadius = 10; btn.HeightRequest = 44; }
    private static View Section(string title) => new Label { Text = title, FontSize = 16, FontAttributes = FontAttributes.Bold, Margin = new Thickness(0, 8, 0, 0) };
    private static View Card(string title, Label body) => new Frame { Padding = 12, CornerRadius = 12, BorderColor = Color.FromArgb("#E5E7EB"), Content = new VerticalStackLayout { Spacing = 6, Children = { new Label { Text = title, FontAttributes = FontAttributes.Bold, FontSize = 13 }, body } } };
    private static View Field(string label, View input) => new VerticalStackLayout { Spacing = 4, Children = { new Label { Text = label, FontSize = 12, TextColor = Colors.Gray }, input } };
    private static View Row(string label, Switch sw) => new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, Children = { new Label { Text = label, VerticalTextAlignment = TextAlignment.Center }, Setup(sw) } };
    private static View Setup(Switch sw) { Grid.SetColumn(sw, 1); return sw; }

    private async Task LoadAsync()
    {
        try
        {
            var s = await _sync.GetSettingsAsync();
            _enabled.IsToggled = s.Enabled; _owner.Text = s.Owner; _repo.Text = s.Repository; _branch.Text = s.Branch; _path.Text = s.DataPath;
            _autoPull.IsToggled = s.AutoPullOnStartup; _autoPush.IsToggled = s.AutoPushOnExit;
            var status = await _sync.GetStatusAsync();
            _summary.Text = await GetLocalSummaryAsync();
            _status.Text = FaText.Digits(status.LastSyncText + (string.IsNullOrWhiteSpace(status.LastError) ? "" : "\nخطا: " + status.LastError));
        }
        catch (Exception ex) { _status.Text = "خطا در بارگذاری: " + ex.Message; }
    }

    private async Task<string> GetLocalSummaryAsync()
    {
        if (!File.Exists(_dbPath)) return "فایل داده محلی هنوز ساخته نشده است. با «دریافت از گیت‌هاب» داده را بیاورید.";
        try
        {
            await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _dbPath, Mode = SqliteOpenMode.ReadOnly }.ToString());
            await conn.OpenAsync();
            static async Task<long> CountAsync(SqliteConnection c, string table)
            {
                await using var cmd = c.CreateCommand();
                cmd.CommandText = $"SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$t;"; cmd.Parameters.AddWithValue("$t", table);
                var exists = (long)(await cmd.ExecuteScalarAsync() ?? 0L); if (exists == 0) return -1;
                cmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\";"; cmd.Parameters.Clear();
                return (long)(await cmd.ExecuteScalarAsync() ?? 0L);
            }
            var parts = new List<string>();
            foreach (var (label, table) in new[] { ("حساب‌ها","accounts"), ("اشخاص","parties"), ("کالاها","products"), ("فاکتورها","invoices"), ("تراکنش‌ها","transactions"), ("سندها","journal_entries"), ("چک‌ها","cheques"), ("اقساط","installment_plans") })
            {
                var n = await CountAsync(conn, table); if (n >= 0) parts.Add($"{label}: {n}");
            }
            return parts.Count == 0 ? "دیتابیس محلی موجود است اما جداول خوانده نشد." : FaText.Digits(string.Join(" | ", parts));
        }
        catch (Exception ex) { return "خطا در خواندن خلاصه داده محلی: " + ex.Message; }
    }

    private SyncSettings ReadSettings() => new() { Enabled = _enabled.IsToggled, Owner = _owner.Text?.Trim() ?? "", Repository = _repo.Text?.Trim() ?? "", Branch = _branch.Text?.Trim() ?? "", DataPath = _path.Text?.Trim() ?? "", AutoPullOnStartup = _autoPull.IsToggled, AutoPushOnExit = _autoPush.IsToggled, Token = _token.Text?.Trim() ?? "", Password = _password.Text ?? "" };
    private async Task SaveAsync() => await RunAsync("ذخیره تنظیمات...", async () => { var result = await _sync.SaveSettingsAsync(ReadSettings()); if (!result.Success) throw new InvalidOperationException(result.Error ?? "ذخیره ناموفق بود."); _token.Text = ""; _password.Text = ""; return "تنظیمات ذخیره شد."; });
    private async Task TestAsync() => await RunAsync("در حال آزمایش اتصال...", async () => { var result = await _sync.TestConnectionAsync(ReadSettings()); if (!result.Success) throw new InvalidOperationException(result.Error ?? "اتصال ناموفق بود."); return "اتصال به گیت‌هاب برقرار است."; });
    private async Task PullAsync() { var ok = await DisplayAlert("دریافت از گیت‌هاب", "داده محلی با آخرین بکاپ گیت‌هاب جایگزین می‌شود. ادامه می‌دهید؟", "بله", "خیر"); if (!ok) return; await RunAsync("در حال دریافت از گیت‌هاب...", async () => { var save = await _sync.SaveSettingsAsync(ReadSettings()); if (!save.Success) throw new InvalidOperationException(save.Error ?? "ذخیره تنظیمات ناموفق بود."); var result = await _sync.PullAsync(force: true); if (!result.Success) throw new InvalidOperationException(result.Error ?? "دریافت ناموفق بود."); await LoadAsync(); return FaText.Digits(result.Value ?? "دریافت انجام شد."); }); }
    private async Task PushAsync() => await RunAsync("در حال ارسال به گیت‌هاب...", async () => { var save = await _sync.SaveSettingsAsync(ReadSettings()); if (!save.Success) throw new InvalidOperationException(save.Error ?? "ذخیره تنظیمات ناموفق بود."); var result = await _sync.PushAsync("mobile-sync", force: true); if (!result.Success) throw new InvalidOperationException(result.Error ?? "ارسال ناموفق بود."); await LoadAsync(); return FaText.Digits(result.Value ?? "ارسال انجام شد."); });

    private async Task RunAsync(string busy, Func<Task<string>> action)
    {
        SetBusy(true, busy);
        try { var message = await action(); _status.Text = message; await DisplayAlert("موفق", message, "باشه"); }
        catch (Exception ex) { _status.Text = "خطا: " + ex.Message; await DisplayAlert("خطا", ex.Message, "باشه"); }
        finally { SetBusy(false, _status.Text); }
    }
    private void SetBusy(bool busy, string text) { _saveBtn.IsEnabled = _testBtn.IsEnabled = _pullBtn.IsEnabled = _pushBtn.IsEnabled = _refreshBtn.IsEnabled = !busy; _status.Text = text; }
}



internal sealed class BankCashPage : ContentPage
{
    private readonly string _dbPath;
    private readonly bool _isBank;
    private readonly ListView _list = new() { HasUnevenRows = true };
    private readonly Label _status = new() { Text = "در حال بارگذاری...", FontSize = 12, TextColor = Colors.Gray };
    private List<BankCashRow> _rows = new();

    public BankCashPage(string title, string dbPath, bool isBank)
    {
        _dbPath = dbPath; _isBank = isBank;
        var refresh = new Button { Text = "بروزرسانی", BackgroundColor = Color.FromArgb("#2563EB"), TextColor = Colors.White, CornerRadius = 10 };
        refresh.Clicked += async (_, _) => await LoadAsync();
        _list.ItemTemplate = new DataTemplate(() =>
        {
            var lbl = new Label { FontSize = 13, Margin = new Thickness(8, 10) };
            lbl.SetBinding(Label.TextProperty, nameof(BankCashRow.Display));
            return new ViewCell { View = lbl };
        });
        _list.ItemTapped += async (_, e) =>
        {
            if (e.Item is BankCashRow row)
            {
                _list.SelectedItem = null;
                await Navigation.PushAsync(new AccountStatementPage(row.Name, dbPath, row.GlAccountId));
            }
        };

        var grid = new Grid { Padding = 12, RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) }, RowSpacing = 8 };
        grid.Add(new Label { Text = title, FontSize = 20, FontAttributes = FontAttributes.Bold }, 0, 0);
        grid.Add(new VerticalStackLayout { Spacing = 6, Children = { refresh, _status, new Label { Text = "برای دیدن صورت‌حساب، روی مورد بزنید.", FontSize = 11, TextColor = Colors.Gray } } }, 0, 1);
        grid.Add(_list, 0, 2);
        Content = grid;
    }

    protected override async void OnAppearing() { base.OnAppearing(); await LoadAsync(); }

    private async Task LoadAsync()
    {
        try
        {
            _status.Text = "در حال بارگذاری...";
            _rows = await LoadRowsAsync();
            _list.ItemsSource = _rows;
            _status.Text = _rows.Count == 0 ? "موردی پیدا نشد (ابتدا همگام‌سازی/دریافت را انجام دهید)." : Dakhl.Domain.FaText.Digits($"تعداد: {_rows.Count}");
        }
        catch (Exception ex) { _status.Text = "خطا: " + ex.Message; _list.ItemsSource = Array.Empty<BankCashRow>(); }
    }

    private async Task<List<BankCashRow>> LoadRowsAsync()
    {
        var list = new List<BankCashRow>();
        if (!File.Exists(_dbPath)) return list;
        await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _dbPath, Mode = SqliteOpenMode.ReadOnly }.ToString());
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = _isBank
            ? "SELECT b.id, b.name, COALESCE(b.bank_name,''), COALESCE(b.account_number,''), b.gl_account_id, COALESCE(a.name,'') FROM banks b LEFT JOIN accounts a ON a.id=b.gl_account_id ORDER BY b.id DESC LIMIT 500"
            : "SELECT c.id, c.name, COALESCE(c.responsible,''), '', c.gl_account_id, COALESCE(a.name,'') FROM cashboxes c LEFT JOIN accounts a ON a.id=c.gl_account_id ORDER BY c.id DESC LIMIT 500";
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var id = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0));
            var name = reader.IsDBNull(1) ? "" : Convert.ToString(reader.GetValue(1)) ?? "";
            var extra = reader.IsDBNull(2) ? "" : Convert.ToString(reader.GetValue(2)) ?? "";
            var accNo = reader.IsDBNull(3) ? "" : Convert.ToString(reader.GetValue(3)) ?? "";
            var glId = reader.IsDBNull(4) ? 0 : Convert.ToInt32(reader.GetValue(4));
            var glName = reader.IsDBNull(5) ? "" : Convert.ToString(reader.GetValue(5)) ?? "";
            var display = _isBank
                ? $"{name} | {extra} | {Dakhl.Domain.FaText.Digits(accNo)} | حساب: {glName}"
                : $"{name} | مسئول: {extra} | حساب: {glName}";
            list.Add(new BankCashRow(id, name, glId, display));
        }
        return list;
    }

    private sealed record BankCashRow(int Id, string Name, int GlAccountId, string Display);
}

internal sealed class AccountStatementPage : ContentPage
{
    private readonly string _dbPath;
    private readonly int _accountId;
    private readonly ListView _list = new() { HasUnevenRows = true };
    private readonly Label _status = new() { Text = "در حال بارگذاری...", FontSize = 12, TextColor = Colors.Gray };

    public AccountStatementPage(string title, string dbPath, int accountId)
    {
        Title = "صورت‌حساب";
        _dbPath = dbPath; _accountId = accountId;
        var refresh = new Button { Text = "بروزرسانی", BackgroundColor = Color.FromArgb("#2563EB"), TextColor = Colors.White, CornerRadius = 10 };
        refresh.Clicked += async (_, _) => await LoadAsync();
        _list.ItemTemplate = new DataTemplate(() =>
        {
            var lbl = new Label { FontSize = 13, Margin = new Thickness(8, 10) };
            lbl.SetBinding(Label.TextProperty, ".");
            return new ViewCell { View = lbl };
        });

        var grid = new Grid { Padding = 12, RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) }, RowSpacing = 8 };
        grid.Add(new Label { Text = $"صورت‌حساب: {title}", FontSize = 20, FontAttributes = FontAttributes.Bold }, 0, 0);
        grid.Add(new VerticalStackLayout { Spacing = 6, Children = { refresh, _status } }, 0, 1);
        grid.Add(_list, 0, 2);
        Content = grid;
    }

    protected override async void OnAppearing() { base.OnAppearing(); await LoadAsync(); }

    private async Task LoadAsync()
    {
        try
        {
            _status.Text = "در حال بارگذاری...";
            var items = new List<string>();
            if (!File.Exists(_dbPath)) { _status.Text = "دیتابیس محلی پیدا نشد."; _list.ItemsSource = items; return; }
            await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _dbPath, Mode = SqliteOpenMode.ReadOnly }.ToString());
            await conn.OpenAsync();

            await using (var sumCmd = conn.CreateCommand())
            {
                sumCmd.CommandText = "SELECT COALESCE(SUM(debit),0), COALESCE(SUM(credit),0) FROM journal_lines WHERE account_id=$id";
                sumCmd.Parameters.AddWithValue("$id", _accountId);
                await using var sr = await sumCmd.ExecuteReaderAsync();
                if (await sr.ReadAsync())
                {
                    var debit = Convert.ToDecimal(sr.GetValue(0));
                    var credit = Convert.ToDecimal(sr.GetValue(1));
                    var bal = debit - credit;
                    var balLabel = bal >= 0 ? "مانده بدهکار" : "مانده بستانکار";
                    items.Add(Dakhl.Domain.FaText.Digits($"جمع بدهکار: {debit:N0} | جمع بستانکار: {credit:N0} | {balLabel}: {Math.Abs(bal):N0} ریال"));
                }
            }

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = @"SELECT COALESCE(e.entry_date,''), COALESCE(e.number,''), COALESCE(e.description,''), COALESCE(l.debit,0), COALESCE(l.credit,0)
                                FROM journal_lines l
                                LEFT JOIN journal_entries e ON e.id = l.entry_id
                                WHERE l.account_id=$id
                                ORDER BY e.entry_date DESC, l.id DESC LIMIT 500";
            cmd.Parameters.AddWithValue("$id", _accountId);
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var date = reader.IsDBNull(0) ? "" : Convert.ToString(reader.GetValue(0)) ?? "";
                var no = reader.IsDBNull(1) ? "" : Convert.ToString(reader.GetValue(1)) ?? "";
                var desc = reader.IsDBNull(2) ? "" : Convert.ToString(reader.GetValue(2)) ?? "";
                var debit = Convert.ToDecimal(reader.IsDBNull(3) ? 0 : reader.GetValue(3));
                var credit = Convert.ToDecimal(reader.IsDBNull(4) ? 0 : reader.GetValue(4));
                var side = debit > 0 ? $"بد: {debit:N0}" : $"بس: {credit:N0}";
                items.Add(Dakhl.Domain.FaText.Digits($"{date} | سند {no} | {side} | {desc}"));
            }

            _list.ItemsSource = items;
            _status.Text = items.Count <= 1 ? "گردشی برای این حساب پیدا نشد." : Dakhl.Domain.FaText.Digits($"تعداد ردیف: {items.Count - 1}");
        }
        catch (Exception ex)
        {
            _status.Text = "خطا: " + ex.Message;
            _list.ItemsSource = Array.Empty<string>();
        }
    }
}
