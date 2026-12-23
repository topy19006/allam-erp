using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Integrations;

public sealed record OutboundRequest(string Channel, string Kind, string Recipient, string Body, string? Subject = null,
    string? TemplateKey = null, string? AttachmentPath = null, int? PartyId = null, string? PartyName = null,
    string? RelatedType = null, int? RelatedId = null);

public sealed record OutboundResult(bool Sent, string Status, string Message, int MessageId);

/// <summary>
/// إرسال رسالة على قناة خارجية (واتساب أعمال / إيميل / SMS) وتسجيل كل محاولة في سجل الرسائل.
/// القناة اللي مفيهاش مفاتيح بترجع «محتاجة إعداد» بسبب واضح، ومفيش رسالة بتتبعت من غير تسجيل.
/// </summary>
public sealed class OutboundMessagingService
{
    private readonly IIntegrationDbContext _db;
    private readonly IntegrationSettingsService _settings;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;
    private readonly HttpClient _http;

    public OutboundMessagingService(IIntegrationDbContext db, IntegrationSettingsService settings, IClock clock,
        ICurrentUser user, HttpClient? http = null)
    {
        _db = db;
        _settings = settings;
        _clock = clock;
        _user = user;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    }

    /// <summary>حالة القنوات — اللي الشاشة بتعرضه: جاهزة ولا ناقصها إيه.</summary>
    public async Task<IReadOnlyList<(string Channel, bool Ready, string Detail)>> ChannelStatusAsync(
        CancellationToken cancellationToken = default)
    {
        var whatsapp = await _settings.WhatsAppAsync(cancellationToken);
        var email = await _settings.EmailAsync(cancellationToken);
        var sms = await _settings.SmsAsync(cancellationToken);
        return new[]
        {
            ("whatsapp", whatsapp.IsReady, whatsapp.IsReady ? "جاهز" : whatsapp.Missing),
            ("email", email.IsReady, email.IsReady ? "جاهز" : email.Missing),
            ("sms", sms.IsReady, sms.IsReady ? "جاهز" : sms.Missing)
        };
    }

    public async Task<OutboundResult> SendAsync(OutboundRequest request, CancellationToken cancellationToken = default)
    {
        var message = new OutboundMessage
        {
            Channel = request.Channel.ToLowerInvariant(),
            Kind = request.Kind,
            TemplateKey = request.TemplateKey,
            PartyId = request.PartyId,
            PartyName = request.PartyName,
            Recipient = request.Recipient,
            Subject = request.Subject,
            Body = request.Body,
            AttachmentPath = request.AttachmentPath,
            RelatedType = request.RelatedType,
            RelatedId = request.RelatedId,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _user.UserId
        };

        try
        {
            var (status, providerId, error) = message.Channel switch
            {
                "whatsapp" => await SendWhatsAppAsync(request, cancellationToken),
                "email" => await SendEmailAsync(request, cancellationToken),
                "sms" => await SendSmsAsync(request, cancellationToken),
                _ => ("failed", null, $"قناة غير معروفة: {request.Channel}")
            };

            message.Status = status;
            message.ProviderMessageId = providerId;
            message.Error = error;
            message.Attempts = 1;
            if (status == "sent") message.SentAt = _clock.UtcNow;
        }
        catch (Exception ex)
        {
            message.Status = "failed";
            message.Error = ex.Message;
            message.Attempts = 1;
        }

        _db.OutboundMessages.Add(message);
        await _db.SaveChangesAsync(cancellationToken);

        return new OutboundResult(message.Status == "sent", message.Status,
            message.Status switch
            {
                "sent" => "اتبعتت",
                "needs-config" => message.Error ?? "القناة محتاجة إعداد",
                _ => message.Error ?? "الإرسال فشل"
            }, message.Id);
    }

    private async Task<(string Status, string? ProviderId, string? Error)> SendWhatsAppAsync(OutboundRequest request,
        CancellationToken cancellationToken)
    {
        var config = await _settings.WhatsAppAsync(cancellationToken);
        if (!config.IsReady) return ("needs-config", null, config.Missing);

        var payload = new
        {
            messaging_product = "whatsapp",
            to = NormalizePhone(request.Recipient),
            type = "text",
            text = new { preview_url = false, body = request.Body }
        };

        using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post,
            $"https://graph.facebook.com/v20.0/{config.PhoneNumberId}/messages")
        {
            Content = content
        };
        httpRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", config.Token);

        try
        {
            using var response = await _http.SendAsync(httpRequest, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
                return ("failed", null, $"واتساب رفض الرسالة ({(int)response.StatusCode}): {Truncate(body)}");

            using var document = JsonDocument.Parse(body);
            var id = document.RootElement.TryGetProperty("messages", out var messages) && messages.GetArrayLength() > 0
                ? messages[0].GetProperty("id").GetString()
                : null;
            return ("sent", id, null);
        }
        catch (Exception ex)
        {
            return ("failed", null, ex.Message);
        }
    }

    private async Task<(string Status, string? ProviderId, string? Error)> SendEmailAsync(OutboundRequest request,
        CancellationToken cancellationToken)
    {
        var config = await _settings.EmailAsync(cancellationToken);
        if (!config.IsReady) return ("needs-config", null, config.Missing);

        try
        {
            using var client = new SmtpClient(config.Host, config.Port) { EnableSsl = true };
            if (!string.IsNullOrWhiteSpace(config.User))
                client.Credentials = new NetworkCredential(config.User, config.Password);

            using var mail = new MailMessage(config.From!, request.Recipient)
            {
                Subject = request.Subject ?? "علام ERP",
                Body = request.Body,
                IsBodyHtml = false,
                BodyEncoding = Encoding.UTF8,
                SubjectEncoding = Encoding.UTF8
            };
            if (!string.IsNullOrWhiteSpace(request.AttachmentPath) && File.Exists(request.AttachmentPath))
                mail.Attachments.Add(new Attachment(request.AttachmentPath));

            await client.SendMailAsync(mail, cancellationToken);
            return ("sent", null, null);
        }
        catch (Exception ex)
        {
            return ("failed", null, ex.Message);
        }
    }

    private async Task<(string Status, string? ProviderId, string? Error)> SendSmsAsync(OutboundRequest request,
        CancellationToken cancellationToken)
    {
        var config = await _settings.SmsAsync(cancellationToken);
        if (!config.IsReady) return ("needs-config", null, config.Missing);

        var payload = new { to = NormalizePhone(request.Recipient), sender = config.Sender, text = request.Body };
        using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, config.Endpoint) { Content = content };
        httpRequest.Headers.Add("Authorization", $"Bearer {config.ApiKey}");

        try
        {
            using var response = await _http.SendAsync(httpRequest, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return response.IsSuccessStatusCode
                ? ("sent", null, null)
                : ("failed", null, $"بوابة SMS رفضت الرسالة ({(int)response.StatusCode}): {Truncate(body)}");
        }
        catch (Exception ex)
        {
            return ("failed", null, ex.Message);
        }
    }

    /// <summary>أرقام مصر: ٠١xxxxxxxxx بتتحول ٢٠١xxxxxxxxx — واتساب بيطلب كود الدولة.</summary>
    public static string NormalizePhone(string phone)
    {
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.StartsWith("00", StringComparison.Ordinal)) digits = digits[2..];
        if (digits.StartsWith("0", StringComparison.Ordinal) && digits.Length == 11) digits = "20" + digits[1..];
        return digits;
    }

    private static string Truncate(string value) => value.Length <= 300 ? value : value[..300];

    public async Task<IReadOnlyList<OutboundMessage>> RecentAsync(int take = 100,
        CancellationToken cancellationToken = default) =>
        await _db.OutboundMessages.OrderByDescending(m => m.CreatedAt).Take(take).ToListAsync(cancellationToken);

    /// <summary>نصوص القوالب الجاهزة — نفس القالب بينفع واتساب وإيميل وSMS.</summary>
    public static string Template(string kind, string partyName, string companyName, string detail) => kind switch
    {
        "invoice" => $"أهلًا {partyName}، فاتورة جديدة من {companyName}.\n{detail}\nشكرًا لتعاملكم معانا.",
        "quote" => $"أهلًا {partyName}، عرض سعر من {companyName}.\n{detail}\nالعرض ساري حسب المدة المكتوبة.",
        "statement" => $"أهلًا {partyName}، كشف حسابك من {companyName}.\n{detail}",
        "dunning" => $"أهلًا {partyName}، تذكير ودّي من {companyName} بمستحق متأخر.\n{detail}",
        "order-confirmation" => $"أهلًا {partyName}، استلمنا طلبك في {companyName}.\n{detail}\nهنبلغك أول ما يجهز.",
        "report" => $"تقرير {detail} من {companyName}.",
        _ => $"{partyName}\n{detail}"
    };

    public static string FormatMoney(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
