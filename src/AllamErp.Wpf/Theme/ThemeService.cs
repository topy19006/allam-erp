using System.Windows;

namespace AllamErp.Wpf.Theme;

/// <summary>Swaps the light and dark token dictionaries at runtime; the screens never change.</summary>
public static class ThemeService
{
    public static bool IsDark { get; private set; }

    public static void Apply(bool dark)
    {
        var application = System.Windows.Application.Current;
        if (application is null) return;

        var source = new Uri(
            $"pack://application:,,,/AllamErp;component/Theme/{(dark ? "TokensDark" : "Tokens")}.xaml",
            UriKind.Absolute);
        var tokens = new ResourceDictionary { Source = source };

        var merged = application.Resources.MergedDictionaries;
        if (merged.Count == 0) merged.Add(tokens);
        else merged[0] = tokens;

        IsDark = dark;
    }

    public static void Toggle() => Apply(!IsDark);
}
