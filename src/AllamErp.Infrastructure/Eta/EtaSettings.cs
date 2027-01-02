using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Integrations;
using Microsoft.EntityFrameworkCore;
using AllamErp.Domain.Entities;

namespace AllamErp.Infrastructure.Eta;

/// <summary>مفاتيح إعدادات الفاتورة الإلكترونية. المفاتيح القديمة بتتشارك مع شاشة التكامل عشان القيم ماتضيعش.</summary>
public static class EtaKeys
{
    public const string Enabled = IntegrationKeys.EtaEnabled;
    public const string Environment = IntegrationKeys.EtaEnvironment;
    public const string ClientId = IntegrationKeys.EtaClientId;
    public const string ClientSecret = IntegrationKeys.EtaClientSecret;
    public const string CertificatePath = IntegrationKeys.EtaCertificatePath;
    public const string CertificatePassword = IntegrationKeys.EtaCertificatePassword;
    public const string IssuerName = IntegrationKeys.EtaIssuerName;

    public const string CertificateThumbprint = "Integration.Eta.CertificateThumbprint";
    public const string TaxRegistrationNumber = "Integration.Eta.Rin";
    public const string ActivityCode = "Integration.Eta.ActivityCode";
    public const string BranchId = "Integration.Eta.BranchId";
    public const string Governate = "Integration.Eta.Governate";
    public const string City = "Integration.Eta.City";
    public const string Street = "Integration.Eta.Street";
    public const string BuildingNumber = "Integration.Eta.BuildingNumber";
    public const string PostalCode = "Integration.Eta.PostalCode";
    public const string DefaultItemType = "Integration.Eta.DefaultItemType";
    public const string DefaultItemCode = "Integration.Eta.DefaultItemCode";
    public const string DefaultUnitType = "Integration.Eta.DefaultUnitType";
    public const string ZeroVatSubType = "Integration.Eta.ZeroVatSubType";
    public const string NationalIdThreshold = "Integration.Eta.NationalIdThreshold";
    public const string ReceiverGovernate = "Integration.Eta.ReceiverGovernate";
    public const string ReceiverCity = "Integration.Eta.ReceiverCity";
    public const string ReceiverBuilding = "Integration.Eta.ReceiverBuilding";
    public const string IdentityBaseUrl = "Integration.Eta.IdentityBaseUrl";
    public const string ApiBaseUrl = "Integration.Eta.ApiBaseUrl";
}

/// <summary>
/// إعدادات الفاتورة الإلكترونية كاملة. كل حاجة محتاجة للإرسال بتتقرأ من هنا،
/// ولو حاجة ناقصة الشاشة بتقول إيه بالظبط الناقص قبل أي محاولة.
/// </summary>
public sealed record EtaSetup(
    bool Enabled,
    string Environment,
    string? ClientId,
    string? ClientSecret,
    string? CertificatePath,
    string? CertificatePassword,
    string? CertificateThumbprint,
    string Rin,
    string IssuerName,
    string ActivityCode,
    string BranchId,
    string Governate,
    string City,
    string Street,
    string BuildingNumber,
    string? PostalCode,
    string DefaultItemType,
    string DefaultItemCode,
    string DefaultUnitType,
    string ZeroVatSubType,
    /// <summary>
    /// محجوز لمسار **الفاتورة المبسطة** — مش مستخدم حاليًا: المستند اللي بيتبني نوعه <c>i</c>
    /// دايمًا (فاتورة ضريبية)، واللي بيلزم رقم مشتري مهما كان الحد. الإعداد متساب في مكانه
    /// عن قصد: شيله بيدّي إحساس إن المسألة اتحلّت، ومسار المبسطة لسه مش مبني.
    /// </summary>
    decimal? NationalIdThreshold,
    string ReceiverGovernate,
    string ReceiverCity,
    string ReceiverBuilding,
    string? IdentityBaseUrl,
    string? ApiBaseUrl)
{
    /// <summary>العناوين الفعلية: الافتراضي حسب البيئة، وأي عنوان مكتوب في الإعدادات بيكسب.</summary>
    public EtaEndpoints Endpoints
    {
        get
        {
            var defaults = EtaEndpoints.For(Environment);
            return new EtaEndpoints(
                string.IsNullOrWhiteSpace(IdentityBaseUrl) ? defaults.IdentityBaseUrl : IdentityBaseUrl!.Trim().TrimEnd('/'),
                string.IsNullOrWhiteSpace(ApiBaseUrl) ? defaults.ApiBaseUrl : ApiBaseUrl!.Trim().TrimEnd('/'));
        }
    }

    public bool HasCertificate =>
        !string.IsNullOrWhiteSpace(CertificatePath) || !string.IsNullOrWhiteSpace(CertificateThumbprint);

    public bool HasCredentials =>
        !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    /// <summary>الشهادة والبيانات جاهزة — يعني الرفع ممكن يشتغل.</summary>
    public bool CanSubmit => Enabled && HasCertificate && HasCredentials && Problems.Count == 0;

    /// <summary>كل الناقص، بالعربي، بترتيب أولوية الإصلاح: التفعيل، الدخول، الشهادة، ثم بيانات المستند.</summary>
    public IReadOnlyList<string> Problems
    {
        get
        {
            var problems = new List<string>();
            if (!Enabled) problems.Add("الفاتورة الإلكترونية مش مفعّلة في الإعدادات.");
            if (!HasCredentials) problems.Add("بيانات الدخول (Client ID / Client Secret) ناقصة — بتاخدها من بوابة ETA.");
            if (!HasCertificate) problems.Add("شهادة eSeal مش مسجلة — حدّد ملف PFX أو بصمة شهادة في مخزن ويندوز.");
            problems.AddRange(DocumentProblems);
            return problems;
        }
    }

    /// <summary>
    /// الناقص في المستند نفسه: رقم التسجيل والنشاط واسم الشركة وعنوانها.
    /// الشهادة وبيانات الدخول **مش** هنا: دول بيوقفوا التوقيع والرفع، مش بناء المستند —
    /// عشان المستند يتولّد مسودة والشغل ما يقفش على شهادة لسه ما وصلتش.
    /// </summary>
    public IReadOnlyList<string> DocumentProblems
    {
        get
        {
            var problems = new List<string>();

            if (string.IsNullOrWhiteSpace(Rin)) problems.Add("رقم التسجيل الضريبي (RIN) مش مسجل.");
            else if (!IsDigits(Rin, 9, 11)) problems.Add("رقم التسجيل الضريبي لازم يكون من 9 لـ 11 رقم بدون حروف.");

            if (string.IsNullOrWhiteSpace(IssuerName)) problems.Add("اسم الشركة (المُصدر) مش مسجل.");
            if (string.IsNullOrWhiteSpace(ActivityCode)) problems.Add("كود النشاط الضريبي مش مسجل (مثال: 1811 للطباعة).");
            else if (!IsDigits(ActivityCode, 4, 4)) problems.Add("كود النشاط الضريبي لازم يكون 4 أرقام.");

            if (string.IsNullOrWhiteSpace(Governate) || string.IsNullOrWhiteSpace(City) ||
                string.IsNullOrWhiteSpace(Street) || string.IsNullOrWhiteSpace(BuildingNumber))
                problems.Add("عنوان المُصدر ناقص: المحافظة والمدينة والشارع ورقم المبنى مطلوبين.");

            return problems;
        }
    }

    private static bool IsDigits(string value, int min, int max) =>
        value.Length >= min && value.Length <= max && value.All(char.IsDigit);

    public static EtaSetup Empty { get; } = new(false, EtaEnvironments.PreProduction, null, null, null, null, null,
        string.Empty, string.Empty, "1811", "0", string.Empty, string.Empty, string.Empty, string.Empty, null,
        "EGS", string.Empty, "EA", "V004", 0m, string.Empty, string.Empty, string.Empty, null, null);
}

/// <summary>قراءة وكتابة إعدادات الفاتورة الإلكترونية من جدول الإعدادات نفسه (مفيش مفتاح في الكود).</summary>
public sealed class EtaSettingsStore
{
    private readonly IAppDbContext _db;

    public EtaSettingsStore(IAppDbContext db) => _db = db;

    public async Task<EtaSetup> LoadAsync(CancellationToken cancellationToken = default)
    {
        var keys = new[]
        {
            EtaKeys.Enabled, EtaKeys.Environment, EtaKeys.ClientId, EtaKeys.ClientSecret, EtaKeys.CertificatePath,
            EtaKeys.CertificatePassword, EtaKeys.CertificateThumbprint, EtaKeys.TaxRegistrationNumber,
            EtaKeys.IssuerName, EtaKeys.ActivityCode, EtaKeys.BranchId, EtaKeys.Governate, EtaKeys.City,
            EtaKeys.Street, EtaKeys.BuildingNumber, EtaKeys.PostalCode, EtaKeys.DefaultItemType,
            EtaKeys.DefaultItemCode, EtaKeys.DefaultUnitType, EtaKeys.ZeroVatSubType, EtaKeys.NationalIdThreshold,
            EtaKeys.ReceiverGovernate, EtaKeys.ReceiverCity, EtaKeys.ReceiverBuilding, EtaKeys.IdentityBaseUrl,
            EtaKeys.ApiBaseUrl
        };

        var stored = await _db.AppSettings.AsNoTracking()
            .Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, cancellationToken);

        string? Get(string key) => stored.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : null;

        return new EtaSetup(
            Enabled: bool.TryParse(Get(EtaKeys.Enabled), out var enabled) && enabled,
            Environment: Get(EtaKeys.Environment) ?? EtaEnvironments.PreProduction,
            ClientId: Get(EtaKeys.ClientId),
            ClientSecret: Get(EtaKeys.ClientSecret),
            CertificatePath: Get(EtaKeys.CertificatePath),
            CertificatePassword: Get(EtaKeys.CertificatePassword),
            CertificateThumbprint: Get(EtaKeys.CertificateThumbprint),
            Rin: Get(EtaKeys.TaxRegistrationNumber) ?? string.Empty,
            IssuerName: Get(EtaKeys.IssuerName) ?? string.Empty,
            ActivityCode: Get(EtaKeys.ActivityCode) ?? "1811",
            BranchId: Get(EtaKeys.BranchId) ?? "0",
            Governate: Get(EtaKeys.Governate) ?? string.Empty,
            City: Get(EtaKeys.City) ?? string.Empty,
            Street: Get(EtaKeys.Street) ?? string.Empty,
            BuildingNumber: Get(EtaKeys.BuildingNumber) ?? string.Empty,
            PostalCode: Get(EtaKeys.PostalCode),
            DefaultItemType: Get(EtaKeys.DefaultItemType) ?? "EGS",
            DefaultItemCode: Get(EtaKeys.DefaultItemCode) ?? string.Empty,
            DefaultUnitType: Get(EtaKeys.DefaultUnitType) ?? "EA",
            ZeroVatSubType: Get(EtaKeys.ZeroVatSubType) ?? "V004",
            NationalIdThreshold: decimal.TryParse(Get(EtaKeys.NationalIdThreshold), out var threshold) ? threshold : (decimal?)null,
            ReceiverGovernate: Get(EtaKeys.ReceiverGovernate) ?? string.Empty,
            ReceiverCity: Get(EtaKeys.ReceiverCity) ?? string.Empty,
            ReceiverBuilding: Get(EtaKeys.ReceiverBuilding) ?? string.Empty,
            IdentityBaseUrl: Get(EtaKeys.IdentityBaseUrl),
            ApiBaseUrl: Get(EtaKeys.ApiBaseUrl));
    }

    public async Task SaveAsync(EtaSetup setup, CancellationToken cancellationToken = default)
    {
        await PutAsync(EtaKeys.Enabled, setup.Enabled ? "true" : "false", cancellationToken);
        await PutAsync(EtaKeys.Environment, setup.Environment, cancellationToken);
        await PutAsync(EtaKeys.ClientId, setup.ClientId, cancellationToken);
        await PutAsync(EtaKeys.ClientSecret, setup.ClientSecret, cancellationToken);
        await PutAsync(EtaKeys.CertificatePath, setup.CertificatePath, cancellationToken);
        await PutAsync(EtaKeys.CertificatePassword, setup.CertificatePassword, cancellationToken);
        await PutAsync(EtaKeys.CertificateThumbprint, setup.CertificateThumbprint, cancellationToken);
        await PutAsync(EtaKeys.TaxRegistrationNumber, setup.Rin, cancellationToken);
        await PutAsync(EtaKeys.IssuerName, setup.IssuerName, cancellationToken);
        await PutAsync(EtaKeys.ActivityCode, setup.ActivityCode, cancellationToken);
        await PutAsync(EtaKeys.BranchId, setup.BranchId, cancellationToken);
        await PutAsync(EtaKeys.Governate, setup.Governate, cancellationToken);
        await PutAsync(EtaKeys.City, setup.City, cancellationToken);
        await PutAsync(EtaKeys.Street, setup.Street, cancellationToken);
        await PutAsync(EtaKeys.BuildingNumber, setup.BuildingNumber, cancellationToken);
        await PutAsync(EtaKeys.PostalCode, setup.PostalCode, cancellationToken);
        await PutAsync(EtaKeys.DefaultItemType, setup.DefaultItemType, cancellationToken);
        await PutAsync(EtaKeys.DefaultItemCode, setup.DefaultItemCode, cancellationToken);
        await PutAsync(EtaKeys.DefaultUnitType, setup.DefaultUnitType, cancellationToken);
        await PutAsync(EtaKeys.ZeroVatSubType, setup.ZeroVatSubType, cancellationToken);
        await PutAsync(EtaKeys.NationalIdThreshold, setup.NationalIdThreshold?.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken);
        await PutAsync(EtaKeys.ReceiverGovernate, setup.ReceiverGovernate, cancellationToken);
        await PutAsync(EtaKeys.ReceiverCity, setup.ReceiverCity, cancellationToken);
        await PutAsync(EtaKeys.ReceiverBuilding, setup.ReceiverBuilding, cancellationToken);
        await PutAsync(EtaKeys.IdentityBaseUrl, setup.IdentityBaseUrl, cancellationToken);
        await PutAsync(EtaKeys.ApiBaseUrl, setup.ApiBaseUrl, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task PutAsync(string key, string? value, CancellationToken cancellationToken)
    {
        var setting = await _db.AppSettings.FirstOrDefaultAsync(s => s.Key == key, cancellationToken);
        if (setting is null)
        {
            _db.AppSettings.Add(new AllamErp.Domain.Entities.AppSetting
            {
                Key = key,
                Value = value ?? string.Empty,
                DataType = "string"
            });
            return;
        }

        setting.Value = value ?? string.Empty;
    }
}
