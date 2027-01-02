using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>سطر في إذن تسليم العميل.</summary>
public sealed record DeliveryNotePrintLine(string ProductName, int Qty, string? Note);

public sealed record DeliveryNotePrintModel(CompanyHeader Company, string DeliveryNumber, DateOnly Date,
    string OrderNumber, string CustomerName, string? ReceivedBy, IReadOnlyList<DeliveryNotePrintLine> Lines,
    int OrderQty, int DeliveredQty);

/// <summary>سطر في لوحة توزيع العمل على العمال.</summary>
public sealed record DistributionPrintRow(string Stage, string Worker, string Qty, string Remaining);

public sealed record DistributionPrintModel(CompanyHeader Company, DateOnly Date, string OrderNumber,
    IReadOnlyList<DistributionPrintRow> Rows,
    // موعد تسليم الأمر — ورقة توزيع من غير موعد محدش يعرف يتأخر ولا لأ.
    DateOnly? DueDate = null);

/// <summary>سطر في كشف مستحقات العامل.</summary>
public sealed record DuesPrintRow(string Date, string OrderNumber, string Stage, int QtyGood, decimal Rate,
    decimal Wage);

public sealed record WorkerDuesPrintModel(CompanyHeader Company, string EmployeeName, DateOnly From, DateOnly To,
    IReadOnlyList<DuesPrintRow> Rows, decimal Total, string Period);

/// <summary>
/// قوالب طباعة الإنتاج والموظفين: إذن تسليم للعميل، لوحة توزيع عمل تتعلّق في الورشة،
/// وكشف مستحقات العامل A4 بتوقيع.
/// </summary>
public static class ProductionPrints
{
    /// <summary>خط المطبوعات الموحّد (Noto Naskh Arabic) — مفيش مستند بيطلع بخط تاني.</summary>
    public static string ArabicFont => PdfDocuments.ArabicFont;

    static ProductionPrints()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.UseEnvironmentFonts = true;
    }

    /// <summary>عزل LTR لقيمة لاتينية جوه سطر عربي — الأرقام والتواريخ وأرقام المستندات.</summary>
    internal static string Iso(string value) => "\u202A" + value + "\u202C";

    /// <summary>
    /// «لابل: قيمة» كوحدة واحدة معزولة RTL (RLE…PDF): العزل حول الوحدة كلها بيمنع الـbidi
    /// من إنه يقدّم القيمة على اللابل أو يقلب النقطتين — وده اللي كان بيطلع «28/12/2026 :التاريخ».
    /// الحروف هنا تضمين (U+202B…U+202C) مش عزل (U+2067…U+2069) لأن WPF بيتجاهل حروف العزل.
    /// </summary>
    private static string Segment(string label, string value) => "\u202B" + label + ": " + value + "\u202C";

    public static IDocument DeliveryNote(DeliveryNotePrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(18);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text(model.Company.Name).FontSize(16).SemiBold().FontColor(Colors.Black);
                        col.Item().Text(model.Company.Address).FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                    row.ConstantItem(180).Column(col =>
                    {
                        col.Item().AlignLeft().Text("إذن تسليم").FontSize(14).Bold();
                        col.Item().AlignLeft().Text(model.DeliveryNumber).FontSize(9)
                            .FontColor(Colors.Grey.Darken2);
                    });
                });

                column.Item().PaddingTop(8).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                column.Item().PaddingTop(8).Text(text =>
                {
                    text.Span($"العميل: {model.CustomerName}").DirectionFromRightToLeft();
                });
                // القيم اللاتينية (رقم الأمر والتاريخ) معزولة LTR: من غير العزل الـbidi بيقدّم
                // التاريخ على لابل «التاريخ» والنقطتين بتتقفّل في مكان غلط.
                column.Item().Text(text =>
                {
                    text.Span($"{Segment("الأمر", model.OrderNumber)} · {Segment("التاريخ", model.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))}")
                        .DirectionFromRightToLeft();
                });
                column.Item().Text(text =>
                {
                    text.Span($"{Segment("كمية الأمر", model.OrderQty.ToString(CultureInfo.InvariantCulture))} · {Segment("المسلَّم حتى الآن", model.DeliveredQty.ToString(CultureInfo.InvariantCulture))}")
                        .DirectionFromRightToLeft();
                });

                column.Item().PaddingTop(8).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(3);
                        columns.ConstantColumn(60);
                        columns.RelativeColumn(2);
                    });

                    table.Header(header =>
                    {
                        header.Cell().Padding(5).BorderBottom(1).BorderColor(Colors.Black).Text(text =>
                            text.Span("الصنف").DirectionFromRightToLeft().SemiBold());
                        header.Cell().Padding(5).BorderBottom(1).BorderColor(Colors.Black).Text(text =>
                            text.Span("الكمية").DirectionFromRightToLeft().SemiBold());
                        header.Cell().Padding(5).BorderBottom(1).BorderColor(Colors.Black).Text(text =>
                            text.Span("ملاحظة").DirectionFromRightToLeft().SemiBold());
                    });

                    foreach (var line in model.Lines)
                    {
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text(text =>
                            text.Span(line.ProductName).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text(text =>
                            text.Span(line.Qty.ToString("N0", CultureInfo.InvariantCulture)).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text(text =>
                            text.Span(line.Note ?? "—").DirectionFromRightToLeft());
                    }
                });

                // إجمالي المسلَّم في الإذن نفسه: المستلم والمخزن بيراجعوا عدد القطع قبل التوقيع،
                // وإذن تسليم من غير إجمالي بيخلّي المراجعة عين مجرّدة.
                column.Item().PaddingTop(6).AlignRight().Text(text =>
                    text.Span($"{Segment("إجمالي المسلَّم في الإذن", model.Lines.Sum(l => l.Qty).ToString("N0", CultureInfo.InvariantCulture) + " قطعة")}")
                        .Bold().DirectionFromRightToLeft());

                column.Item().PaddingTop(14).Row(row =>
                {
                    row.RelativeItem().Text(text => text.Span($"المستلم: {model.ReceivedBy ?? "................"}")
                        .DirectionFromRightToLeft());
                    row.RelativeItem().Text(text => text.Span("التوقيع: ................")
                        .DirectionFromRightToLeft());
                    row.RelativeItem().Text(text => text.Span("توقيع المخزن: ................")
                        .DirectionFromRightToLeft());
                });
            });
        });
    });

    public static IDocument WorkDistribution(DistributionPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            PageSetup.ApplyA4(page, 20);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Text(text =>
                    text.Span($"{model.Company.Name} — لوحة توزيع العمل").FontSize(16).SemiBold()
                        .DirectionFromRightToLeft());
                column.Item().Text(text =>
                {
                    text.Span($"الأمر: {Iso(model.OrderNumber)} · التاريخ: {Iso(model.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))}")
                        .FontSize(9).DirectionFromRightToLeft().FontColor(Colors.Grey.Darken2);
                    if (model.DueDate is { } due)
                    {
                        text.Span($"   ·   التسليم: {Iso(due.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))}")
                            .FontSize(9).DirectionFromRightToLeft().Bold();
                    }
                });

                column.Item().PaddingTop(10).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(2);
                        columns.RelativeColumn(3);
                        columns.RelativeColumn(2);
                        columns.RelativeColumn(2);
                    });

                    table.Header(header =>
                    {
                        foreach (var title in new[] { "المرحلة", "العامل", "الكمية", "المتبقي" })
                        {
                            header.Cell().Padding(6).Text(text =>
                                text.Span(title).DirectionFromRightToLeft().SemiBold());
                        }
                    });

                    foreach (var row in model.Rows)
                    {
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(6).Text(text =>
                            text.Span(row.Stage).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(6).Text(text =>
                            text.Span(row.Worker).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(6).Text(text =>
                            text.Span(row.Qty).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(6).Text(text =>
                            text.Span(row.Remaining).DirectionFromRightToLeft());
                    }

                });

                // مش مجموع عمود: المراحل متتالية مش متوازية، فجمع كمياتها بيدي رقم مالوش معنى
                // (أمر ١٢٠ قطعة كان بيطلع «الإجمالي ٤٦٢»). الرقمين المفيدين: كمية الأمر،
                // والمتبقي على الأمر عند آخر مرحلة مسجّلة.
                var orderQty = model.Rows
                    .Select(r => int.TryParse(r.Qty, out var n) ? n : 0)
                    .DefaultIfEmpty(0).Max();
                var lastRemaining = model.Rows.Count == 0
                    ? 0
                    : (int.TryParse(model.Rows[^1].Remaining, out var rem) ? rem : 0);
                if (orderQty > 0 || lastRemaining > 0)
                {
                    column.Item().PaddingTop(8).Text(text =>
                    {
                        text.Span($"كمية الأمر: {orderQty.ToString(CultureInfo.InvariantCulture)} قطعة").FontSize(10).SemiBold()
                            .DirectionFromRightToLeft();
                        text.Span($"   ·   المتبقي على الأمر: {lastRemaining.ToString(CultureInfo.InvariantCulture)} قطعة")
                            .FontSize(10).SemiBold().DirectionFromRightToLeft();
                    });
                }

                // توقيع مشرف الورشة: هو اللي بيحدد مين مسؤول لو الكمية اختلفت.
                column.Item().PaddingTop(24).Row(row =>
                {
                    row.RelativeItem().Column(sign =>
                    {
                        sign.Item().Text("توقيع مشرف الورشة").FontSize(9);
                        sign.Item().PaddingTop(18).LineHorizontal(1).LineColor(Colors.Grey.Medium);
                    });
                    row.ConstantItem(40);
                    row.RelativeItem().Column(sign =>
                    {
                        sign.Item().Text("التاريخ والوقت").FontSize(9);
                        sign.Item().PaddingTop(18).LineHorizontal(1).LineColor(Colors.Grey.Medium);
                    });
                });
            });
        });
    });

    public static IDocument WorkerDues(WorkerDuesPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            PageSetup.ApplyA4(page, 20);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text(model.Company.Name).FontSize(16).SemiBold().FontColor(Colors.Black);
                        col.Item().Text(model.Company.Address).FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                    row.ConstantItem(220).Column(col =>
                    {
                        col.Item().AlignLeft().Text("كشف مستحقات عامل").FontSize(14).Bold();
                        col.Item().AlignLeft().Text(model.Period).FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                });

                column.Item().PaddingTop(8).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                column.Item().PaddingTop(8).Text(text =>
                    text.Span($"العامل: {model.EmployeeName} · من {Iso(model.From.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))} إلى {Iso(model.To.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))}")
                        .DirectionFromRightToLeft().SemiBold());

                column.Item().PaddingTop(8).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(70);
                        columns.RelativeColumn(2);
                        columns.RelativeColumn(2);
                        columns.ConstantColumn(55);
                        columns.ConstantColumn(65);
                        columns.ConstantColumn(75);
                    });

                    table.Header(header =>
                    {
                        foreach (var title in new[] { "التاريخ", "الأمر", "المرحلة", "سليم", "السعر", "الأجر" })
                        {
                            header.Cell().Padding(5).BorderBottom(1).BorderColor(Colors.Black).Text(text =>
                                text.Span(title).DirectionFromRightToLeft().SemiBold());
                        }
                    });

                    foreach (var row in model.Rows)
                    {
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(text =>
                            text.Span(row.Date).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(text =>
                            text.Span(row.OrderNumber).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(text =>
                            text.Span(row.Stage).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(text =>
                            text.Span(row.QtyGood.ToString("N0", CultureInfo.InvariantCulture)).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(text =>
                            text.Span(row.Rate.ToString("N2", CultureInfo.InvariantCulture)).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(text =>
                            text.Span(row.Wage.ToString("N2", CultureInfo.InvariantCulture)).DirectionFromRightToLeft());
                    }
                });

                column.Item().PaddingTop(10).AlignRight().Text(text =>
                    text.Span($"الإجمالي: {Iso(model.Total.ToString("N2", CultureInfo.InvariantCulture))}").FontSize(12).Bold().DirectionFromRightToLeft());

                column.Item().PaddingTop(24).Row(row =>
                {
                    row.RelativeItem().Text(text => text.Span("توقيع العامل: ................")
                        .DirectionFromRightToLeft());
                    row.RelativeItem().Text(text => text.Span("توقيع المحاسب: ................")
                        .DirectionFromRightToLeft());
                });
            });
        });
    });
}

/// <summary>بيانات مخالصة نهاية الخدمة.</summary>
/// <param name="Allowance">البدل الثابت — سطر مستقل، لأن «الأجر الأساسي» اللي فيه البدل مش أساسي.</param>
public sealed record SettlementPrintModel(CompanyHeader Company, string EmployeeName, string HireDate,
    DateOnly Date, string BaseSalary, string Allowance, string LeaveDays, string LeaveValue,
    string EndOfServiceAward, string LoanRemaining, string Bonuses, string Penalties, string OtherDeduction,
    string Net);

/// <summary>بيانات عقد العمل اللي بتتطبع من شاشة عقود الموظفين.</summary>
public sealed record ContractPrintModel(CompanyHeader Company, string EmployeeName, string ContractType,
    string StartDate, string EndDate, string Salary, string Status, DateOnly PrintedOn);

/// <summary>عقد عمل A4 بأسود فقط — بيانات الموظف والعقد وتوقيع الطرفين.</summary>
public static class ContractPrints
{
    public static IDocument Employment(ContractPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            PageSetup.ApplyA4(page, 24);
            page.DefaultTextStyle(style => style.FontFamily(ProductionPrints.ArabicFont).FontSize(11));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text(model.Company.Name).FontSize(16).SemiBold().FontColor(Colors.Black);
                        col.Item().Text(model.Company.Address).FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                    row.ConstantItem(220).Column(col =>
                    {
                        col.Item().AlignLeft().Text("عقد عمل").FontSize(14).Bold();
                        col.Item().AlignLeft().Text($"{model.PrintedOn:dd/MM/yyyy}").FontSize(9)
                            .FontColor(Colors.Grey.Darken2);
                    });
                });

                column.Item().PaddingTop(8).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                column.Item().PaddingTop(10).Text(text =>
                    text.Span($"الموظف: {model.EmployeeName}").DirectionFromRightToLeft().SemiBold());

                column.Item().PaddingTop(10).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(4);
                        columns.ConstantColumn(140);
                    });

                    void Row(string label, string value)
                    {
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(7).Text(text =>
                            text.Span(label).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(7)
                            .AlignLeft().Text(text => text.Span(value).DirectionFromRightToLeft());
                    }

                    Row("نوع العقد", model.ContractType);
                    Row("تاريخ البداية", model.StartDate);
                    Row("تاريخ النهاية", model.EndDate);
                    Row("الأجر الشهري", model.Salary);
                    Row("حالة العقد", model.Status);
                });

                column.Item().PaddingTop(14).Text(text =>
                    text.Span("اتفق الطرفان على بنود هذا العقد، ويُعمل به من تاريخ البداية المذكور أعلاه.")
                        .DirectionFromRightToLeft().FontSize(10));

                column.Item().PaddingTop(28).Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text("توقيع الموظف").FontSize(10).FontColor(Colors.Grey.Darken2);
                        col.Item().PaddingTop(18).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                    });
                    row.ConstantItem(40);
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text("عن الشركة").FontSize(10).FontColor(Colors.Grey.Darken2);
                        col.Item().PaddingTop(18).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                    });
                });
            });
        });
    });
}

/// <summary>مخالصة نهاية الخدمة A4 بسند وتوقيع.</summary>
public static class SettlementPrints
{
    public static IDocument EndOfService(SettlementPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            PageSetup.ApplyA4(page, 24);
            page.DefaultTextStyle(style => style.FontFamily(ProductionPrints.ArabicFont).FontSize(11));
            page.Content().ContentFromRightToLeft().Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text(model.Company.Name).FontSize(16).SemiBold().FontColor(Colors.Black);
                        col.Item().Text(model.Company.Address).FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                    row.ConstantItem(220).Column(col =>
                    {
                        col.Item().AlignLeft().Text("مخالصة نهاية خدمة").FontSize(14).Bold();
                        col.Item().AlignLeft().Text($"{model.Date:dd/MM/yyyy}").FontSize(9)
                            .FontColor(Colors.Grey.Darken2);
                    });
                });

                column.Item().PaddingTop(8).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                column.Item().PaddingTop(10).Text(text =>
                    text.Span($"الموظف: {model.EmployeeName} · تاريخ التعيين: {model.HireDate}")
                        .DirectionFromRightToLeft().SemiBold());

                column.Item().PaddingTop(10).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(4);
                        columns.ConstantColumn(120);
                    });

                    void Row(string label, string value, bool bold = false)
                    {
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(7).Text(text =>
                            text.Span(label).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(7)
                            .AlignLeft().Text(text =>
                            {
                                var span = text.Span(value).DirectionFromRightToLeft();
                                if (bold) span.SemiBold();
                            });
                    }

                    Row("الأجر الأساسي", model.BaseSalary);
                    // البدل سطر مستقل: الورقة كانت بتقول «الأجر الأساسي» وتحط فيه الأساسي + البدل،
                    // فالموظف بيوقّع على مستند بيسمّي الرقم باسم غير اسمه.
                    Row("بدل ثابت", model.Allowance);
                    Row($"بدل إجازات ({model.LeaveDays} يوم)", model.LeaveValue);
                    // مكافأة نهاية الخدمة سطر مستقل — قبل كده كانت ناقصة من الورقة اللي الموظف بيوقّعها.
                    Row("مكافأة نهاية الخدمة", model.EndOfServiceAward);
                    Row("مكافآت معتمدة", model.Bonuses);
                    Row("سلف متبقية", model.LoanRemaining);
                    Row("جزاءات معتمدة", model.Penalties);
                    Row("خصومات أخرى", model.OtherDeduction);
                    Row("صافي المخالصة", model.Net, bold: true);
                });

                column.Item().PaddingTop(14).Text(text =>
                    text.Span("أقر أنا الموقع أدناه باستلام كامل مستحقاتي عن فترة العمل، ولا يحق لي المطالبة بأي مبالغ أخرى.")
                        .DirectionFromRightToLeft().FontSize(10));

                column.Item().PaddingTop(28).Row(row =>
                {
                    row.RelativeItem().Text(text => text.Span("توقيع الموظف: ................")
                        .DirectionFromRightToLeft());
                    row.RelativeItem().Text(text => text.Span("توقيع الإدارة: ................")
                        .DirectionFromRightToLeft());
                });
            });
        });
    });
}

/// <summary>سطر مرحلة في ورقة التشغيل المطبوعة.</summary>
public sealed record WorkSheetStageRow(string Stage, string Completed, string Remaining, string Status);

/// <summary>بيانات ورقة تشغيل A4: ترويسة الورشة ورقم الأمر والمراحل والكميات.</summary>
public sealed record WorkSheetPrintModel(CompanyHeader Company, string OrderNumber, string CustomerName,
    string ProductName, string DueDate, string Status, int Qty, int Delivered, int Remaining,
    IReadOnlyList<WorkSheetStageRow> Stages, DateOnly PrintedOn);

/// <summary>
/// ورقة التشغيل A4: هوامش ١٢ مم، ترويسة بشعار الورشة ورقم الأمر، ورقم صفحة في الفوتر،
/// ومقاسات خط ومسافات أوسع من قوالب المستندات التانية عشان تتقرا وهي معلّقة في الورشة.
/// </summary>
public static class WorkSheetPrints
{
    static WorkSheetPrints()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.UseEnvironmentFonts = true;
    }

    public static IDocument WorkSheet(WorkSheetPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            PageSetup.ApplyA4(page, 12);
            page.DefaultTextStyle(style => style.FontFamily(ProductionPrints.ArabicFont).FontSize(11));

            page.Header().ContentFromRightToLeft().Column(header =>
            {
                header.Item().Row(row =>
                {
                    // مفيش مربع لون مكان الشعار: على ليزر أبيض/أسود المربع بيتحول لمساحة سودة بتاكل حبر،
                    // والاسم العريض بيأدي نفس الغرض.
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text(model.Company.Name).FontSize(16).Bold().FontColor(Colors.Black);
                        col.Item().Text(model.Company.Address).FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                    row.ConstantItem(180).Column(col =>
                    {
                        col.Item().AlignLeft().Text("ورقة تشغيل").FontSize(15).Bold();
                        col.Item().AlignLeft().Text(model.OrderNumber).FontSize(11).SemiBold()
                            .FontColor(Colors.Black);
                        col.Item().AlignLeft().Text($"طُبعت {ProductionPrints.Iso(model.PrintedOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))}").FontSize(9)
                            .FontColor(Colors.Grey.Darken2);
                    });
                });

                header.Item().PaddingTop(8).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
            });

            page.Content().ContentFromRightToLeft().PaddingVertical(10).Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Text(t =>
                    {
                        t.Span("العميل: ").FontSize(10).FontColor(Colors.Grey.Darken2).DirectionFromRightToLeft();
                        t.Span(model.CustomerName).FontSize(11).SemiBold().DirectionFromRightToLeft();
                    });
                    row.RelativeItem().Text(t =>
                    {
                        t.Span("الصنف: ").FontSize(10).FontColor(Colors.Grey.Darken2).DirectionFromRightToLeft();
                        t.Span(model.ProductName).FontSize(11).SemiBold().DirectionFromRightToLeft();
                    });
                });

                column.Item().PaddingTop(4).Row(row =>
                {
                    row.RelativeItem().Text(t =>
                    {
                        t.Span("التسليم: ").FontSize(10).FontColor(Colors.Grey.Darken2).DirectionFromRightToLeft();
                        t.Span(model.DueDate).FontSize(11).SemiBold().DirectionFromRightToLeft();
                    });
                    row.RelativeItem().Text(t =>
                    {
                        t.Span("الحالة: ").FontSize(10).FontColor(Colors.Grey.Darken2).DirectionFromRightToLeft();
                        t.Span(model.Status).FontSize(11).SemiBold().DirectionFromRightToLeft();
                    });
                });

                column.Item().PaddingTop(10).Row(row =>
                {
                    row.RelativeItem().Border(1).BorderColor(Colors.Grey.Lighten1).Padding(8)
                        .Text($"الكمية: {ProductionPrints.Iso(model.Qty.ToString(CultureInfo.InvariantCulture))}").FontSize(12).Bold();
                    row.ConstantItem(6);
                    row.RelativeItem().Border(1).BorderColor(Colors.Grey.Lighten1).Padding(8)
                        .Text($"اتسلّم: {ProductionPrints.Iso(model.Delivered.ToString(CultureInfo.InvariantCulture))}").FontSize(12).Bold();
                    row.ConstantItem(6);
                    row.RelativeItem().Border(1).BorderColor(Colors.Grey.Lighten1).Padding(8)
                        .Text($"المتبقي: {ProductionPrints.Iso(model.Remaining.ToString(CultureInfo.InvariantCulture))}").FontSize(12).Bold().FontColor(Colors.Black);
                });

                column.Item().PaddingTop(14).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(2.2f);
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                        columns.RelativeColumn(1.4f);
                    });

                    table.Header(head =>
                    {
                        head.Cell().Padding(7).BorderBottom(1).BorderColor(Colors.Black)
                            .Text("المرحلة").FontSize(11).SemiBold();
                        head.Cell().Padding(7).BorderBottom(1).BorderColor(Colors.Black)
                            .Text("المكتمل").FontSize(11).SemiBold();
                        head.Cell().Padding(7).BorderBottom(1).BorderColor(Colors.Black)
                            .Text("المتبقي").FontSize(11).SemiBold();
                        head.Cell().Padding(7).BorderBottom(1).BorderColor(Colors.Black)
                            .Text("الحالة").FontSize(11).SemiBold();
                    });

                    foreach (var stage in model.Stages)
                    {
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(8)
                            .Text(stage.Stage).FontSize(11).SemiBold();
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(8)
                            .Text(stage.Completed).FontSize(11);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(8)
                            .Text(stage.Remaining).FontSize(11);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(8)
                            .Text(stage.Status).FontSize(11);
                    }
                });

                column.Item().PaddingTop(18).Text(
                        "الورقة دي بتتطبع من نظام علام تكستايل — أي تعديل بعد الطباعة يتسجل في سجل التغييرات.")
                    .FontSize(9).FontColor(Colors.Grey.Darken2).DirectionFromRightToLeft();

                column.Item().PaddingTop(24).Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Width(160).LineHorizontal(0.8f).LineColor(Colors.Grey.Medium);
                        col.Item().PaddingTop(3).Text("توقيع المسؤول").FontSize(9)
                            .FontColor(Colors.Grey.Darken2).DirectionFromRightToLeft();
                    });
                });
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.DefaultTextStyle(style => style.FontSize(9).FontColor(Colors.Grey.Darken2));
                text.Span("صفحة ");
                text.CurrentPageNumber();
                text.Span(" من ");
                text.TotalPages();
            });
        });
    });
}
