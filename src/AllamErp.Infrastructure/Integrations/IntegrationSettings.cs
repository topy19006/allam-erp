using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Integrations;

/// <summary>مفاتيح إعدادات التكامل الخارجي — في جدول الإعدادات نفسه، ومفيش مفتاح مكتوب في الكود.</summary>
public static class IntegrationKeys
{
    public const string WhatsAppEnabled = "Integration.WhatsApp.Enabled";
    public const string WhatsAppPhoneNumberId = "Integration.WhatsApp.PhoneNumberId";
    public const string WhatsAppToken = "Integration.WhatsApp.Token";
    public const string WhatsAppTemplateLang = "Integration.WhatsApp.TemplateLang";

    public const string EmailEnabled = "Integration.Email.Enabled";
    public const string EmailHost = "Integration.Email.SmtpHost";
    public const string EmailPort = "Integration.Email.SmtpPort";
    public const string EmailUser = "Integration.Email.User";
    public const string EmailPassword = "Integration.Email.Password";
    public const string EmailFrom = "Integration.Email.From";

    public const string SmsEnabled = "Integration.Sms.Enabled";
    public const string SmsEndpoint = "Integration.Sms.Endpoint";
    public const string SmsApiKey = "Integration.Sms.ApiKey";
    public const string SmsSender = "Integration.Sms.Sender";

    public const string EtaEnabled = "Integration.Eta.Enabled";
    public const string EtaEnvironment = "Integration.Eta.Environment";
    public const string EtaClientId = "Integration.Eta.ClientId";
    public const string EtaClientSecret = "Integration.Eta.ClientSecret";
    public const string EtaCertificatePath = "Integration.Eta.CertificatePath";
    public const string EtaCertificatePassword = "Integration.Eta.CertificatePassword";
    public const string EtaIssuerName = "Integration.Eta.IssuerName";
    public const string EtaIssuerId = "Integration.Eta.IssuerId";

    public const string ApiEnabled = "Integration.Api.Enabled";
    public const string ApiPort = "Integration.Api.Port";
    public const string ApiListenOnLan = "Integration.Api.ListenOnLan";

    public const string NotifyInvoiceIssued = "Integration.Notify.InvoiceIssued";
    public const string NotifyChequeDue = "Integration.Notify.ChequeDue";
    public const string NotifyOrderLate = "Integration.Notify.OrderLate";
    public const string NotifyRecipient = "Integration.Notify.Recipient";
}

/// <summary>قراءة/كتابة إعدادات التكامل مع حالة جاهزية واضحة لكل قناة.</summary>
public sealed class IntegrationSettingsService
{
    private readonly IAppDbContext _db;

    public IntegrationSettingsService(IAppDbContext db) => _db = db;

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) =>
        (await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == key, cancellationToken))?.Value;

    public async Task<bool> GetBoolAsync(string key, bool fallback = false, CancellationToken cancellationToken = default)
    {
        var raw = await GetAsync(key, cancellationToken);
        return bool.TryParse(raw, out var value) ? value : fallback;
    }

    public async Task<int> GetIntAsync(string key, int fallback, CancellationToken cancellationToken = default)
    {
        var raw = await GetAsync(key, cancellationToken);
        return int.TryParse(raw, out var value) ? value : fallback;
    }

    public async Task SetAsync(string key, string? value, CancellationToken cancellationToken = default)
    {
        var setting = await _db.AppSettings.FirstOrDefaultAsync(s => s.Key == key, cancellationToken);
        if (setting is null)
        {
            _db.AppSettings.Add(new AppSetting { Key = key, Value = value ?? string.Empty, DataType = "string" });
        }
        else
        {
            setting.Value = value ?? string.Empty;
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<WhatsAppConfig> WhatsAppAsync(CancellationToken cancellationToken = default) =>
        new(await GetBoolAsync(IntegrationKeys.WhatsAppEnabled, false, cancellationToken),
            await GetAsync(IntegrationKeys.WhatsAppPhoneNumberId, cancellationToken),
            await GetAsync(IntegrationKeys.WhatsAppToken, cancellationToken),
            await GetAsync(IntegrationKeys.WhatsAppTemplateLang, cancellationToken) ?? "ar");

    public async Task<EmailConfig> EmailAsync(CancellationToken cancellationToken = default) =>
        new(await GetBoolAsync(IntegrationKeys.EmailEnabled, false, cancellationToken),
            await GetAsync(IntegrationKeys.EmailHost, cancellationToken),
            await GetIntAsync(IntegrationKeys.EmailPort, 587, cancellationToken),
            await GetAsync(IntegrationKeys.EmailUser, cancellationToken),
            await GetAsync(IntegrationKeys.EmailPassword, cancellationToken),
            await GetAsync(IntegrationKeys.EmailFrom, cancellationToken));

    public async Task<SmsConfig> SmsAsync(CancellationToken cancellationToken = default) =>
        new(await GetBoolAsync(IntegrationKeys.SmsEnabled, false, cancellationToken),
            await GetAsync(IntegrationKeys.SmsEndpoint, cancellationToken),
            await GetAsync(IntegrationKeys.SmsApiKey, cancellationToken),
            await GetAsync(IntegrationKeys.SmsSender, cancellationToken));

    public async Task<EtaConfig> EtaAsync(CancellationToken cancellationToken = default) =>
        new(await GetBoolAsync(IntegrationKeys.EtaEnabled, false, cancellationToken),
            await GetAsync(IntegrationKeys.EtaEnvironment, cancellationToken) ?? "preprod",
            await GetAsync(IntegrationKeys.EtaClientId, cancellationToken),
            await GetAsync(IntegrationKeys.EtaClientSecret, cancellationToken),
            await GetAsync(IntegrationKeys.EtaCertificatePath, cancellationToken),
            await GetAsync(IntegrationKeys.EtaCertificatePassword, cancellationToken),
            await GetAsync(IntegrationKeys.EtaIssuerName, cancellationToken),
            await GetAsync(IntegrationKeys.EtaIssuerId, cancellationToken));
}

public sealed record WhatsAppConfig(bool Enabled, string? PhoneNumberId, string? Token, string TemplateLang)
{
    /// <summary>القناة جاهزة لما تكون مفعّلة ومعاها رقم وتوكن.</summary>
    public bool IsReady => Enabled && !string.IsNullOrWhiteSpace(PhoneNumberId) && !string.IsNullOrWhiteSpace(Token);
    public string Missing => !Enabled ? "واتساب الأعمال مش مفعّل في الإعدادات"
        : string.IsNullOrWhiteSpace(PhoneNumberId) ? "رقم واتساب الأعمال (Phone Number ID) مش مسجّل"
        : string.IsNullOrWhiteSpace(Token) ? "توكن واتساب الأعمال مش مسجّل"
        : string.Empty;
}

public sealed record EmailConfig(bool Enabled, string? Host, int Port, string? User, string? Password, string? From)
{
    public bool IsReady => Enabled && !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(From);
    public string Missing => !Enabled ? "الإيميل مش مفعّل في الإعدادات"
        : string.IsNullOrWhiteSpace(Host) ? "سيرفر SMTP مش مسجّل"
        : string.IsNullOrWhiteSpace(From) ? "إيميل المرسل مش مسجّل"
        : string.Empty;
}

public sealed record SmsConfig(bool Enabled, string? Endpoint, string? ApiKey, string? Sender)
{
    public bool IsReady => Enabled && !string.IsNullOrWhiteSpace(Endpoint) && !string.IsNullOrWhiteSpace(ApiKey);
    public string Missing => !Enabled ? "SMS مش مفعّل في الإعدادات"
        : string.IsNullOrWhiteSpace(Endpoint) ? "عنوان بوابة SMS مش مسجّل"
        : string.IsNullOrWhiteSpace(ApiKey) ? "مفتاح بوابة SMS مش مسجّل"
        : string.Empty;
}

public sealed record EtaConfig(bool Enabled, string Environment, string? ClientId, string? ClientSecret,
    string? CertificatePath, string? CertificatePassword, string? IssuerName, string? IssuerId)
{
    /// <summary>ETA بتحتاج شهادة eSeal — من غيرها التصدير بس والرفع مقفول.</summary>
    public bool HasCertificate => !string.IsNullOrWhiteSpace(CertificatePath);
    public bool IsReady => Enabled && HasCertificate && !string.IsNullOrWhiteSpace(ClientId);
    public string Missing => !Enabled ? "الفاتورة الإلكترونية مش مفعّلة في الإعدادات"
        : !HasCertificate ? "شهادة eSeal مش مرفوعة (لسه موقوفة على الشهادة)"
        : string.IsNullOrWhiteSpace(ClientId) ? "Client ID بتاع ETA مش مسجّل"
        : string.Empty;
}
