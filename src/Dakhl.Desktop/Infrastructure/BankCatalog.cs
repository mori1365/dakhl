using System.Globalization;
using System.Windows.Media;

namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// One selectable Iranian bank. <see cref="Code"/> is also the name of the
/// bundled logo resource (Assets/banks/{Code}.png) and the value stored in
/// banks.bank_code.
/// </summary>
public sealed class BankInfo
{
    internal BankInfo(string code, string name, params string[] aliases)
    {
        Code = code;
        Name = name;
        NormalizedName = BankCatalog.Normalize(name);
        NormalizedAliases = aliases
            .Select(BankCatalog.Normalize)
            .Where(a => a.Length > 0)
            .Distinct()
            .ToArray();
    }

    public string Code { get; }
    public string Name { get; }
    public ImageSource? Logo => BankLogoProvider.Get(Code);
    internal string NormalizedName { get; }
    internal IReadOnlyList<string> NormalizedAliases { get; }

    public override string ToString() => Name;
}

/// <summary>
/// Ready-made catalogue of Iranian banks, based on the IranianBankLogos
/// project (see assets/banks/LICENSE.txt). The catalogue is optional: users
/// can still type any custom bank name, and lookups fall back to the typed name.
/// </summary>
public static class BankCatalog
{
    private static readonly BankInfo[] Banks =
    [
        new("bsi", "بانک صادرات ایران", "صادرات", "صادرات ایران", "saderat"),
        new("mellat", "بانک ملت", "ملت", "mellat"),
        new("tejarat", "بانک تجارت", "تجارت", "tejarat"),
        new("bmi", "بانک ملی ایران", "ملی", "ملی ایران", "melli"),
        new("sepah", "بانک سپه", "سپه", "sepah"),
        new("bki", "بانک کشاورزی", "کشاورزی", "keshavarzi"),
        new("parsian", "بانک پارسیان", "پارسیان", "parsian"),
        new("maskan", "بانک مسکن", "مسکن", "maskan"),
        new("rb", "بانک رفاه کارگران", "رفاه", "رفاه کارگران", "refah"),
        new("en", "بانک اقتصاد نوین", "اقتصاد نوین", "اقتصادنوین", "نوین", "eghtesad novin"),
        new("ansar", "بانک انصار", "انصار", "ansar"),
        new("bpi", "بانک پاسارگاد", "پاسارگاد", "pasargad"),
        new("sb", "بانک سامان", "سامان", "saman"),
        new("sina", "بانک سینا", "سینا", "sina"),
        new("post", "پست بانک ایران", "پست", "پست بانک", "post bank"),
        new("ghbi", "بانک قوامین", "قوامین", "ghavamin"),
        new("tt", "بانک توسعه تعاون", "توسعه تعاون", "تعاون", "tosee taavon"),
        new("shahr", "بانک شهر", "شهر", "shahr"),
        new("ba", "بانک آینده", "آینده", "اینده", "ayandeh"),
        new("sarmayeh", "بانک سرمایه", "سرمایه", "sarmayeh"),
        new("day", "بانک دی", "دی", "day"),
        new("hi", "بانک حکمت ایرانیان", "حکمت", "حکمت ایرانیان", "hekmat"),
        new("iz", "بانک ایران زمین", "ایران زمین", "زمین", "iran zamin"),
        new("kar", "بانک کارآفرین", "کارآفرین", "karafarin"),
        new("tourism", "بانک گردشگری", "گردشگری", "tourism"),
        new("bim", "بانک صنعت و معدن", "صنعت و معدن", "صنعت", "معدن", "sanat va maadan"),
        new("edbi", "بانک توسعه صادرات ایران", "توسعه صادرات", "توسعه صادرات ایران", "edbi"),
        new("me", "بانک خاورمیانه", "خاورمیانه", "middle east"),
        new("ivbb", "بانک ایران و ونزوئلا", "ایران و ونزوئلا", "ایران ونزوئلا", "ونزوئلا", "iran venezuela"),
        new("resalat", "بانک قرض‌الحسنه رسالت", "رسالت", "قرض الحسنه رسالت", "resalat"),
        new("miran", "بانک قرض‌الحسنه مهر ایران", "مهر ایران", "مهرایران", "قرض الحسنه مهر ایران", "mehr iran"),
        new("melal", "مؤسسه اعتباری ملل", "ملل", "موسسه ملل", "مؤسسه ملل", "melal")
    ];

    public static IReadOnlyList<BankInfo> All { get; } = Banks
        .OrderBy(x => x.Name, StringComparer.Create(new CultureInfo("fa-IR"), true))
        .ToArray();

    public static BankInfo? Find(string? code) =>
        string.IsNullOrWhiteSpace(code)
            ? null
            : Banks.FirstOrDefault(b => string.Equals(b.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Maps a free-text bank name back to a catalogue code, if possible.</summary>
    public static string? ResolveCode(string? name)
    {
        var query = Normalize(name);
        if (query.Length < 2) return null;

        var exact = Banks.FirstOrDefault(b =>
            b.NormalizedName == query || b.NormalizedAliases.Contains(query));
        if (exact is not null) return exact.Code;

        var partial = Banks
            .Where(b => b.NormalizedName.Contains(query, StringComparison.Ordinal) ||
                        query.Contains(b.NormalizedName, StringComparison.Ordinal) ||
                        b.NormalizedAliases.Any(a => a.Contains(query, StringComparison.Ordinal) ||
                                                     query.Contains(a, StringComparison.Ordinal)))
            .Take(2)
            .ToList();
        return partial.Count == 1 ? partial[0].Code : null;
    }

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var builder = new System.Text.StringBuilder(value.Length);
        foreach (var ch in value.Trim())
        {
            var c = ch switch
            {
                'ي' => 'ی',
                'ك' => 'ک',
                'ۀ' or 'ة' => 'ه',
                'أ' or 'إ' or 'آ' => 'ا',
                'ؤ' => 'و',
                'ئ' => 'ی',
                _ => ch
            };
            if (char.IsWhiteSpace(c) || c is '\u200C' or '\u200D' or '-' or '_' or '.' or '،' or ',' or '(' or ')')
                continue;
            builder.Append(char.ToLowerInvariant(c));
        }

        var normalized = builder.ToString();
        if (normalized.StartsWith("بانک", StringComparison.Ordinal))
            normalized = normalized[4..];
        if (normalized.StartsWith("موسسه", StringComparison.Ordinal))
            normalized = normalized[6..];
        return normalized;
    }
}
