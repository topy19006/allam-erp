using AllamErp.Application.Services;
using AllamErp.Shared;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>
/// إعدادات الورق المطبوع: رأس الشركة، خانات التوقيع، النصوص الحرة، والقوايم (الفحص، المستندات المرافقة).
/// كل قيمة بتتقرأ من مفاتيح الإعدادات — ولو المفتاح مش متسجل بترجع الافتراضي المعتمد،
/// فالمستند بيطلع كامل من غير ما حد يظبط حاجة، وبيتظبط من الإعدادات لما يحتاج.
/// </summary>
public sealed class PaperSettings
{
    private readonly SettingsService _settings;

    public PaperSettings(SettingsService settings) => _settings = settings;

    /// <summary>مفاتيح doc.* بتتكتب في شاشة الإعدادات: نص مفرد، أو قايمة مفصولة بفاصلة.</summary>
    public const string DocPrefix = "doc.";

    public async Task<PaperCompany> CompanyAsync(CancellationToken cancellationToken = default)
    {
        var name = await _settings.GetAsync(SettingKeys.CompanyName, cancellationToken);
        var phones = SplitList(await _settings.GetAsync(SettingKeys.CompanyPhone, cancellationToken));

        return new PaperCompany(
            string.IsNullOrWhiteSpace(name) ? "—" : name!,
            await _settings.GetAsync("Company.NameEn", cancellationToken),
            await _settings.GetAsync(SettingKeys.CompanyTaxNo, cancellationToken),
            await _settings.GetAsync(SettingKeys.CompanyCommercialRegNo, cancellationToken),
            await _settings.GetAsync(SettingKeys.CompanyAddress, cancellationToken),
            phones,
            null,
            await BanksAsync(cancellationToken));
    }

    /// <summary>حسابات البنك: كل سطر «بنك|حساب|IBAN»، والبنك ممكن يكون فيه أكتر من حساب.</summary>
    private async Task<IReadOnlyList<PaperBankAccount>> BanksAsync(CancellationToken cancellationToken)
    {
        var raw = await _settings.GetAsync("Company.Bank", cancellationToken);
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<PaperBankAccount>();

        var accounts = new List<PaperBankAccount>();
        foreach (var line in raw!.Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length == 0 || string.IsNullOrWhiteSpace(parts[0])) continue;
            accounts.Add(new PaperBankAccount(parts[0],
                parts.Length > 1 ? parts[1] : "—",
                parts.Length > 2 ? parts[2] : null));
        }

        return accounts;
    }

    public async Task<string> FooterAsync(CancellationToken cancellationToken = default)
    {
        var configured = await _settings.GetAsync("doc.footer", cancellationToken);
        if (!string.IsNullOrWhiteSpace(configured)) return configured!;

        var name = await _settings.GetAsync(SettingKeys.CompanyName, cancellationToken);
        return $"{(string.IsNullOrWhiteSpace(name) ? "—" : name)} — نظام إدارة مصانع الملابس";
    }

    /// <summary>
    /// خانات التوقيع: مفتاح doc.&lt;doc&gt;.sign_blocks، والمفتاح بيفصل بين الخانات بفاصلة،
    /// والنجمة بعد الاسم معناها إن الخانة عليها ختم. مثال: «المحاسب, المدير*, المستلم».
    /// </summary>
    public async Task<IReadOnlyList<PaperSignature>> SignaturesAsync(string document, CancellationToken cancellationToken = default)
    {
        var raw = await _settings.GetAsync($"{DocPrefix}{document}.sign_blocks", cancellationToken);
        IReadOnlyList<string> titles = SplitList(raw);
        if (titles.Count == 0) titles = DefaultSignatures(document);

        return titles.Select(t => t.EndsWith('*')
                ? new PaperSignature(t.TrimEnd('*').Trim(), true)
                : new PaperSignature(t, false))
            .ToList();
    }

    private static IReadOnlyList<string> DefaultSignatures(string document) => document switch
    {
        "invoice" => new[] { "المحاسب", "المدير*", "المستلم" },
        "workorder" => new[] { "الإنتاج", "الجودة", "الاستلام" },
        "silk" => new[] { "منفذ الطباعة", "مشرف القسم", "استلام المخزن" },
        "sewing" => new[] { "منفذ الخياطة", "مشرف القسم", "استلام المخزن" },
        "costsheet" => new[] { "المحاسب", "المدير*" },
        "store" => new[] { "أمين المخزن", "المستلم", "المراجع" },
        "voucher" => new[] { "المستلم", "أمين الخزنة*" },
        "payslip" => new[] { "الموظف", "الحسابات", "المدير*" },
        "delivery" => new[] { "المسلّم", "المستلم", "السائق" },
        "report" => new[] { "الحسابات", "المبيعات", "المدير العام" },
        _ => new[] { "المسؤول" }
    };

    /// <summary>نص حر من الإعدادات — بيرجع null لو مش متسجل، والقوالب بتشيل السطر ساعتها.</summary>
    public Task<string?> TextAsync(string key, CancellationToken cancellationToken = default) =>
        _settings.GetAsync(key, cancellationToken);

    public async Task<string?> TextAsync(string key, string? fallback, CancellationToken cancellationToken = default) =>
        await _settings.GetAsync(key, cancellationToken) ?? fallback;

    /// <summary>قايمة من الإعدادات (مفصولة بفاصلة) — لو فاضية بترجع الافتراضي.</summary>
    public async Task<IReadOnlyList<string>> ListAsync(string key, IReadOnlyList<string> fallback,
        CancellationToken cancellationToken = default)
    {
        var configured = SplitList(await _settings.GetAsync(key, cancellationToken));
        return configured.Count > 0 ? configured : fallback;
    }

    public async Task<int> IntAsync(string key, int fallback, CancellationToken cancellationToken = default)
    {
        var raw = await _settings.GetAsync(key, cancellationToken);
        return int.TryParse(raw, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }

    public Task<bool> BoolAsync(string key, bool fallback, CancellationToken cancellationToken = default) =>
        _settings.GetBoolAsync(key, fallback, cancellationToken);

    private static List<string> SplitList(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? new List<string>()
            : raw!.Split(new[] { ',', '،', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
}
