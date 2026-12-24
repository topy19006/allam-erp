using AllamErp.Infrastructure.Reporting.Paper;
using FluentAssertions;
using QuestPDF.Fluent;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// كشف الراتب على الورق المعتمد (AllamPaperV2): لازم يطلع PDF سليم، والطباعة الجماعية
/// لازم تطلع صفحة لكل موظف — مش كشف واحد بس.
/// </summary>
public class PaperPayrollTests
{
    private static readonly PaperCompany Company =
        new("مطبعة علام", "ALLAM", "123-456-789", "12345", "بلبيس - الشرقية", new[] { "01000000000" }, null,
            Array.Empty<PaperBankAccount>());

    private static PayslipPaperModel Model(string name, string code, decimal net) => new(
        Company, "2026-12", "معتمد ومقفول", code, name, "خياطة", "مشغل خياطة", "شهري", "01/01/2025",
        new PayslipAttendanceSummary(31, 24, 2, 1, 4, 6.5m, 35),
        new PayslipAmounts(
            Base: 6000m, Piecework: 450m, Overtime: 156.25m, Allowance: 300m, Bonus: 200m,
            Gross: 7106.25m, Absence: 387.10m, Penalty: 50m, Loan: 500m, IncomeTax: 0m,
            EmployeeInsurance: 688.42m, EmployerInsurance: 1173.44m, Net: net, Disbursed: 0m),
        LoanRemaining: 1500m, LeaveAvailable: 12.5m, LeaveUsed: 4m,
        new[] { new PaperSignature("الموظف"), new PaperSignature("الحسابات"), new PaperSignature("المدير", true) },
        "الكشف صادر من نظام علام ERP — أي تعديل بعد الصرف يتسجل في سجل التغييرات.");

    [Fact]
    public void Payslip_uses_the_approved_paper_and_produces_a_pdf()
    {
        var bytes = PaperPayroll.Payslip(Model("محمد علام", "EMP-001", 5480.73m)).GeneratePdf();

        bytes.Length.Should().BeGreaterThan(1000);
        bytes[0].Should().Be(0x25);
        bytes[1].Should().Be(0x50);
        bytes[2].Should().Be(0x44);
        bytes[3].Should().Be(0x46);
    }

    [Fact]
    public void Payslip_batch_produces_one_page_per_employee()
    {
        var single = PaperPayroll.Payslip(Model("محمد علام", "EMP-001", 5480.73m)).GeneratePdf();
        var batch = PaperPayroll.PayslipBatch(new[]
        {
            Model("محمد علام", "EMP-001", 5480.73m),
            Model("أحمد سيد", "EMP-002", 4100m),
            Model("سارة علي", "EMP-003", 7250.5m)
        }).GeneratePdf();

        batch.Length.Should().BeGreaterThan(single.Length,
            "الطباعة الجماعية بتضيف صفحة لكل موظف زيادة");
    }
}
