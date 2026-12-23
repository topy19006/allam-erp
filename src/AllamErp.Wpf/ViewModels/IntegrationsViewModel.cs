using System.Collections.ObjectModel;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Integrations;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed record ChannelStatusRow(string Channel, string Title, string Status, string Tone);

public sealed record MessageLogRow(string When, string Channel, string Kind, string Recipient, string Status,
    string Detail);

public sealed record ApiKeyRow(int Id, string Name, string Prefix, string Scope, bool IsActive, string LastUsed);

/// <summary>صف تنبيه قابل للتعديل من الشاشة (الخانة والمستقبِل).</summary>
public sealed class NotificationRow
{
    public NotificationRow(string kind, string title, bool enabled, string channel, string recipient)
    {
        Kind = kind;
        Title = title;
        Enabled = enabled;
        Channel = channel;
        Recipient = recipient;
    }

    public string Kind { get; }
    public string Title { get; }
    public bool Enabled { get; set; }
    public string Channel { get; set; }
    public string Recipient { get; set; }
}

public sealed record EtaRow(string InvoiceNumber, string Uuid, string Status, string Created);

/// <summary>
/// القسم ١١ (الشاشة): إعداد القنوات الخارجية وحالتها، سجل الرسائل، مفاتيح الواجهة البرمجية،
/// التنبيهات، وحالة الفاتورة الإلكترونية — كل قناة بتقول الناقص فيها بالعربي.
/// </summary>
public sealed partial class IntegrationsViewModel : ObservableObject
{
    private readonly IntegrationSettingsService _settings;
    private readonly OutboundMessagingService _messaging;
    private readonly ApiKeyService _keys;
    private readonly NotificationService _notifications;
    private readonly EtaInvoiceService _eta;
    private readonly IClock _clock;

    [ObservableProperty] private bool whatsAppEnabled;
    [ObservableProperty] private string whatsAppPhoneNumberId = string.Empty;
    [ObservableProperty] private string whatsAppToken = string.Empty;
    [ObservableProperty] private bool emailEnabled;
    [ObservableProperty] private string emailHost = string.Empty;
    [ObservableProperty] private string emailPort = "587";
    [ObservableProperty] private string emailUser = string.Empty;
    [ObservableProperty] private string emailPassword = string.Empty;
    [ObservableProperty] private string emailFrom = string.Empty;
    [ObservableProperty] private bool smsEnabled;
    [ObservableProperty] private string smsEndpoint = string.Empty;
    [ObservableProperty] private string smsApiKey = string.Empty;
    [ObservableProperty] private string smsSender = string.Empty;
    [ObservableProperty] private bool etaEnabled;
    [ObservableProperty] private string etaCertificatePath = string.Empty;
    [ObservableProperty] private string etaClientId = string.Empty;
    [ObservableProperty] private bool apiEnabled;
    [ObservableProperty] private string apiPort = "5199";
    [ObservableProperty] private string newKeyName = string.Empty;
    [ObservableProperty] private string newKeyScope = "read";
    [ObservableProperty] private string createdKey = string.Empty;
    [ObservableProperty] private string testRecipient = string.Empty;
    [ObservableProperty] private string etaInvoiceId = string.Empty;
    [ObservableProperty] private string statusMessage = string.Empty;

    public IntegrationsViewModel(AppDbContext db, IClock clock, ICurrentUser user)
    {
        _clock = clock;
        _settings = new IntegrationSettingsService(db);
        _messaging = new OutboundMessagingService(db, _settings, clock, user);
        _keys = new ApiKeyService(db, clock, user);
        _notifications = new NotificationService(db, _messaging, _settings, clock);
        _eta = new EtaInvoiceService(db, _settings, clock, user);
    }

    public ObservableCollection<ChannelStatusRow> Channels { get; } = new();
    public ObservableCollection<MessageLogRow> Messages { get; } = new();
    public ObservableCollection<ApiKeyRow> Keys { get; } = new();
    public ObservableCollection<NotificationRow> Notifications { get; } = new();
    public ObservableCollection<EtaRow> EtaRows { get; } = new();

    public IReadOnlyList<string> Scopes { get; } = new[] { "read", "write" };

    public async Task LoadAsync()
    {
        await LoadSettingsAsync();
        await LoadListsAsync();
    }

    private async Task LoadSettingsAsync()
    {
        WhatsAppEnabled = await _settings.GetBoolAsync(IntegrationKeys.WhatsAppEnabled);
        WhatsAppPhoneNumberId = await _settings.GetAsync(IntegrationKeys.WhatsAppPhoneNumberId) ?? string.Empty;
        WhatsAppToken = await _settings.GetAsync(IntegrationKeys.WhatsAppToken) ?? string.Empty;

        EmailEnabled = await _settings.GetBoolAsync(IntegrationKeys.EmailEnabled);
        EmailHost = await _settings.GetAsync(IntegrationKeys.EmailHost) ?? string.Empty;
        EmailPort = (await _settings.GetIntAsync(IntegrationKeys.EmailPort, 587)).ToString();
        EmailUser = await _settings.GetAsync(IntegrationKeys.EmailUser) ?? string.Empty;
        EmailPassword = await _settings.GetAsync(IntegrationKeys.EmailPassword) ?? string.Empty;
        EmailFrom = await _settings.GetAsync(IntegrationKeys.EmailFrom) ?? string.Empty;

        SmsEnabled = await _settings.GetBoolAsync(IntegrationKeys.SmsEnabled);
        SmsEndpoint = await _settings.GetAsync(IntegrationKeys.SmsEndpoint) ?? string.Empty;
        SmsApiKey = await _settings.GetAsync(IntegrationKeys.SmsApiKey) ?? string.Empty;
        SmsSender = await _settings.GetAsync(IntegrationKeys.SmsSender) ?? string.Empty;

        EtaEnabled = await _settings.GetBoolAsync(IntegrationKeys.EtaEnabled);
        EtaCertificatePath = await _settings.GetAsync(IntegrationKeys.EtaCertificatePath) ?? string.Empty;
        EtaClientId = await _settings.GetAsync(IntegrationKeys.EtaClientId) ?? string.Empty;

        ApiEnabled = await _settings.GetBoolAsync(IntegrationKeys.ApiEnabled);
        ApiPort = (await _settings.GetIntAsync(IntegrationKeys.ApiPort, 5199)).ToString();
    }

    private async Task LoadListsAsync()
    {
        Channels.Clear();
        foreach (var (channel, ready, detail) in await _messaging.ChannelStatusAsync())
            Channels.Add(new ChannelStatusRow(channel, ChannelTitle(channel), ready ? "جاهز" : detail,
                ready ? "good" : "warning"));

        Messages.Clear();
        foreach (var message in await _messaging.RecentAsync(100))
            Messages.Add(new MessageLogRow(message.CreatedAt.ToLocalTime().ToString("dd/MM HH:mm"),
                ChannelTitle(message.Channel), message.Kind, message.Recipient, message.Status,
                message.Error ?? string.Empty));

        Keys.Clear();
        foreach (var key in await _keys.ListAsync())
            Keys.Add(new ApiKeyRow(key.Id, key.Name, key.Prefix, key.Scope, key.IsActive,
                key.LastUsedAt?.ToLocalTime().ToString("dd/MM HH:mm") ?? "لسه مستخدمش"));

        Notifications.Clear();
        foreach (var row in await _notifications.LoadSettingsAsync())
            Notifications.Add(new NotificationRow(row.Kind, row.Title, row.Enabled, row.Channel, row.Recipient));

        EtaRows.Clear();
        foreach (var row in await _eta.RecentAsync(50))
            EtaRows.Add(new EtaRow(row.InvoiceNumber, row.Uuid[..Math.Min(8, row.Uuid.Length)], row.Status,
                row.CreatedAt.ToLocalTime().ToString("dd/MM HH:mm")));
    }

    private static string ChannelTitle(string channel) => channel switch
    {
        "whatsapp" => "واتساب أعمال",
        "email" => "إيميل",
        "sms" => "رسائل SMS",
        _ => channel
    };

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        await _settings.SetAsync(IntegrationKeys.WhatsAppEnabled, WhatsAppEnabled ? "true" : "false");
        await _settings.SetAsync(IntegrationKeys.WhatsAppPhoneNumberId, WhatsAppPhoneNumberId.Trim());
        await _settings.SetAsync(IntegrationKeys.WhatsAppToken, WhatsAppToken.Trim());

        await _settings.SetAsync(IntegrationKeys.EmailEnabled, EmailEnabled ? "true" : "false");
        await _settings.SetAsync(IntegrationKeys.EmailHost, EmailHost.Trim());
        await _settings.SetAsync(IntegrationKeys.EmailPort, EmailPort.Trim());
        await _settings.SetAsync(IntegrationKeys.EmailUser, EmailUser.Trim());
        await _settings.SetAsync(IntegrationKeys.EmailPassword, EmailPassword);
        await _settings.SetAsync(IntegrationKeys.EmailFrom, EmailFrom.Trim());

        await _settings.SetAsync(IntegrationKeys.SmsEnabled, SmsEnabled ? "true" : "false");
        await _settings.SetAsync(IntegrationKeys.SmsEndpoint, SmsEndpoint.Trim());
        await _settings.SetAsync(IntegrationKeys.SmsApiKey, SmsApiKey.Trim());
        await _settings.SetAsync(IntegrationKeys.SmsSender, SmsSender.Trim());

        await _settings.SetAsync(IntegrationKeys.EtaEnabled, EtaEnabled ? "true" : "false");
        await _settings.SetAsync(IntegrationKeys.EtaCertificatePath, EtaCertificatePath.Trim());
        await _settings.SetAsync(IntegrationKeys.EtaClientId, EtaClientId.Trim());

        await _settings.SetAsync(IntegrationKeys.ApiEnabled, ApiEnabled ? "true" : "false");
        await _settings.SetAsync(IntegrationKeys.ApiPort, ApiPort.Trim());

        StatusMessage = "الإعدادات اتحفظت — القنوات الجاهزة بس هي اللي هتشتغل.";
        await LoadListsAsync();
    }

    [RelayCommand]
    private async Task SendTestAsync()
    {
        if (string.IsNullOrWhiteSpace(TestRecipient))
        {
            StatusMessage = "اكتب رقم أو إيميل للتجربة.";
            return;
        }

        var channel = EmailEnabled && EmailHost.Length > 0 ? "email" : "whatsapp";
        var result = await _messaging.SendAsync(new OutboundRequest(channel, "report", TestRecipient.Trim(),
            "رسالة تجربة من علام ERP — لو وصلتك يبقى القناة شغالة."));
        StatusMessage = result.Message;
        await LoadListsAsync();
    }

    [RelayCommand]
    private async Task CreateKeyAsync()
    {
        if (string.IsNullOrWhiteSpace(NewKeyName))
        {
            StatusMessage = "اكتب اسم المفتاح (مثلاً: تابلت الورشة).";
            return;
        }

        var created = await _keys.CreateAsync(NewKeyName.Trim(), NewKeyScope);
        CreatedKey = created.PlainKey;
        StatusMessage = "المفتاح اتولد — انسخه دلوقتي، مش هيتعرض تاني.";
        NewKeyName = string.Empty;
        await LoadListsAsync();
    }

    [RelayCommand]
    private async Task RevokeKeyAsync(ApiKeyRow? row)
    {
        if (row is null) return;
        await _keys.RevokeAsync(row.Id);
        StatusMessage = "المفتاح اتلغى.";
        await LoadListsAsync();
    }

    [RelayCommand]
    private async Task SaveNotificationAsync(NotificationRow? row)
    {
        if (row is null) return;
        await _notifications.SaveSettingAsync(row.Kind, row.Enabled, row.Channel, row.Recipient);
        StatusMessage = "إعداد التنبيه اتحفظ.";
    }

    [RelayCommand]
    private async Task RunNotificationsAsync()
    {
        var result = await _notifications.RunAsync();
        StatusMessage = $"اتبعته {result.Sent} · اتخطى {result.Skipped} · فشل {result.Failed}";
        await LoadListsAsync();
    }

    [RelayCommand]
    private async Task ExportEtaAsync()
    {
        if (!int.TryParse(EtaInvoiceId, out var invoiceId))
        {
            StatusMessage = "اكتب رقم الفاتورة الداخلي (Id) أو افتحها من شاشة الفواتير.";
            return;
        }

        var result = await _eta.ExportAsync(invoiceId, "json");
        StatusMessage = result.Message;
        await LoadListsAsync();
    }

    [RelayCommand]
    private async Task SubmitEtaAsync()
    {
        if (!int.TryParse(EtaInvoiceId, out var invoiceId))
        {
            StatusMessage = "اكتب رقم الفاتورة الداخلي (Id).";
            return;
        }

        var result = await _eta.SubmitAsync(invoiceId);
        StatusMessage = result.Message;
        await LoadListsAsync();
    }
}
