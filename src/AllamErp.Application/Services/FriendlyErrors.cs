using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// رسالة خطأ عربية واحدة مفهومة + «إيه اللي تعمله» + رقم مرجعي للدعم (بند ١٩٧).
/// التفاصيل التقنية بتتسجل في السجل بس، والمستخدم بيشوف جملة واحدة قابلة للتنفيذ.
/// </summary>
public sealed record FriendlyError(string Message, string Action, string Reference, string Technical)
{
    /// <summary>
    /// قاعدة عمل («اكتب الأمتار»، «الكمية لازم تكون أكبر من صفر») مش عطل برمجي: مفيش سطر في
    /// السجل يتبعت للدعم، ورقم المرجع في النص كان بيخلّي المستخدم يفتكره انهيار ويبعت رقم.
    /// الرقم بيتولّد ويتسجل زي أي خطأ، بس مابيتعرضش.
    /// </summary>
    public bool IsBusinessRule { get; init; }

    public string Display => IsBusinessRule
        ? $"{Message} — {Action}"
        : $"{Message} — {Action} (رقم مرجعي {Reference})";
}

/// <summary>
/// تحويل أي استثناء لرسالة عربية قابلة للتنفيذ. الأرقام المرجعية بتتولّد من وقت الخطأ،
/// فالمستخدم لما يقول «REF-20261223-071500-4F2A» الدعم يلاقي نفس السطر في السجل.
/// </summary>
public static class FriendlyErrors
{
    /// <summary>الاستعلام اللي عدّى الحد الأقصى (بند ٨٦) — رسالته مفهومة مش «timeout».</summary>
    public sealed class QueryTooSlowException : Exception
    {
        public QueryTooSlowException(TimeSpan limit)
            : base($"الاستعلام أخد أكتر من {(limit.TotalSeconds).ToString("N0", CultureInfo.InvariantCulture)} ثانية واتقطع")
        {
            Limit = limit;
        }

        public TimeSpan Limit { get; }
    }

    public static string NewReference(DateTime? at = null) =>
        $"REF-{(at ?? DateTime.Now):yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..24].ToUpperInvariant();

    public static FriendlyError Describe(Exception exception, string? screen = null, DateTime? at = null)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var reference = NewReference(at);
        var technical = $"{screen ?? "—"} | {exception.GetType().Name}: {exception.Message}"
                        + (exception.InnerException is null ? string.Empty : $" | {exception.InnerException.Message}");

        // تعارض تعديل: حد عدّل السجل قبلك (بند ٦٠ في القسم ٣، وبيتعامل معاه هنا كرسالة موحّدة).
        if (exception is DbUpdateConcurrencyException)
        {
            return new FriendlyError("حد عدّل السجل ده قبلك", "اضغط «إعادة تحميل» وشوف آخر نسخة قبل ما تحفظ تاني",
                reference, technical);
        }

        // الجلسة اتقفلت أو الشاشة مقفولة: دي مش حاجة غير متوقعة، ولازم المستخدم يشوف
        // «ادخل تاني / فك القفل» بدل «حصل خطأ» — وإلا يفتكر البرنامج باظ.
        if (exception is AllamErp.Application.Security.SessionBlockedException session)
        {
            return new FriendlyError(session.Message,
                "فك القفل أو ادخل تاني، وبعدها اضغط حفظ تاني — اللي في الشاشة لسه مكانه",
                reference, technical) { IsBusinessRule = true };
        }

        // الترخيص مش ساري: رسالة البوابة نفسها عربية وجاهزة، ومحتاجة خطوة واحدة واضحة.
        if (exception is AllamErp.Application.Abstractions.LicenseWriteBlockedException blocked)
        {
            return new FriendlyError(blocked.Message,
                "وصّل النت وافتح البرنامج مرة واحدة، أو كلّم المالك على 01012379950", reference, technical);
        }

        if (exception is QueryTooSlowException slow)
        {
            return new FriendlyError($"الفلتر واسع جدًا والاستعلام أخد أكتر من {(slow.Limit.TotalSeconds).ToString("N0", CultureInfo.InvariantCulture)} ثانية",
                "ضيّق الفترة أو اختار عميل أو صنف معيّن وجرّب تاني", reference, technical);
        }

        if (exception is TimeoutException)
        {
            return new FriendlyError("الطلب أخد وقت أطول من المسموح", "جرّب تاني، ولو اتكرر ضيّق الفلتر أو الفترة",
                reference, technical);
        }

        if (exception is UnauthorizedAccessException)
        {
            return new FriendlyError("البرنامج مش قادر يفتح الملف أو المجلد", "اقفل الملف لو مفتوح في برنامج تاني، أو غيّر مسار المجلد من الإعدادات",
                reference, technical);
        }

        if (exception is IOException io && Mentions(io, "locked", "used by another process", "مستخدم"))
        {
            return new FriendlyError("الملف مفتوح في برنامج تاني", "اقفل الملف أو البرنامج اللي فاتحه وجرّب تاني",
                reference, technical);
        }

        if (exception is IOException)
        {
            return new FriendlyError("مشكلة في القرص أو الملف", "اتأكد إن مساحة القرص كافية وإن المجلد موجود وجرّب تاني",
                reference, technical);
        }

        if (Mentions(exception, "database is locked", "database is busy", "database table is locked"))
        {
            return new FriendlyError("قاعدة البيانات مشغولة بعملية تانية", "استنى ثانية وجرّب تاني — الحفظ التاني مش هيضيع",
                reference, technical);
        }

        if (exception is DbUpdateException update && Mentions(update, "UNIQUE", "duplicate", "مكرر"))
        {
            return new FriendlyError("البيانات دي موجودة بالفعل", "غيّر الكود أو الاسم المستخدم وجرّب تاني",
                reference, technical);
        }

        if (exception is DbUpdateException)
        {
            return new FriendlyError("الحفظ اترفض من قاعدة البيانات", "راجع البيانات الناقصة أو المكررة، ولو مش واضح ابعت رقم مرجعي للدعم",
                reference, technical);
        }

        if (exception is InvalidOperationException invalid && Mentions(invalid, "sequence contains no elements", "no elements"))
        {
            return new FriendlyError("مفيش بيانات مطابقة للاختيار ده", "اختار سجل موجود من القائمة وجرّب تاني",
                reference, technical);
        }

        // قاعدة عمل من طبقة الـDomain (زي «طول القماش بالمتر لازم يكون أكبر من صفر»): الرسالة
        // عربية وجاهزة للمستخدم، وكانت بتقع في «حصل خطأ غير متوقع» برقم مرجعي كأنها عطل برمجي.
        // شاشة أمر السبليميشن كانت بتفتح على البانر ده كل مرة (REF-20270101-061643-368E).
        if (exception is AllamErp.Domain.Common.DomainException domain)
        {
            return new FriendlyError(domain.Message, "ظبط القيمة اللي الرسالة بتقول عليها وجرّب تاني",
                reference, technical) { IsBusinessRule = true };
        }

        if (exception is OperationCanceledException)
        {
            return new FriendlyError("العملية اتلغت", "تقدر تبدأها تاني من نفس الشاشة", reference, technical);
        }

        return new FriendlyError("حصل خطأ غير متوقع", "جرّب العملية تاني، ولو اتكررت ابعت رقم مرجعي للدعم",
            reference, technical);
    }

    /// <summary>رسالة قصيرة جاهزة للعرض في بانر الشاشة.</summary>
    public static string Message(Exception exception, string? screen = null) => Describe(exception, screen).Display;

    private static bool Mentions(Exception exception, params string[] needles)
    {
        var text = exception.Message + " " + (exception.InnerException?.Message ?? string.Empty);
        return needles.Any(needle => text.Contains(needle, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>نص الرسالة مع الرقم المرجعي — بيتكتب في السجل عشان الدعم يربط الشكوى بالخطأ.</summary>
    public static string LogLine(FriendlyError error, string? userName) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{error.Reference} | {userName ?? "—"} | {error.Technical}");
}


/// <summary>
/// بديل <c>catch { }</c> الفاضي: الفشل غير الحرج بيتسجل بدل ما يختفي.
/// </summary>
public static class Swallow
{
    /// <summary>
    /// الوجهة الحقيقية (Serilog) بتتحقن وقت التشغيل. من غيرها بنكتب في <see cref="System.Diagnostics.Trace"/>
    /// عشان الفشل يفضل ظاهر في Release كمان.
    /// </summary>
    public static Action<Exception, string>? Sink { get; set; }

    public static void Note(Exception ex, string context)
    {
        try
        {
            var sink = Sink;
            if (sink is not null)
            {
                sink(ex, context);
                return;
            }

            System.Diagnostics.Trace.TraceWarning($"Swallow[{context}]: {ex.GetType().Name}: {ex.Message}");
        }
        catch (Exception loggingFailure)
        {
            // التسجيل نفسه مش حرج — بس لازم يبان إنه فشل، مش catch فاضي.
            System.Diagnostics.Trace.TraceWarning($"Swallow: تسجيل الفشل نفسه فشل: {loggingFailure.Message}");
        }
    }
}
