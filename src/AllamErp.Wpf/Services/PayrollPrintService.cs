using System.Diagnostics;
using System.Globalization;
using System.IO;
using AllamErp.Infrastructure.Reporting.Paper;
using AllamErp.Shared;
using QuestPDF.Fluent;

namespace AllamErp.Wpf.Services;

/// <summary>
/// طباعة كشوف الرواتب: بياخد سطر المسير، يبني الكشف على الورق المعتمد (AllamPaperV2)،
/// ويحفظه PDF في مجلد الطباعة — فردي أو كل المسير في ملف واحد صفحة لكل موظف.
/// </summary>
public sealed class PayrollPrintService
{
    private readonly PaperPayrollData _data;

    public PayrollPrintService(PaperPayrollData data) => _data = data;

    /// <summary>كشف راتب موظف واحد — بيرجع مسار الـPDF.</summary>
    public async Task<Result<string>> SavePayslipAsync(int payrollRunId, int employeeId,
        CancellationToken cancellationToken = default)
    {
        var built = await _data.PayslipAsync(payrollRunId, employeeId, cancellationToken);
        if (built.IsFailure)
            return Result.Failure<string>(built.Error);

        var model = built.Value!;
        var path = Path.Combine(PrintService.PrintFolder,
            $"payslip-{Safe(model.EmployeeCode)}-{Safe(model.Month)}-{Stamp()}.pdf");

        return Generate(() => PaperPayroll.Payslip(model), path);
    }

    /// <summary>كل قسايم المسير في ملف واحد — صفحة لكل موظف.</summary>
    public async Task<Result<string>> SaveRunPayslipsAsync(int payrollRunId,
        IReadOnlyCollection<int>? employeeIds = null, CancellationToken cancellationToken = default)
    {
        var built = await _data.RunPayslipsAsync(payrollRunId, employeeIds, cancellationToken);
        if (built.IsFailure)
            return Result.Failure<string>(built.Error);

        var models = built.Value!;
        if (models.Count == 0)
            return Result.Failure<string>(new Error("payslip.empty", "المسير مفيهوش سطور للطباعة"));

        var path = Path.Combine(PrintService.PrintFolder,
            $"payslips-{Safe(models[0].Month)}-{Stamp()}.pdf");

        return Generate(() => PaperPayroll.PayslipBatch(models), path);
    }

    private static Result<string> Generate(Func<QuestPDF.Infrastructure.IDocument> build, string path)
    {
        try
        {
            build().GeneratePdf(path);
            return Result.Success(path);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("print.failed", $"تعذر تجهيز كشف الراتب: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}"));
        }
    }

    /// <summary>إرسال الملف للطابعة الافتراضية — أي فشل بيرجع رسالة بدل ما يوقع البرنامج.</summary>
    public static string? Print(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { Verb = "print", UseShellExecute = true });
            return null;
        }
        catch (Exception ex)
        {
            return AllamErp.Application.Services.FriendlyErrors.Message(ex);
        }
    }

    private static string Stamp() => DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    private static string Safe(string value)
    {
        var cleaned = new string(value.Select(ch =>
            Path.GetInvalidFileNameChars().Contains(ch) || ch is ' ' or '/' or '\\' ? '-' : ch).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "payslip" : cleaned;
    }
}
