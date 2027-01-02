using System.Diagnostics;
using System.IO;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;

namespace AllamErp.Wpf.Services;

/// <summary>
/// طباعة السندات والملصقات: بيجهز الورقة بقالب المستند (الشعار والتوقيعات) من الإعدادات،
/// وبيحفظها في مجلد الطباعة جوه مستندات المستخدم وبعدها بيفتحها للطابعة.
/// </summary>
public sealed class PrintService
{
    private readonly SettingsService _settings;
    private readonly AdminSettingsService _admin;
    private readonly IAppDbContext _db;
    private readonly AllamErp.Infrastructure.Reporting.Paper.PaperDataService _paper;

    public PrintService(SettingsService settings, AdminSettingsService admin, IAppDbContext db,
        AllamErp.Infrastructure.Reporting.Paper.PaperDataService paper)
    {
        _settings = settings;
        _admin = admin;
        _db = db;
        _paper = paper;
    }

    public static string PrintFolder
    {
        get
        {
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", "prints");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    /// <summary>سند قبض أو صرف بطباعة وتوقيعات من قالب المستند.</summary>
    public async Task<Result<string>> PrintVoucherAsync(Voucher voucher, string cashBoxName, string partyName,
        CancellationToken cancellationToken = default)
    {
        var template = (await _admin.TemplatesAsync(cancellationToken))
            .FirstOrDefault(t => t.DocType == "voucher");

        var title = CashBoxService.VoucherTitle(voucher.VoucherType);

        // سند واحد للورقة الواحدة: نفس المستند اللي بيطلع من مركز الطباعة (PaperCards.Voucher)،
        // مش مستند تاني بشكل تاني لنفس السند. قبل كده السند اللي بيتطبع بعد الحفظ كان
        // ورق مختلف عن اللي بيتطبع من المركز — نفس السند، ورقتين، ومحمد مش هيعرف ليه.
        var paperModel = await _paper.VoucherAsync(voucher.Id, cancellationToken);
        if (paperModel is null)
            return Result.Failure<string>(new Error("print.missing",
                "مفيش سند بالرقم ده — اعمل تحديث واختار تاني"));

        // مفتاح التوقيعات في قالب المستند لسه بيمشي: لو مقفول، الورقة بتطلع من غير توقيعات.
        if (template?.ShowSignatures == false)
            paperModel = paperModel with { Signatures = Array.Empty<AllamErp.Infrastructure.Reporting.Paper.PaperSignature>() };

        var path = Path.Combine(PrintFolder, $"{title}-{voucher.VoucherNumber}.pdf");
        try
        {
            AllamErp.Infrastructure.Reporting.Paper.PaperCards.Voucher(paperModel).GeneratePdf(path);
            return Result.Success(path);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("print.failed", $"تعذر تجهيز الطباعة: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}"));
        }
    }

    public async Task<Result<string>> PrintLabelsAsync(LabelPrintModel model, string kind,
        CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(PrintFolder, $"label-{kind}-{model.Code}.pdf");
        try
        {
            AdminPdfDocuments.Labels(model, kind).GeneratePdf(path);
            return await Task.FromResult(Result.Success(path));
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("print.failed", $"تعذر تجهيز الملصق: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}"));
        }
    }

    public async Task<string> PartyNameAsync(string? partyType, int? partyId, CancellationToken cancellationToken = default)
    {
        if (partyId is not { } id) return "—";
        if (partyType == "supplier")
        {
            return await _db.Suppliers.AsNoTracking().Where(s => s.Id == id).Select(s => s.Name)
                .FirstOrDefaultAsync(cancellationToken) ?? "—";
        }

        return await _db.Customers.AsNoTracking().Where(c => c.Id == id).Select(c => c.Name)
            .FirstOrDefaultAsync(cancellationToken) ?? "—";
    }

    /// <summary>فتح الملف المطبوع في القارئ الافتراضي — أي فشل بيترجع رسالة للمستخدم بدل ما يوقع البرنامج.</summary>
    public static string? Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return null;
        }
        catch (Exception ex)
        {
            return AllamErp.Application.Services.FriendlyErrors.Message(ex);
        }
    }
}
