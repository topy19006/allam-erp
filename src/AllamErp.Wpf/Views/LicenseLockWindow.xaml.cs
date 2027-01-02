using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

/// <summary>
/// شاشة القفل: الشاشة الوحيدة اللي بتشتغل لما الاشتراك يخلص.
/// مالهاش شريط عنوان، ومش بتتقفل بـ Esc ولا Alt+F4 ولا أي مفتاح — القفل بيتفك بتفعيل ناجح بس.
/// </summary>
public partial class LicenseLockWindow : Window
{
    /// <summary>بيانات التواصل — مكان واحد، ومفيش أي سطر تاني على الشاشة بيوعد بحاجة.</summary>
    public const string ContactPhone = "01012379950";
    public const string ContactWhatsApp = "https://wa.me/201012379950";
    public const string ContactEmail = "sonmoon606@gmail.com";

    private static readonly string[] ArabicMonths =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر",
    };

    private readonly ILicenseService _license;
    private readonly IServiceScopeFactory _scopes;
    private bool _allowClose;
    private bool _busy;

    /// <summary>بيتنادى لما التفعيل ينجح — التطبيق بيقفل الشاشة دي ويفتح الشغل العادي.</summary>
    public event EventHandler? Unlocked;

    public LicenseLockWindow(ILicenseService license, IServiceScopeFactory scopes)
    {
        _license = license;
        _scopes = scopes;
        InitializeComponent();

        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += OnLoaded;

        ContactPhoneText.Text = ContactPhone;
        MachineText.Text = _license.MachineId;
        EmailButton.Content = ContactEmail;
        DeviceChipText.Text = Environment.MachineName;
        SerialBox.Focus();
        _ = LoadDetailsAsync();
    }

    /// <summary>تاريخ بالعربي بأرقام إنجليزي — الشاشة كلها أرقامها إنجليزي.</summary>
    public static string ArabicDate(DateTime date) => $"{date.Day} {ArabicMonths[date.Month - 1]} {date.Year}";

    private async Task LoadDetailsAsync()
    {
        try
        {
            var info = await _license.GetStoredLicenseAsync();
            if (info is not null)
            {
                DetailExpiry.Text = ArabicDate(info.ExpiresAt);
                LedeText.Text = $"الاشتراك خلص يوم {ArabicDate(info.ExpiresAt)}. هيرجع يشتغل زي الأول بمجرد ما تجدده.";
            }

            var serial = _license.CloudSummary?.Serial ?? await _license.StoredSerialAsync();
            DetailSerial.Text = string.IsNullOrWhiteSpace(serial) ? "—" : serial;
            DetailMachine.Text = _license.MachineId;
        }
        catch (Exception ex)
        {
            // التفاصيل للدعم بس: فشلها مايمنعش العميل من التجديد.
            Swallow.Note(ex, "LicenseLockWindow.LoadDetails");
            DetailExpiry.Text = "—";
            DetailSerial.Text = "—";
            DetailMachine.Text = _license.MachineId;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        RootGrid.BeginAnimation(OpacityProperty, fade);
        SerialBox.Focus();
    }

    // ===== منع القفل من إنه يتفك =====
    // Esc: بيتبلع. Alt+F4: بيوصل كـSystem key، وبيتبلع برضه.
    // وأي محاولة تقفل النافذة (زر، أمر، أو رسالة من ويندوز) بتتلغي طالما التفعيل مانجحش.
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Esc و F4 (لوحدها أو مع Alt) و Ctrl+W و Ctrl+Q — كلهم بيتبلعوا.
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        if (e.Key is Key.Escape or Key.F4 || (e.Key == Key.System && e.SystemKey == Key.F4)
            || (ctrl && e.Key is Key.W or Key.Q))
        {
            e.Handled = true;
        }
    }

    /// <summary>وضع اللقطات بس: بيسمح بإغلاق الشاشة بعد التصوير من غير تفعيل.</summary>
    internal void AllowCloseForCapture() => _allowClose = true;

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose) e.Cancel = true;
    }

    // ===== الفعل الواحد =====
    private async void OnActivateClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;

        var serial = SerialBox.Text.Trim();
        if (serial.Length == 0)
        {
            ShowError("اكتب السيريال الأول.");
            SerialBox.Focus();
            return;
        }

        SetBusy(true);
        try
        {
            var result = await _license.ActivateSerialAsync(serial);
            if (result.IsSuccess)
            {
                Unlock();
                return;
            }

            ShowError(result.Error.Message is { Length: > 0 } message
                ? message
                : "السيريال مش مظبوط. راجعه وجرب تاني، أو كلمنا على واتساب.");
        }
        catch (Exception ex)
        {
            Swallow.Note(ex, "LicenseLockWindow.Activate");
            ShowError("مش قادر أتحقق من السيريال دلوقتي. اتأكد إن الجهاز على النت، أو كلمنا على واتساب.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void Unlock()
    {
        _allowClose = true;
        Unlocked?.Invoke(this, EventArgs.Empty);
        Close();
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ActivateButton.IsEnabled = !busy;
        SerialBox.IsEnabled = !busy;
        BusyText.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy) ErrorText.Visibility = Visibility.Collapsed;
    }

    // ===== التواصل =====
    /// <summary>واتساب ورسالة فيها البصمة جاهزة — العميل مش بيكتب حاجة، بيدوس ويبعت.</summary>
    private void OnWhatsAppClick(object sender, RoutedEventArgs e)
    {
        var text = $"علام تكستايل — محتاج سيريال. بصمة الجهاز: {_license.MachineId}";
        OpenLink($"{ContactWhatsApp}?text={Uri.EscapeDataString(text)}", "LicenseLockWindow.WhatsApp");
    }

    /// <summary>نسخ البصمة كنص كامل — نفس النص الظاهر بالحرف، من غير أي قص.</summary>
    private void OnCopyMachineClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_license.MachineId);
            CopyMachineButton.Content = "اتنسخت";
            var restore = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            restore.Tick += (_, _) =>
            {
                restore.Stop();
                CopyMachineButton.Content = "انسخ البصمة";
            };
            restore.Start();
        }
        catch (Exception ex)
        {
            // الحافظة ممكن تكون مشغولة ببرنامج تاني: البصمة ظاهرة على الشاشة وممكن تختارها بإيدك.
            Swallow.Note(ex, "LicenseLockWindow.CopyMachine");
            ShowError("مقدرتش أنسخ. البصمة مكتوبة فوق، تقدر تحددها وتنسخها.");
        }
    }

    private void OnEmailClick(object sender, RoutedEventArgs e) => OpenLink($"mailto:{ContactEmail}", "LicenseLockWindow.Email");

    private static void OpenLink(string url, string context)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            // مفيش متصفح أو بريد متظبط على الجهاز: الرقم والبريد مكتوبين على الشاشة برضه.
            Swallow.Note(ex, context);
        }
    }

    // ===== التفاصيل =====
    private void OnToggleDetailsClick(object sender, RoutedEventArgs e)
    {
        var show = DetailsPanel.Visibility != Visibility.Visible;
        DetailsPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        DetailsToggle.Content = show ? "تفاصيل الاشتراك والجهاز  ⌃" : "تفاصيل الاشتراك والجهاز  ⌄";
    }

    /// <summary>كود أوفلاين: نفس شاشة التفعيل الموجودة، وبتتقفل لما ترجع للشاشة دي.</summary>
    private void OnOfflineClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var window = AllamErp.Wpf.Services.ScopedWindow.Open<ActivationWindow>(_scopes);
            window.Owner = this;
            window.ShowDialog();
            _ = ReloadAfterOfflineAsync();
        }
        catch (Exception ex)
        {
            Swallow.Note(ex, "LicenseLockWindow.Offline");
            ShowError("مش قادر أفتح شاشة الكود الأوفلاين. كلمنا على واتساب.");
        }
    }

    private async Task ReloadAfterOfflineAsync()
    {
        try
        {
            var info = await _license.GetStoredLicenseAsync();
            if (info is not null && !info.IsExpired(DateTime.UtcNow) && !_license.IsReadOnly) Unlock();
        }
        catch (Exception ex)
        {
            Swallow.Note(ex, "LicenseLockWindow.ReloadAfterOffline");
        }
    }

    /// <summary>نسخة احتياطية: ملف قاعدة البيانات كوبي في مكان يختاره المستخدم.</summary>
    private async void OnBackupClick(object sender, RoutedEventArgs e)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var source = db.Database.GetDbConnection().DataSource;
            if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
            {
                ShowError("مش لاقي ملف قاعدة البيانات على الجهاز ده.");
                return;
            }

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "نسخة احتياطية من البيانات",
                FileName = $"allam-erp-{DateTime.Now:yyyy-MM-dd-HHmm}.bak",
                Filter = "نسخة احتياطية (*.bak)|*.bak",
                DefaultExt = ".bak",
            };

            if (dialog.ShowDialog(this) != true) return;

            var target = dialog.FileName;
            await Task.Run(() => File.Copy(source, target, overwrite: true));
            ShowError($"اتعملت نسخة في: {target}");
        }
        catch (Exception ex)
        {
            Swallow.Note(ex, "LicenseLockWindow.Backup");
            ShowError("مقدرتش أعمل النسخة الاحتياطية. قفل البرامج التانية وجرب تاني.");
        }
    }
}
