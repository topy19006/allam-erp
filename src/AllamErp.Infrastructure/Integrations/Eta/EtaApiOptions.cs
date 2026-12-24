namespace AllamErp.Infrastructure.Integrations.Eta;

/// <summary>
/// إعدادات عميل ETA — البيئة والعناوين والمهلة وإعادة المحاولة.
/// العناوين من توثيق ETA الرسمي (https://sdk.invoicing.eta.gov.eg/faq/):
/// PreProd: identity https://id.preprod.eta.gov.eg — API https://api.preprod.invoicing.eta.gov.eg
/// Prod:    identity https://id.eta.gov.eg — API https://api.invoicing.eta.gov.eg
/// </summary>
public sealed record EtaApiOptions
{
    /// <summary>المفتاح Integration.Eta.Enabled — من غيره العميل ما بيكلمش الشبكة خالص.</summary>
    public bool Enabled { get; init; }

    /// <summary>المفتاح Integration.Eta.Environment — preprod أو production.</summary>
    public string Environment { get; init; } = "preprod";

    public string? ClientId { get; init; }
    public string? ClientSecret { get; init; }

    /// <summary>رقم التسجيل لما النظام بيشتغل كوسيط (intermediary) عن مكلّف — هيدر onbehalfof.</summary>
    public string? OnBehalfOf { get; init; }

    /// <summary>مهلة كل طلب. الـHttpClient نفسه مالوش مهلة، المهلة هنا لكل محاولة.</summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>عدد المحاولات الكلي (١ = بدون إعادة محاولة).</summary>
    public int MaxAttempts { get; init; } = 4;

    /// <summary>أول تأخير قبل إعادة المحاولة، وبعدها بيتراجع أسّي (١، ٢، ٤ ... ثانية).</summary>
    public TimeSpan BaseRetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>سقف التأخير بين المحاولات.</summary>
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>بنعتبر التوكن منتهي قبل انتهائه الحقيقي بالهامش ده.</summary>
    public TimeSpan TokenExpirySkew { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>اختياري: scope للتوكن. التوثيق بيقول إنه مش مطلوب للوصول الخارجي، فبنسيبه فاضي.</summary>
    public string? Scope { get; init; }

    public bool IsProductionEnvironment => IsProduction(Environment);

    public string IdentityBaseUrl => IdentityBaseUrlFor(Environment);

    public string ApiBaseUrl => ApiBaseUrlFor(Environment);

    /// <summary>جاهز للإرسال؟ (الشهادة مش شرط هنا — التوقيع مسؤولية تجهيز الـpayload.)</summary>
    public bool IsConfigured =>
        Enabled && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    /// <summary>الناقص بالعربي — بتتعرض للمستخدم زي ما هي.</summary>
    public string Missing =>
        !Enabled ? "الفاتورة الإلكترونية مش مفعّلة في الإعدادات"
        : string.IsNullOrWhiteSpace(ClientId) ? "Client ID بتاع ETA مش مسجّل"
        : string.IsNullOrWhiteSpace(ClientSecret) ? "Client Secret بتاع ETA مش مسجّل"
        : string.Empty;

    public static string IdentityBaseUrlFor(string? environment) =>
        IsProduction(environment) ? "https://id.eta.gov.eg" : "https://id.preprod.eta.gov.eg";

    public static string ApiBaseUrlFor(string? environment) =>
        IsProduction(environment) ? "https://api.invoicing.eta.gov.eg" : "https://api.preprod.invoicing.eta.gov.eg";

    /// <summary>أي قيمة غير production بتتعامل كـpre-production — أأمن من إرسال فاتورة حقيقية بالغلط.</summary>
    public static bool IsProduction(string? environment) =>
        environment?.Trim().ToLowerInvariant() is "production" or "prod" or "live";

    public static EtaApiOptions FromConfig(EtaConfig config) => new()
    {
        Enabled = config.Enabled,
        Environment = string.IsNullOrWhiteSpace(config.Environment) ? "preprod" : config.Environment,
        ClientId = config.ClientId,
        ClientSecret = config.ClientSecret
    };
}

/// <summary>بيوفر إعدادات ETA وقت الطلب، عشان تبديل البيئة يتم من الإعدادات من غير إعادة تشغيل.</summary>
public interface IEtaApiOptionsProvider
{
    Task<EtaApiOptions> GetAsync(CancellationToken cancellationToken = default);
}

public sealed class EtaApiOptionsProvider : IEtaApiOptionsProvider
{
    private readonly IntegrationSettingsService _settings;

    public EtaApiOptionsProvider(IntegrationSettingsService settings) => _settings = settings;

    public async Task<EtaApiOptions> GetAsync(CancellationToken cancellationToken = default) =>
        EtaApiOptions.FromConfig(await _settings.EtaAsync(cancellationToken));
}
