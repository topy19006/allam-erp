namespace AllamErp.Wpf.Services;

/// <summary>
/// رقم إصدار البرنامج من الأسمبلي نفسه — مش رقم مكتوب بالإيد في XAML ولا في VM.
///
/// كان في كل نافذة رقم مكتوب (زي «الإصدار 5.0»)، وأول ما الرقم في <c>Directory.Build.props</c>
/// بيتغيّر الشاشة بتفضل بتقول القديم. المصدر هنا واحد، وكل الشاشات بتقرا منه.
/// </summary>
public static class AppVersion
{
    /// <summary>الرقم من غير بادئة: «2.0.1».</summary>
    public static string Number { get; } = Read();

    /// <summary>نص جاهز للعرض: «الإصدار 2.0.1».</summary>
    public static string Label => "الإصدار " + Number;

    private static string Read()
    {
        // نسخة البرنامج نفسه (AllamErp.dll) — مش الأداة اللي شغّلته (زي أداة اللقطات).
        var assembly = typeof(AppVersion).Assembly;
        var info = assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(info))
        {
            // +<commit> في آخر الـInformationalVersion مش جزء من الرقم اللي بيتعرض.
            var plus = info.IndexOf('+');
            if (plus > 0) info = info[..plus];
            if (!string.IsNullOrWhiteSpace(info)) return info;
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }
}
