using System.IO;
using System.Text.Json;

namespace AllamErp.Wpf.Theme;

/// <summary>اختيار المستخدم للوضع: يتبع النظام (الافتراضي)، أو فاتح، أو غامق.</summary>
public enum ThemePreference
{
    System = 0,
    Light = 1,
    Dark = 2
}

/// <summary>
/// مدير الثيم: بيقرا الاختيار المحفوظ، وبيتبع ويندوز لو المستخدم مختارش،
/// وبينادي ThemeService اللي بيبدّل الـResourceDictionary وقت التشغيل.
/// </summary>
public static class ThemeManager
{
    private sealed record Saved(ThemePreference Preference);

    private static bool _initialized;

    /// <summary>الاختيار الحالي. الافتراضي «يتبع النظام» لحد ما المستخدم يختار.</summary>
    public static ThemePreference Preference { get; private set; } = ThemePreference.System;

    /// <summary>الوضع الفعلي المعروض دلوقتي (بعد حل «يتبع النظام»).</summary>
    public static bool IsDark => ThemeService.IsDark;

    private static string Path => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP", "theme.json");

    /// <summary>بتتنادى مرة واحدة عند بدء البرنامج قبل ما أي نافذة تفتح.</summary>
    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        Preference = Load();
        ThemeService.ApplyResources(Resolve(Preference));
    }

    /// <summary>يغيّر الاختيار ويحفظه ويطبّقه في نفس اللحظة.</summary>
    public static void SetPreference(ThemePreference preference)
    {
        Preference = preference;
        Save(preference);
        ThemeService.ApplyResources(Resolve(preference));
    }

    /// <summary>اختيار صريح فاتح/غامق — بيلغي «يتبع النظام» ويحفظ.</summary>
    public static void SetDark(bool dark) =>
        SetPreference(dark ? ThemePreference.Dark : ThemePreference.Light);

    /// <summary>يرجّع الاختيار لـ«يتبع النظام».</summary>
    public static void FollowSystem() => SetPreference(ThemePreference.System);

    /// <summary>حل «يتبع النظام» من إعدادات ويندوز (AppsUseLightTheme).</summary>
    public static bool Resolve(ThemePreference preference) => preference switch
    {
        ThemePreference.Dark => true,
        ThemePreference.Light => false,
        _ => SystemPrefersDark()
    };

    /// <summary>ويندوز بيقول إن وضع التطبيقات غامق. أي فشل = فاتح.</summary>
    public static bool SystemPrefersDark()
    {
        try
        {
            var value = Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1);
            return value is int light && light == 0;
        }
        catch
        {
            return false;
        }
    }

    private static ThemePreference Load()
    {
        try
        {
            if (!File.Exists(Path)) return ThemePreference.System;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(Path));
            if (saved is null) return ThemePreference.System;
            return Enum.IsDefined(saved.Preference) ? saved.Preference : ThemePreference.System;
        }
        catch
        {
            // ملف تالف أو إصدار قديم — نرجع لليتبع النظام
            return ThemePreference.System;
        }
    }

    private static void Save(ThemePreference preference)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(Path, JsonSerializer.Serialize(new Saved(preference)));
        }
        catch
        {
            // الحفظ مش حرج — الاختيار بيفضل شغال في الجلسة الحالية
        }
    }
}
