using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>ملخص الحضور والغياب اللي بيظهر على الكشف — من سجل الحضور نفسه مش من رقم مكتوب.</summary>
public sealed record PayslipAttendanceSummary(int MonthDays, int PresentDays, int AbsentDays, int LeaveDays,
    int HolidayDays, decimal OvertimeHours, int LateMinutes);

/// <summary>أرقام الكشف كما هي في سطر المسير — التصميم بس هو اللي بيحولها لنص.</summary>
public sealed record PayslipAmounts(decimal Base, decimal Piecework, decimal Overtime, decimal Allowance,
    decimal Bonus, decimal Gross, decimal Absence, decimal Penalty, decimal Loan, decimal IncomeTax,
    decimal EmployeeInsurance, decimal EmployerInsurance, decimal Net, decimal Disbursed)
{
    public decimal TotalDeductions => Absence + Penalty + Loan + IncomeTax + EmployeeInsurance;
}

/// <summary>
/// كشف راتب موظف واحد: كل الأرقام جاهزة محسوبة من المسير، والتصميم هو الورق المعتمد
/// (AllamPaperV2) زي ما هو — هوية، أقسام مرقّمة، جداول بخطوط رفيعة، إجمالي كبير، وتوقيعات.
/// </summary>
public sealed record PayslipPaperModel(
    PaperCompany Company,
    string Month,
    string StatusLabel,
    string EmployeeCode,
    string EmployeeName,
    string Department,
    string JobTitle,
    string PayTypeLabel,
    string HireDate,
    PayslipAttendanceSummary Attendance,
    PayslipAmounts Amounts,
    decimal LoanRemaining,
    decimal LeaveAvailable,
    decimal LeaveUsed,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote,
    string? PrintedBy = null);

/// <summary>
/// ورق الرواتب على التصميم المعتمد: كشف راتب لموظف، أو كشف لكل موظف في المسير في ملف واحد
/// (صفحة لكل موظف) عشان الطباعة الجماعية تطلع بضغطة.
/// </summary>
public static class PaperPayroll
{
    private static readonly string[] ArabicMonths =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
    };

    /// <summary>
    /// شهر المسير مخزّن «2026-12». الكشف بيتسلّم للموظف، فلازم يقرا «ديسمبر 2026» —
    /// قبل كده كان بيطبع «2026-12» على كل كشف راتب.
    /// </summary>
    public static string MonthLabel(string? month)
    {
        if (string.IsNullOrWhiteSpace(month)) return "—";
        var parts = month.Split('-');
        if (parts.Length >= 2 && int.TryParse(parts[0], out var year)
            && int.TryParse(parts[1], out var index) && index is >= 1 and <= 12)
        {
            return $"{ArabicMonths[index - 1]} {year}";
        }
        return month;
    }

    private static string Money(decimal value) =>
        value.ToString("N2", CultureInfo.InvariantCulture);

    private static string Count(int value) =>
        value.ToString("N0", CultureInfo.InvariantCulture);

    public static IDocument Payslip(PayslipPaperModel model)
    {
        // الخط والترخيص بيتظبطوا قبل توليد المستند — الكشف بيطلع من الشاشة ومن الطباعة الجماعية.
        AllamErp.Infrastructure.Reporting.ArabicFonts.Prepare();
        return Document.Create(container => container.Page(page => Compose(page, model)));
    }

    /// <summary>كل قسايم المسير في مستند واحد — صفحة لكل موظف بنفس التصميم.</summary>
    public static IDocument PayslipBatch(IReadOnlyList<PayslipPaperModel> models)
    {
        AllamErp.Infrastructure.Reporting.ArabicFonts.Prepare();
        return Document.Create(container =>
        {
            foreach (var model in models) container.Page(page => Compose(page, model));
        });
    }

    private static void Compose(PageDescriptor page, PayslipPaperModel model)
    {
        AllamPaper.Setup(page);
        var amounts = model.Amounts;

        page.Content().Column(column =>
        {
            column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));

            column.Item().Element(c => AllamPaperV2.Title(c, "كشف راتب", "PAYSLIP",
                ("كود الموظف", model.EmployeeCode),
                ("الشهر", MonthLabel(model.Month)),
                ("الحالة", model.StatusLabel)));

            // ===== ٠١ بيانات الموظف =====
            column.Item().Element(c => AllamPaperV2.Section(c, "01", "بيانات الموظف", model.PayTypeLabel));
            column.Item().Element(c => AllamPaperV2.CellRow(c,
                ("الموظف", model.EmployeeName),
                ("القسم", model.Department),
                ("الوظيفة", model.JobTitle),
                ("كود الموظف", model.EmployeeCode)));

            column.Item().PaddingTop(1.6f, Unit.Millimetre).Element(c => AllamPaperV2.FactRows(c,
                ("تاريخ التعيين", model.HireDate),
                ("شهر المسير", MonthLabel(model.Month))));

            // ===== ٠٢ الحضور والغياب =====
            var attendance = model.Attendance;
            column.Item().Element(c => AllamPaperV2.Section(c, "02", "الحضور والغياب", "من سجل الحضور"));
            column.Item().Element(c => AllamPaperV2.CellRow(c,
                ("أيام الشهر", Count(attendance.MonthDays)),
                ("حضور", Count(attendance.PresentDays)),
                ("غياب", Count(attendance.AbsentDays)),
                ("إجازات", Count(attendance.LeaveDays)),
                ("عطلات ومأموريات", Count(attendance.HolidayDays)),
                ("ساعات الإضافي", attendance.OvertimeHours.ToString("0.##", CultureInfo.InvariantCulture))));

            // ===== ٠٣ الاستحقاقات =====
            column.Item().Element(c => AllamPaperV2.Section(c, "03", "الاستحقاقات", "الإجمالي قبل الخصم"));
            column.Item().Element(c => AllamPaperV2.Table(c, new PaperTable(
                new[] { new PaperColumn("البند", 340f), new PaperColumn("المبلغ", 150f, Numeric: true) },
                new List<IReadOnlyList<string>>
                {
                    new[] { "الراتب الأساسي", Money(amounts.Base) },
                    new[] { "مستحقات الإنتاج (بالقطعة)", Money(amounts.Piecework) },
                    new[] { "بدل إضافي وساعات إضافية", Money(amounts.Overtime) },
                    new[] { "بدلات ثابتة", Money(amounts.Allowance) },
                    new[] { "مكافآت", Money(amounts.Bonus) }
                })));

            // ===== ٠٤ الاستقطاعات =====
            column.Item().Element(c => AllamPaperV2.Section(c, "04", "الاستقطاعات", "الغياب والسلف والجزاءات والاستحقاقات القانونية"));
            column.Item().Element(c => AllamPaperV2.Table(c, new PaperTable(
                new[] { new PaperColumn("البند", 340f), new PaperColumn("المبلغ", 150f, Numeric: true) },
                new List<IReadOnlyList<string>>
                {
                    new[] { "خصم أيام الغياب", Money(amounts.Absence) },
                    new[] { "جزاءات وخصومات", Money(amounts.Penalty) },
                    new[] { "أقساط سلف", Money(amounts.Loan) },
                    new[] { "ضريبة كسب العمل", Money(amounts.IncomeTax) },
                    new[] { "تأمينات اجتماعية (حصة العامل)", Money(amounts.EmployeeInsurance) }
                })));

            // ===== الصافي + ملخص الأرقام =====
            column.Item().PaddingTop(2.5f, Unit.Millimetre).Row(row =>
            {
                row.RelativeItem().Column(col =>
                {
                    AllamPaperV2.GrandTotal(col.Item(), "الصافي المستحق", amounts.Net);
                    col.Item().PaddingTop(3).Element(c =>
                        AllamPaperV2.Caption(c, $"المبلغ كتابةً: {Tafqeet.Amount(amounts.Net)}"));
                });

                row.ConstantItem(210).Column(col =>
                {
                    TotalLine(col, "إجمالي الاستحقاقات", Money(amounts.Gross));
                    TotalLine(col, "إجمالي الاستقطاعات", Money(amounts.TotalDeductions));
                    TotalLine(col, "الصافي المستحق", Money(amounts.Net), bold: true);
                    TotalLine(col, "سلف متبقية بعد الخصم", Money(model.LoanRemaining));
                    TotalLine(col, "رصيد الإجازات المتاح",
                        model.LeaveAvailable.ToString("0.#", CultureInfo.InvariantCulture) + " يوم");
                    TotalLine(col, "تأمينات حصة الشركة (على الشركة)",
                        Money(amounts.EmployerInsurance));
                });
            });

            if (amounts.Disbursed > 0m)
                column.Item().PaddingTop(2f, Unit.Millimetre)
                    .Element(c => AllamPaperV2.Caption(c, $"المصروف من الخزينة: {Money(amounts.Disbursed)} ج.م"));

            if (!string.IsNullOrWhiteSpace(model.FooterNote))
                column.Item().PaddingTop(2.4f, Unit.Millimetre)
                    .Element(c => AllamPaperV2.Caption(c, model.FooterNote));

            // خانة الملاحظات بتاخد الفراغ الفاضل فوق التوقيعات — مفيش فراغ ميت في آخر الكشف.
            // خانة الملاحظات ٨ مم بس: بـ٢٨ مم التوقيعات كانت بتنزل صفحة تانية،
            // وكشف الراتب لازم يبقى ورقة واحدة (البوابة بتقيس عدد الصفحات).
            column.Item().Element(c => AllamPaperV2.Notes(c, "ملاحظات", null, 8f));

            column.Item().Element(c => AllamPaperV2.SignatureBoxes(c, model.Signatures));
        });

        AllamPaperV2.Footer(page, "كشف راتب", model.EmployeeCode,
            DateTime.Now.ToString("dd/MM/yyyy · HH:mm", CultureInfo.InvariantCulture), model.PrintedBy);
    }

    private static void TotalLine(ColumnDescriptor column, string label, string value, bool bold = false)
    {
        column.Item().PaddingTop(2).Row(row =>
        {
            row.RelativeItem().Element(c => AllamPaperV2.Caption(c, label));
            row.ConstantItem(96).AlignLeft().Element(c => AllamPaperV2.LtrText(c, value, bold ? 9.5f : 8.5f, bold));
        });
    }
}
