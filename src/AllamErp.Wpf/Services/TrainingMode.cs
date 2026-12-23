using System.Diagnostics;
using System.IO;
using System.Windows;

namespace AllamErp.Wpf.Services;

/// <summary>
/// وضع التدريب (بند ٢٠٠): قاعدة تجريبية منفصلة (allam-demo.db) ببيانات واقعية،
/// والتبديل بينها وبين قاعدة الشغل محمي بكلمة مرور المدير.
/// </summary>
public static class TrainingMode
{
    public static string MarkerPath => Path.Combine(Folder, "training.marker");

    public static string DemoDatabasePath => Path.Combine(Folder, "allam-demo.db");

    private static string Folder
    {
        get
        {
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    /// <summary>البرنامج شغال دلوقتي على قاعدة التدريب؟</summary>
    public static bool IsEnabled => File.Exists(MarkerPath);

    /// <summary>لو وضع التدريب شغال، ده الاتصال اللي البرنامج بيفتح بيه بدل قاعدة الشغل.</summary>
    public static string? ConnectionOverride =>
        IsEnabled ? $"Data Source={DemoDatabasePath}" : null;

    public static void Enable() =>
        File.WriteAllText(MarkerPath, DateTime.Now.ToString("O", System.Globalization.CultureInfo.InvariantCulture));

    public static void Disable()
    {
        if (File.Exists(MarkerPath)) File.Delete(MarkerPath);
    }

    /// <summary>إعادة تشغيل البرنامج عشان يفتح على القاعدة الجديدة.</summary>
    public static void Restart()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe)) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // لو إعادة التشغيل فشلت، المستخدم يقفل ويفتح بنفسه — الوضع اتغير بالفعل
        }

        System.Windows.Application.Current?.Shutdown();
    }

    /// <summary>وصف الحالة للعرض في الشاشة.</summary>
    public static string Describe() => IsEnabled
        ? $"وضع التدريب شغال — البيانات في {DemoDatabasePath} (قاعدة الشغل مش متأثرة)"
        : "وضع الشغل — البيانات الحقيقية";
}
