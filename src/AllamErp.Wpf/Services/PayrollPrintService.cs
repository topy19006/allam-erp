using System.Diagnostics;
using System.Globalization;
using System.IO;
using AllamErp.Application.Services;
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

    /// <summary>
    /// مسير الرواتب المجمّع: ورقة واحدة فيها سطر لكل موظف والمجاميع — اللي المحاسب بيمضي
    /// عليها. المجموع جاي من نفس الكشوف اللي بتتطبع فوق، مش من استعلام تاني.
    /// </summary>
    public async Task<Result<string>> SaveRegisterAsync(int payrollRunId,
        IReadOnlyCollection<int>? employeeIds = null, CancellationToken cancellationToken = default)
    {
        var built = await _data.RunRegisterAsync(payrollRunId, employeeIds, cancellationToken);
        if (built.IsFailure)
            return Result.Failure<string>(built.Error);

        var model = built.Value!;
        var path = Path.Combine(PrintService.PrintFolder,
            $"payroll-register-{Safe(model.Month)}-{Stamp()}.pdf");

        return Generate(() => AllamErp.Infrastructure.Reporting.Paper.PaperPayrollSheet.Sheet(model), path);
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
            return Result.Failure<string>(new Error("print.failed", $"تعذر تجهيز كشف الراتب: {ex.Message}"));
        }
    }

    /// <summary>إرسال الكشف للطابعة المحددة في الإعدادات (وإلا الافتراضية) — أي فشل بيرجع رسالة.</summary>
    public static string? Print(string path) => PrinterGateway.Send(path, PrintKind.Report);

    private static string Stamp() => DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    private static string Safe(string value)
    {
        var cleaned = new string(value.Select(ch =>
            Path.GetInvalidFileNameChars().Contains(ch) || ch is ' ' or '/' or '\\' ? '-' : ch).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "payslip" : cleaned;
    }
}
