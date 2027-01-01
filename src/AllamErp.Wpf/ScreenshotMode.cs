using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf;

/// <summary>
/// وضع لقطات الشاشات: بيفتح شاشات الأسعار والترخيص و«في مشكلة» من غير قاعدة بيانات
/// ومن غير تسجيل دخول، وبيحوّل كل واحدة لصورة PNG. بيتشغّل من GitHub Actions على ويندوز
/// (dotnet run -- --screenshots <folder>) عشان نراجع الشكل قبل التسليم.
/// </summary>
public static class ScreenshotMode
{
    /// <summary>مزوّد نطاقات فاضي لوضع اللقطات: النافذة بتاخده بالحقن ومش بتستخدمه في العرض.</summary>
    private static readonly Microsoft.Extensions.DependencyInjection.IServiceScopeFactory PreviewScopes =
        new Microsoft.Extensions.DependencyInjection.ServiceCollection().BuildServiceProvider()
            .GetRequiredService<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>();

    public static bool TryRun(string[] args)
    {
        var at = Array.IndexOf(args, "--screenshots");
        if (at < 0) return false;

        var folder = at + 1 < args.Length ? args[at + 1] : "screenshots";
        Directory.CreateDirectory(folder);

        var license = new StubLicense();

        Capture(new PricingWindow(new PricingViewModel()), Path.Combine(folder, "pricing.png"));
        // وضع اللقطات مابيفتحش نوافذ فرعية (أسعار/دعم)، فالمزوّد فاضي مش محتاج حاجة.
        Capture(new ActivationWindow(new ActivationViewModel(license), PreviewScopes),
            Path.Combine(folder, "activation.png"));
        Capture(new SupportWindow(new SupportViewModel(license, new StubScopes())), Path.Combine(folder, "support.png"));

        // ديالوج التأكيد بالحالة الخطر (حذف) — أهم ديالوج في البرنامج، وشكله هو اللي
        // بيتقال عليه «الزراير بتدخل في بعض». الارتفاع SizeToContent، فبنقيسه.
        var confirm = new ConfirmDialog { Title = "متأكد من حذف صنف؟" };
        confirm.TitleText.Text = "متأكد من حذف صنف؟";
        confirm.BodyText.Text = "«شيفون 120» هيتشال من القايمة. العملية دي مش بترجع بعد التأكيد.";
        confirm.ConfirmButton.Content = "احذف";
        confirm.CancelButton.IsDefault = true;
        CaptureAutoHeight(confirm, Path.Combine(folder, "confirm-delete.png"));

        // شاشة كود الاسترجاع — أول حاجة العميل يشوفها بعد التثبيت، وبتظهر في فيديو البيع.
        Capture(new RecoveryCodeWindow("7K2M-9QXF-4BTR-8WLD", previewOnly: true),
            Path.Combine(folder, "recovery-code.png"));

        return true;
    }

    /// <summary>
    /// نافذة ارتفاعها SizeToContent: بنقيس المحتوى بعرضها الثابت ونرسم بالارتفاع الطبيعي،
    /// لأن Capture بياخد window.Height اللي بيكون NaN في الحالة دي.
    /// </summary>
    private static void CaptureAutoHeight(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        window.Content = null;

        var host = new System.Windows.Controls.Border
        {
            Background = window.Background,
            DataContext = window.DataContext,
            FlowDirection = FlowDirection.RightToLeft,
            Width = window.Width,
            Child = content
        };

        // عرض غير محدود (NaN) معناه إن النافذة بتحدد عرضها من محتواها: بنقيسه الأول.
        var width = window.Width;
        host.Measure(new Size(double.IsNaN(width) ? double.PositiveInfinity : width, double.PositiveInfinity));
        if (double.IsNaN(width))
        {
            width = System.Math.Ceiling(host.DesiredSize.Width);
            host.Width = width;
            host.Measure(new Size(width, double.PositiveInfinity));
        }

        var height = System.Math.Ceiling(host.DesiredSize.Height);
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();

        var bmp = new RenderTargetBitmap((int)System.Math.Ceiling(width), (int)height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(host);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void Capture(Window window, string path)
    {
        // نافذة SizeToContent=Height بترجع window.Height = NaN، وMeasure بـNaN بيرمي
        // "UIElement.Measure(availableSize) cannot be called with NaN size." — وضع اللقطات
        // كان بيقع على شاشة التفعيل قبل أي صورة. بنقيس الارتفاع بدل ما نفترضه.
        if (double.IsNaN(window.Width) || double.IsNaN(window.Height))
        {
            CaptureAutoHeight(window, path);
            return;
        }

        var content = (FrameworkElement)window.Content;
        window.Content = null;

        var host = new System.Windows.Controls.Border
        {
            Background = window.Background,
            DataContext = window.DataContext,
            FlowDirection = FlowDirection.RightToLeft,
            Width = window.Width,
            Height = window.Height,
            Child = content
        };

        host.Measure(new Size(window.Width, window.Height));
        host.Arrange(new Rect(0, 0, window.Width, window.Height));
        host.UpdateLayout();

        var bmp = new RenderTargetBitmap((int)window.Width, (int)window.Height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(host);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    /// <summary>ترخيص وهمي للتجربة — الشاشات بتحتاج حالة تعرضها بس.</summary>
    private sealed class StubLicense : ILicenseService
    {
        public string MachineId => "A3F9-2C71-8B04-D5E6";

        public bool IsReadOnly => false;

        public string? ReadOnlyReason => null;

        public string? ExpiryWarning => null;

        public int? TrialDaysLeft => null;

        public string? TrialNotice => null;

        public Task<Result<LicenseInfo>> ValidateFileAsync(string filePath, CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Failure<LicenseInfo>(new Error("stub", "وضع لقطات الشاشات")));

        public Task<LicenseInfo?> GetStoredLicenseAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<LicenseInfo?>(new LicenseInfo(
                "TRIAL", "تجربة", MachineId,
                DateTime.UtcNow, DateTime.UtcNow.AddDays(9), "core"));

        public Task<Result> ImportAsync(string filePath, CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Success());

        public Task<string?> StoredSerialAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<Result<LicenseInfo>> ActivateAsync(string code, CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Failure<LicenseInfo>(new Error("stub", "وضع لقطات الشاشات")));

        public Task<Result<LicenseInfo>> ActivateSerialAsync(string serial, CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Failure<LicenseInfo>(new Error("stub", "وضع لقطات الشاشات")));

        public Task<Result> RefreshCloudAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Success());

        public CloudLicenseSummary? CloudSummary => null;
    }

    private sealed class StubScopes : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => throw new NotSupportedException("وضع لقطات الشاشات");
    }
}
