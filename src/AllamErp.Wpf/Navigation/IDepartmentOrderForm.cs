using AllamErp.Shared;

namespace AllamErp.Wpf.Navigation;

/// <summary>
/// عقد فورم أمر القسم. شاشة الأوامر الموحّدة بتعرض القسم كبارامتر وبتنادي على الفورم
/// اللي القسم بيسجّله، فمفيش فورم أمر متكرر لكل قسم. الفورم بيعرف يفتح جديد أو يعدّل أمر،
/// وبيرجّع رقم الأمر اللي اتحفظ في <see cref="Saved"/>.
/// </summary>
public interface IDepartmentOrderForm
{
    /// <summary>مفتاح القسم (<see cref="AllamErp.Domain.Entities.Departments"/>) — الشاشة الموحّدة بتقارن بيه.</summary>
    string Department { get; }

    /// <summary>اسم القسم بالعربي للعرض.</summary>
    string DepartmentTitle { get; }

    /// <summary>عنوان الفورم الحالي (جديد / تعديل أمر رقم …).</summary>
    string FormTitle { get; }

    /// <summary>الفورم مفتوح دلوقتي؟</summary>
    bool IsOpen { get; }

    /// <summary>فتح الفورم على أمر جديد بقيم القسم الافتراضية.</summary>
    Task OpenNewAsync();

    /// <summary>فتح الفورم على أمر محفوظ لتعديله. بيرجّع false لو الأمر مش تابع للقسم.</summary>
    Task<bool> OpenExistingAsync(int orderId);

    /// <summary>إلغاء الفورم من غير حفظ.</summary>
    void Close();

    /// <summary>حفظ الأمر. بيرجّع رقم الأمر اللي اتحفظ، أو خطأ بالعربي.</summary>
    Task<Result<int>> SaveAsync();

    /// <summary>اتحفظ أمر — الحدث بياخد رقمه.</summary>
    event EventHandler<int>? Saved;

    /// <summary>الفورم اتقفل (حفظ أو إلغاء).</summary>
    event EventHandler? Closed;
}

/// <summary>
/// أوراق القسم المطبوعة لأمر واحد. الفورم اللي بيطبّع بيقول هنا، والشاشة الموحّدة
/// بتعرض الزر من غير ما تعرف نوع القسم.
/// </summary>
public interface IDepartmentOrderPrintouts
{
    /// <summary>طباعة/حفظ ورقة القسم للأمر — بترجّع مسار الملف أو رسالة خطأ بالعربي.</summary>
    Task<Result<string>> PrintOrderSheetAsync(int orderId);
}
