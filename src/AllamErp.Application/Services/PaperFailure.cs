using System.Globalization;

namespace AllamErp.Application.Services;

/// <summary>
/// تشخيص فشل تجهيز الورق: بيحوّل الاستثناء لسبب مفهوم للمستخدم، وبيسجّل الاستثناء الحقيقي
/// (النوع + الرسالة + أول ٣ سطور من الـstack) عشان المشكلة تتحل من أول مرة.
/// من غير كده المستخدم بيشوف «تعذر تجهيز الورق» والمرجع لوحده، ومحدش يعرف السبب — لا هو ولا الدعم.
/// </summary>
public static class PaperFailure
{
    /// <summary>السبب بعربي مفهوم — واحد من تلاتة، مش «خطأ غير متوقع».</summary>
    public static string Cause(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var type = exception.GetType().FullName ?? exception.GetType().Name;
        var text = type + " | " + exception.Message + " | " + (exception.InnerException?.Message ?? string.Empty);

        // QuestPDF بيرمي DocumentLayoutException لما المحتوى مش داخل الصفحة (عرض أعمدة أكبر من المتاح،
        // أو عنصر مش قابل للتقسيم في مساحة صغيرة).
        if (text.Contains("QuestPDF", StringComparison.OrdinalIgnoreCase)
            || text.Contains("layout", StringComparison.OrdinalIgnoreCase)
            || text.Contains("width", StringComparison.OrdinalIgnoreCase)
            || text.Contains("infinite", StringComparison.OrdinalIgnoreCase))
            return "الجدول أوسع من الصفحة المتاحة";

        if (exception is NullReferenceException or InvalidOperationException or KeyNotFoundException
            || text.Contains("sequence contains no elements", StringComparison.OrdinalIgnoreCase)
            || text.Contains("not found", StringComparison.OrdinalIgnoreCase))
            return "القالب أو البيانات ناقصة";

        return "حصل خطأ غير متوقع أثناء تجهيز الورق";
    }

    /// <summary>اللي بيتكتب في السجل: النوع والرسالة وأول ٣ سطور من الـstack.</summary>
    public static string LogText(Exception exception, string? context = null)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var frames = (exception.StackTrace ?? string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Take(3);

        var stack = string.Join(" ← ", frames);
        var inner = exception.InnerException is { } i ? $" | inner: {i.GetType().Name}: {i.Message}" : string.Empty;

        return string.Create(CultureInfo.InvariantCulture,
            $"paper-failed {context ?? "—"} | {exception.GetType().FullName}: {exception.Message}{inner} | stack: {(stack.Length == 0 ? "—" : stack)}");
    }

    /// <summary>رسالة المستخدم: السبب + اللي يعمله + المرجع، والتفاصيل في السجل بس.</summary>
    public static FriendlyError Describe(Exception exception, string? context = null, DateTime? at = null)
    {
        var cause = Cause(exception);
        var reference = FriendlyErrors.NewReference(at);

        var action = cause switch
        {
            "الجدول أوسع من الصفحة المتاحة" => "قلّل عرض الأعمدة في القالب أو صغّر الخط وجرّب تاني",
            "القالب أو البيانات ناقصة" => "افتح السجل واتأكد إن بياناته كاملة، واعمل تحديث وجرّب تاني",
            _ => "جرّب تاني، ولو اتكررت ابعت رقم المرجع للدعم مع اسم المستند"
        };

        return new FriendlyError(cause, action, reference, LogText(exception, context));
    }
}
