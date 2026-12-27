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
    IReadOnlyList<DistributionPrintRow> Rows);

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

    public static IDocument DeliveryNote(DeliveryNotePrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(18);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text(model.Company.Name).FontSize(16).SemiBold().FontColor(Colors.Green.Darken3);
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
                column.Item().Text(text =>
                {
                    text.Span($"الأمر: {model.OrderNumber} · التاريخ: {model.Date:yyyy-MM-dd}")
                        .DirectionFromRightToLeft();
                });
                column.Item().Text(text =>
                {
                    text.Span($"كمية الأمر: {model.OrderQty} · المسلَّم حتى الآن: {model.DeliveredQty}")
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
                        header.Cell().Background(Colors.Grey.Lighten3).Padding(5).Text(text =>
                            text.Span("الصنف").DirectionFromRightToLeft().SemiBold());
                        header.Cell().Background(Colors.Grey.Lighten3).Padding(5).Text(text =>
                            text.Span("الكمية").DirectionFromRightToLeft().SemiBold());
                        header.Cell().Background(Colors.Grey.Lighten3).Padding(5).Text(text =>
                            text.Span("ملاحظة").DirectionFromRightToLeft().SemiBold());
                    });

                    foreach (var line in model.Lines)
                    {
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text(text =>
                            text.Span(line.ProductName).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text(text =>
                            text.Span(line.Qty.ToString("N0")).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(5).Text(text =>
                            text.Span(line.Note ?? "—").DirectionFromRightToLeft());
                    }
                });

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
            page.Size(PageSizes.A4);
            page.Margin(20);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().Column(column =>
            {
                column.Item().Text(text =>
                    text.Span($"{model.Company.Name} — لوحة توزيع العمل").FontSize(16).SemiBold()
                        .DirectionFromRightToLeft());
                column.Item().Text(text =>
                    text.Span($"الأمر: {model.OrderNumber} · التاريخ: {model.Date:yyyy-MM-dd}").FontSize(9)
                        .DirectionFromRightToLeft().FontColor(Colors.Grey.Darken2));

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
                            header.Cell().Background(Colors.Grey.Lighten3).Padding(6).Text(text =>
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
            });
        });
    });

    public static IDocument WorkerDues(WorkerDuesPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(20);
            page.DefaultTextStyle(style => style.FontFamily(ArabicFont).FontSize(10));
            page.Content().Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text(model.Company.Name).FontSize(16).SemiBold().FontColor(Colors.Green.Darken3);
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
                    text.Span($"العامل: {model.EmployeeName} · من {model.From:yyyy-MM-dd} إلى {model.To:yyyy-MM-dd}")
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
                            header.Cell().Background(Colors.Grey.Lighten3).Padding(5).Text(text =>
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
                            text.Span(row.QtyGood.ToString("N0")).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(text =>
                            text.Span(row.Rate.ToString("N2")).DirectionFromRightToLeft());
                        table.Cell().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(text =>
                            text.Span(row.Wage.ToString("N2")).DirectionFromRightToLeft());
                    }
                });

                column.Item().PaddingTop(10).AlignLeft().Text(text =>
                    text.Span($"الإجمالي: {model.Total:N2}").FontSize(12).Bold().DirectionFromRightToLeft());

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
public sealed record SettlementPrintModel(CompanyHeader Company, string EmployeeName, string HireDate,
    DateOnly Date, string BaseSalary, string LeaveDays, string LeaveValue, string LoanRemaining,
    string Bonuses, string Penalties, string OtherDeduction, string Net);

/// <summary>مخالصة نهاية الخدمة A4 بسند وتوقيع.</summary>
public static class SettlementPrints
{
    public static IDocument EndOfService(SettlementPrintModel model) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(24);
            page.DefaultTextStyle(style => style.FontFamily(ProductionPrints.ArabicFont).FontSize(11));
            page.Content().Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text(model.Company.Name).FontSize(16).SemiBold().FontColor(Colors.Green.Darken3);
                        col.Item().Text(model.Company.Address).FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                    row.ConstantItem(220).Column(col =>
                    {
                        col.Item().AlignLeft().Text("مخالصة نهاية خدمة").FontSize(14).Bold();
                        col.Item().AlignLeft().Text($"{model.Date:yyyy-MM-dd}").FontSize(9)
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
                    Row($"بدل إجازات ({model.LeaveDays} يوم)", model.LeaveValue);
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
            page.Size(PageSizes.A4);
            page.Margin(12, Unit.Millimetre);
            page.DefaultTextStyle(style => style.FontFamily(ProductionPrints.ArabicFont).FontSize(11));

            page.Header().Column(header =>
            {
                header.Item().Row(row =>
                {
                    // شعار الورشة: مربع بلون العلامة + الاسم — بدل صورة الشعار لو مش مرفوعة.
                    row.ConstantItem(16).Height(16).Background(Colors.Green.Darken3);
                    row.ConstantItem(8);
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text(model.Company.Name).FontSize(16).Bold().FontColor(Colors.Green.Darken3);
                        col.Item().Text(model.Company.Address).FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                    row.ConstantItem(180).Column(col =>
                    {
                        col.Item().AlignLeft().Text("ورقة تشغيل").FontSize(15).Bold();
                        col.Item().AlignLeft().Text(model.OrderNumber).FontSize(11).SemiBold()
                            .FontColor(Colors.Green.Darken3);
                        col.Item().AlignLeft().Text($"طُبعت {model.PrintedOn:yyyy-MM-dd}").FontSize(9)
                            .FontColor(Colors.Grey.Darken2);
                    });
                });

                header.Item().PaddingTop(8).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
            });

            page.Content().PaddingVertical(10).Column(column =>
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
                        .Text($"الكمية: {model.Qty}").FontSize(12).Bold();
                    row.ConstantItem(6);
                    row.RelativeItem().Border(1).BorderColor(Colors.Grey.Lighten1).Padding(8)
                        .Text($"اتسلّم: {model.Delivered}").FontSize(12).Bold();
                    row.ConstantItem(6);
                    row.RelativeItem().Border(1).BorderColor(Colors.Grey.Lighten1).Padding(8)
                        .Text($"المتبقي: {model.Remaining}").FontSize(12).Bold().FontColor(Colors.Green.Darken3);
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
                        head.Cell().Background(Colors.Grey.Lighten3).Padding(7)
                            .Text("المرحلة").FontSize(11).SemiBold();
                        head.Cell().Background(Colors.Grey.Lighten3).Padding(7)
                            .Text("المكتمل").FontSize(11).SemiBold();
                        head.Cell().Background(Colors.Grey.Lighten3).Padding(7)
                            .Text("المتبقي").FontSize(11).SemiBold();
                        head.Cell().Background(Colors.Grey.Lighten3).Padding(7)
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
                        "الورقة دي بتتطبع من نظام علام ERP — أي تعديل بعد الطباعة يتسجل في سجل التغييرات.")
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
