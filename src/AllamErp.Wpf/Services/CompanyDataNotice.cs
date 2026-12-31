using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Wpf.Views;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.Services;

/// <summary>
/// تنبيه بيانات الشركة قبل الطباعة: فاتورة ضريبية من غير بطاقة ضريبية أو سجل تجاري
/// بترجع من العميل، والورقة بتتسلّم بإيده. التنبيه بيظهر <b>مرة واحدة في الجلسة</b>
/// ومش بيمنع الطباعة — فيه زرار «اطبع على أي حال»، وبيقول فين تتصلح.
/// </summary>
public static class CompanyDataNotice
{
    private static bool _shownThisSession;

    /// <summary>بيرجع false بس لو المستخدم اختار يرجع ويصلّح البيانات الأول.</summary>
    public static async Task<bool> AllowPrintAsync(Window? owner, IAppDbContext db)
    {
        // البيانات بتتقرا في كل طباعة — مش مرة واحدة. يعني لو محمد دخل الأرقام وحفظها،
        // التنبيه بيختفي في نفس الجلسة فورًا؛ والفلاج بيمنع تكرار الديالوج بس مش بيتخطى الفحص.
        var taxNo = await db.AppSettings.AsNoTracking()
            .Where(setting => setting.Key == SettingKeys.CompanyTaxNo)
            .Select(setting => setting.Value).FirstOrDefaultAsync();
        var commercialRegNo = await db.AppSettings.AsNoTracking()
            .Where(setting => setting.Key == SettingKeys.CompanyCommercialRegNo)
            .Select(setting => setting.Value).FirstOrDefaultAsync();

        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(taxNo)) missing.Add("البطاقة الضريبية");
        if (string.IsNullOrWhiteSpace(commercialRegNo)) missing.Add("السجل التجاري");

        // البيانات اتكملت: التنبيه بيتشال فورًا، ولو نقصت تاني في نفس الجلسة يرجع يظهر مرة واحدة.
        if (missing.Count == 0)
        {
            _shownThisSession = false;
            return true;
        }

        // مرة واحدة في الجلسة: اللي بيطبع ٢٠ فاتورة مش محتاج ٢٠ تحذير.
        if (_shownThisSession) return true;
        _shownThisSession = true;

        var body =
            $"الفاتورة المطبوعة فيها «{string.Join("» و«", missing)}» فاضية. " +
            "البيانات دي إلزامية على الفاتورة الضريبية، والعميل ممكن يرفض الورقة.\n" +
            "صلّحها من: الإعدادات ← بيانات الشركة.\n\n" +
            "عايز تطبع على أي حال؟";

        return await ConfirmDialog.AskAsync(owner, "بيانات الشركة ناقصة", body, "اطبع على أي حال");
    }
}
