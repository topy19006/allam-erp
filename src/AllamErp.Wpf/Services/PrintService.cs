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

    public PrintService(SettingsService settings, AdminSettingsService admin, IAppDbContext db)
    {
        _settings = settings;
        _admin = admin;
        _db = db;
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

    private async Task<CompanyHeader> HeaderAsync(CancellationToken cancellationToken)
    {
        return new CompanyHeader(
            await _settings.GetAsync(SettingKeys.CompanyName, cancellationToken) ?? "علام تكستايل",
            await _settings.GetAsync(SettingKeys.CompanyAddress, cancellationToken) ?? string.Empty,
            await _settings.GetAsync(SettingKeys.CompanyTaxNo, cancellationToken),
            await _settings.GetAsync(SettingKeys.CompanyPhone, cancellationToken));
    }

    /// <summary>سند قبض أو صرف بطباعة وتوقيعات من قالب المستند.</summary>
    public async Task<Result<string>> PrintVoucherAsync(Voucher voucher, string cashBoxName, string partyName,
        CancellationToken cancellationToken = default)
    {
        var header = await HeaderAsync(cancellationToken);
        var template = (await _admin.TemplatesAsync(cancellationToken))
            .FirstOrDefault(t => t.DocType == "voucher");

        var title = CashBoxService.VoucherTitle(voucher.VoucherType);
        var model = new VoucherPrintModel(header, title, voucher.VoucherNumber, voucher.VoucherDate, partyName,
            voucher.Amount, voucher.PaymentMethod, cashBoxName, voucher.Notes,
            template?.ShowSignatures == false ? null : template?.Signature1,
            template?.ShowSignatures == false ? null : template?.Signature2,
            template?.ShowSignatures == false ? null : template?.Signature3);

        var path = Path.Combine(PrintFolder, $"{title}-{voucher.VoucherNumber}.pdf");
        try
        {
            AdminPdfDocuments.Voucher(model).GeneratePdf(path);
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
