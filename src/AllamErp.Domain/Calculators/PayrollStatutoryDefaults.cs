namespace AllamErp.Domain.Calculators;

/// <summary>
/// الافتراضي القانوني لضريبة كسب العمل والتأمينات — مش رقم ثابت في الحساب: بيتكتب في الإعدادات
/// مرة واحدة (زرار «افتراضي القانون» في شاشة المسير)، وبعد كده أي نسبة أو شريحة بتتعدل من الشاشة،
/// والمسير بيمشي على اللي في الإعدادات مش على اللي مكتوب هنا.
/// المصدر: قانون الضريبة على الدخل ٩١ لسنة ٢٠٠٥ بتعديل القانون ٧ لسنة ٢٠٢٤ — المادة ٨ (الأسعار)
/// والمادة ١٣/١ (الإعفاء الشخصي ٢٠٠٠٠ جنيه سنويًا)، الجريدة الرسمية العدد ٧ مكرر (أ) ٢١ فبراير ٢٠٢٤،
/// والمنشور على موقع مصلحة الضرائب المصرية:
/// https://www.eta.gov.eg/sites/default/files/2024-03/law_no.7-2024.pdf
/// </summary>
public static class PayrollStatutoryDefaults
{
    /// <summary>الإعفاء الشخصي السنوي (م. ١٣/١).</summary>
    public const decimal AnnualExemption = 20000m;

    /// <summary>حصة العامل في التأمينات الاجتماعية (قانون ١٤٨ لسنة ٢٠١٩) — قابلة للتعديل من الشاشة.</summary>
    public const decimal EmployeeInsurancePct = 11m;

    /// <summary>حصة المنشأة في التأمينات الاجتماعية — قابلة للتعديل من الشاشة.</summary>
    public const decimal EmployerInsurancePct = 18.75m;

    /// <summary>الشرائح السنوية على صافي الدخل بعد الإعفاء (م. ٨) — من/إلى بالجنيه والنسبة.</summary>
    public static IReadOnlyList<PayrollIncomeTaxBracket> Brackets { get; } = new[]
    {
        new PayrollIncomeTaxBracket(0m, 40000m, 0m),
        new PayrollIncomeTaxBracket(40000m, 55000m, 10m),
        new PayrollIncomeTaxBracket(55000m, 70000m, 15m),
        new PayrollIncomeTaxBracket(70000m, 200000m, 20m),
        new PayrollIncomeTaxBracket(200000m, 400000m, 22.5m),
        new PayrollIncomeTaxBracket(400000m, 1200000m, 25m),
        new PayrollIncomeTaxBracket(1200000m, null, 27.5m)
    };

    /// <summary>الشرائح بصيغة إعداد الرواتب «حد أعلى:نسبة» — آخر شريحة «0» معناها بلا حد.</summary>
    public const string BracketsSpec = "40000:0,55000:10,70000:15,200000:20,400000:22.5,1200000:25,0:27.5";

    /// <summary>السطر اللي بيتعرض على الشاشة جنب الزرار — المرجع اللي محمد يقدر يتأكد منه.</summary>
    public const string SourceNote =
        "قانون ٩١ لسنة ٢٠٠٥ بتعديل القانون ٧ لسنة ٢٠٢٤ (م. ٨ و١٣): إعفاء شخصي ٢٠٠٠٠ ج/سنة، " +
        "وأول ٤٠٠٠٠ ج معفاة، وبعدها ١٠٪ · ١٥٪ · ٢٠٪ · ٢٢٫٥٪ · ٢٥٪ · ٢٧٫٥٪ فوق ١٫٢ مليون، " +
        "وتأمينات ١١٪ عامل و١٨٫٧٥٪ منشأة. أي رقم هنا يتعدل من الشاشة.";
}
