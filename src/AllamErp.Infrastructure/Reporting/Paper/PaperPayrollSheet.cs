using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>سطر موظف في مسير الرواتب — كل الأرقام جاهزة من المسير، التصميم بس هو اللي بيعرضها.</summary>
public sealed record PayrollSheetRow(
    string EmployeeCode,
    string EmployeeName,
    string Department,
    decimal Base,
    decimal Piecework,
    decimal Allowance,
    decimal Bonus,
    decimal Gross,
    decimal AbsenceAndPenalty,
    decimal Loan,
    decimal EmployeeInsurance,
    decimal IncomeTax,
    decimal Net)
{
    public decimal Deductions => AbsenceAndPenalty + Loan + EmployeeInsurance + IncomeTax;
}

/// <summary>
/// مسير الرواتب المجمّع: ورقة واحدة فيها سطر لكل موظف ومجموع في الآخر — دي الورقة اللي
/// المحاسب بيمضي عليها والمدير بيعتمدها، واللي مجموعها لازم يساوي القيد المحاسبي.
/// قبل كده كان فيه كشوف فردية بس، فالإجمالي اللي بيتقيّد في الدفاتر مكنش له ورقة تتقري.
/// </summary>
public sealed record PayrollSheetPaperModel(
    PaperCompany Company,
    string Month,
    string RunNumber,
    string IssuedOn,
    IReadOnlyList<PayrollSheetRow> Rows,
    decimal EmployerInsurance,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote,
    string? PrintedBy = null);

public static class PaperPayrollSheet
{
    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
    private static string Count(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    public static IDocument Sheet(PayrollSheetPaperModel model)
    {
        if (model.Rows.Count == 0)
            throw new AllamErp.Domain.Common.DomainException("المسير مفيهوش سطور — مفيش ورقة تتطبع");

        ArabicFonts.Prepare();
        return Document.Create(container => container.Page(page =>
        {
            AllamPaper.Setup(page);
            // أفقي: ١٤ عمود مالية مش بيدخلوا في عرض A4 الرأسي (١٨٤مم) من غير ما الأرقام تتقص.
            // مسير الرواتب بيتطبع أفقي في المطابع، والقص في الورق بيبان كرقم تاني مش كخطأ.
            page.Size(PageSizes.A4.Landscape());

            page.Content().Column(column =>
            {
                column.Item().Element(c => AllamPaperV2.Identity(c, model.Company));
                column.Item().Element(c => AllamPaperV2.Title(c, "مسير الرواتب", "PAYROLL REGISTER",
                    ("الشهر", PaperPayroll.MonthLabel(model.Month)),
                    ("رقم المسير", model.RunNumber),
                    ("تاريخ الإصدار", model.IssuedOn)));

                column.Item().Element(c => AllamPaperV2.Section(c, "01", "الرواتب",
                    $"{Count(model.Rows.Count)} موظف"));

                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(34);   // كود
                        columns.RelativeColumn(3);    // الاسم
                        columns.ConstantColumn(42);   // القسم
                        columns.ConstantColumn(42);   // الأساسي
                        columns.ConstantColumn(42);   // الإنتاج
                        columns.ConstantColumn(38);   // البدلات
                        columns.ConstantColumn(38);   // المكافآت
                        columns.ConstantColumn(48);   // إجمالي الاستحقاقات
                        columns.ConstantColumn(42);   // الغياب والجزاءات
                        columns.ConstantColumn(38);   // السلف
                        columns.ConstantColumn(40);   // التأمينات
                        columns.ConstantColumn(40);   // الضريبة
                        columns.ConstantColumn(48);   // إجمالي الاستقطاعات
                        columns.ConstantColumn(48);   // الصافي
                    });

                    table.Header(header =>
                    {
                        foreach (var title in new[]
                                 {
                                     "الكود", "الاسم", "القسم", "الأساسي", "إنتاج/إضافي", "بدلات", "مكافآت",
                                     "إجمالي الاستحقاق", "غياب/جزاءات", "سلف", "تأمينات", "ضريبة كسب",
                                     "إجمالي الخصم", "الصافي"
                                 })
                        {
                            // الترويسة متوسّطة على عمودها زي الرقم اللي تحتها بالظبط. قبل كده كانت
                            // محاذاة الترويسة مختلفة عن محاذاة الأرقام، والقارئ بيقرا رقم تحت عمود تاني.
                            header.Cell().BorderBottom(0.8f).BorderColor(Colors.Black)
                                .PaddingBottom(2).PaddingTop(2).AlignCenter()
                                .Element(c => AllamPaperV2.Caption(c, title));
                        }
                    });

                    foreach (var row in model.Rows)
                    {
                        void Cell(IContainer c, string text, bool bold = false, bool ltr = true)
                        {
                            if (ltr) AllamPaperV2.LtrText(c, text, 7f, bold);
                            else AllamPaperV2.Strong(c, text, 7f, rightAligned: true);
                        }

                        void MoneyCell(decimal value, bool bold = false) =>
                            table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black)
                                .PaddingTop(1.8f).PaddingBottom(1.8f).AlignCenter()
                                .Element(c => Cell(c, Money(value), bold));

                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(1.8f).PaddingBottom(1.8f)
                            .Element(c => Cell(c, row.EmployeeCode));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(1.8f).PaddingBottom(1.8f)
                            .Element(c => Cell(c, row.EmployeeName, ltr: false));
                        table.Cell().BorderBottom(0.4f).BorderColor(Colors.Black).PaddingTop(1.8f).PaddingBottom(1.8f)
                            .Element(c => Cell(c, row.Department, ltr: false));
                        MoneyCell(row.Base);
                        MoneyCell(row.Piecework);
                        MoneyCell(row.Allowance);
                        MoneyCell(row.Bonus);
                        MoneyCell(row.Gross, bold: true);
                        MoneyCell(row.AbsenceAndPenalty);
                        MoneyCell(row.Loan);
                        MoneyCell(row.EmployeeInsurance);
                        MoneyCell(row.IncomeTax);
                        MoneyCell(row.Deductions);
                        MoneyCell(row.Net, bold: true);
                    }

                    // صف المجموع: أهم صف في الورقة — هو اللي بيتقارن بالقيد المحاسبي.
                    void TotalCell(decimal value) =>
                        table.Cell().BorderTop(0.8f).BorderColor(Colors.Black).PaddingTop(2).PaddingBottom(2)
                            .Element(c => AllamPaperV2.LtrText(c, Money(value), 7.5f, true));

                    table.Cell().BorderTop(0.8f).BorderColor(Colors.Black).PaddingTop(2).PaddingBottom(2)
                        .Element(c => AllamPaperV2.Strong(c, "الإجمالي", 7.5f, rightAligned: true));
                    table.Cell().BorderTop(0.8f).BorderColor(Colors.Black).PaddingTop(2).PaddingBottom(2)
                        .Element(c => AllamPaperV2.Caption(c, $"{Count(model.Rows.Count)} موظف"));
                    table.Cell().BorderTop(0.8f).BorderColor(Colors.Black);
                    TotalCell(model.Rows.Sum(r => r.Base));
                    TotalCell(model.Rows.Sum(r => r.Piecework));
                    TotalCell(model.Rows.Sum(r => r.Allowance));
                    TotalCell(model.Rows.Sum(r => r.Bonus));
                    TotalCell(model.Rows.Sum(r => r.Gross));
                    TotalCell(model.Rows.Sum(r => r.AbsenceAndPenalty));
                    TotalCell(model.Rows.Sum(r => r.Loan));
                    TotalCell(model.Rows.Sum(r => r.EmployeeInsurance));
                    TotalCell(model.Rows.Sum(r => r.IncomeTax));
                    TotalCell(model.Rows.Sum(r => r.Deductions));
                    TotalCell(model.Rows.Sum(r => r.Net));
                });

                // عمود واحد مش اتنين: لما كانوا اتنين جنب بعض، قيمة «عدد الموظفين» كانت
                // بتطلع في أول السطر جنب تسمية العمود التاني، والقارئ مش عارف الرقم بيخص إيه.
                column.Item().PaddingTop(4).Element(c => AllamPaperV2.FactRows(c,
                    ("إجمالي صافي المسير", Money(model.Rows.Sum(r => r.Net))),
                    ("إجمالي الاستقطاعات", Money(model.Rows.Sum(r => r.Deductions))),
                    ("إجمالي تأمينات المنشأة", Money(model.EmployerInsurance)),
                    ("عدد الموظفين", Count(model.Rows.Count))));

                column.Item().PaddingTop(6).Element(c => AllamPaper.Signatures(c, model.Signatures));
                column.Item().PaddingTop(3).Element(c => AllamPaperV2.Caption(c, model.FooterNote));
            });

            AllamPaperV2.Footer(page, "مسير الرواتب", model.RunNumber,
                DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), model.PrintedBy);
        }));
    }
}
