using System.Windows;

namespace AllamErp.Wpf.Theme;

/// <summary>Swaps the light and dark token dictionaries at runtime; the screens never change.</summary>
public static class ThemeService
{
    public static bool IsDark { get; private set; }

    /// <summary>بيتنادى بعد أي تبديل للوضع الليلي — الشاشات المفتوحة بتسمعه عشان تطابق الهيدر.</summary>
    public static event Action<bool>? Changed;

    /// <summary>
    /// تجاوز الحركة لأغراض الفحص (null = إعدادات ويندوز زي ما هي).
    /// فحص الحركة بيقفلها ويتأكد إن الانتقال بقى تلاشي ١٢٠ms بس.
    /// </summary>
    public static bool? AnimationOverride { get; set; }

    /// <summary>لو المستخدم قافل الأنيميشن في إعدادات ويندوز، بنستخدم مدد صفر.</summary>
    // القرار: تقليل الحركة في ويندوز، أو جهاز بطيء حسب حارس الأداء (أنوية ≤ ٢ أو وسيط إطار > ٢٤ms).
    public static bool AnimationsEnabled => AnimationOverride
        ?? (System.Windows.SystemParameters.ClientAreaAnimation && !PerformanceGuard.SlowDevice);

    /// <summary>بيتنادى مرة عند البدء وكل ما إعدادات ويندوز تتغير.</summary>
    public static void ApplyMotion()
    {
        var application = System.Windows.Application.Current;
        if (application is null) return;

        var name = AnimationsEnabled ? "Motion" : "MotionOff";
        var source = new Uri($"pack://application:,,,/AllamErp;component/Theme/{name}.xaml", UriKind.Absolute);

        var merged = application.Resources.MergedDictionaries;
        for (var i = 0; i < merged.Count; i++)
        {
            var current = merged[i].Source?.OriginalString ?? string.Empty;
            if (!current.Contains("Theme/Motion")) continue;
            if (current.EndsWith(name + ".xaml", StringComparison.OrdinalIgnoreCase)) return;
            merged[i] = new ResourceDictionary { Source = source };
            return;
        }

        merged.Add(new ResourceDictionary { Source = source });
    }

    /// <summary>
    /// الواجهة القديمة: أي حد بينادي Apply(dark) بيتحوّل لاختيار صريح محفوظ عند المدير.
    /// </summary>
    public static void Apply(bool dark) => ThemeManager.SetDark(dark);

    /// <summary>بيبدّل قاموس التوكنز نفسه — بيتنادى من ThemeManager بعد حل «يتبع النظام».</summary>
    internal static void ApplyResources(bool dark)
    {
        var application = System.Windows.Application.Current;
        if (application is null) return;

        var source = new Uri(
            $"pack://application:,,,/AllamErp;component/Theme/{(dark ? "TokensDark" : "Tokens")}.xaml",
            UriKind.Absolute);
        var tokens = new ResourceDictionary { Source = source };

        var merged = application.Resources.MergedDictionaries;
        var replaced = false;
        for (var i = 0; i < merged.Count; i++)
        {
            var current = merged[i].Source?.OriginalString ?? string.Empty;
            if (!current.Contains("Theme/Tokens")) continue;
            merged[i] = tokens;
            replaced = true;
            break;
        }

        if (!replaced) merged.Insert(0, tokens);

        IsDark = dark;
        Changed?.Invoke(dark);
    }

    public static void Toggle() => Apply(!IsDark);
}
