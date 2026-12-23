using AllamErp.Application.Services;
using ClosedXML.Excel;

namespace AllamErp.Infrastructure.Services;

/// <summary>
/// القسم ٨ — بند ١٤٧: ملف تحويل بنكي للمرتبات بصيغة Excel يقبلها البنك:
/// صف لكل موظف بمبلغه ومرجعه ورقم المسير، مع صف إجمالي للمطابقة.
/// </summary>
public sealed class PayrollBankExportService
{
    public const string SheetName = "BankTransfers";

    /// <summary>بيكتب الملف على المسار ويرجع عدد الصفوف المدفوعة.</summary>
    public int Write(string path, IReadOnlyList<BankTransferRow> rows, string companyName, string? bankName = null)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("path is required", nameof(path));

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(SheetName);

        sheet.Cell(1, 1).Value = companyName;
        sheet.Cell(1, 1).Style.Font.Bold = true;
        sheet.Cell(1, 1).Style.Font.FontSize = 14;
        sheet.Range(1, 1, 1, 9).Merge();

        sheet.Cell(2, 1).Value = bankName is null ? "ملف تحويل رواتب" : $"ملف تحويل رواتب — {bankName}";
        sheet.Range(2, 1, 2, 9).Merge();

        var headers = new[]
        {
            "م", "كود الموظف", "اسم الموظف", "البنك", "رقم الحساب", "IBAN", "المبلغ", "المرجع", "الشهر"
        };

        for (var index = 0; index < headers.Length; index++)
            sheet.Cell(4, index + 1).Value = headers[index];

        var headerRange = sheet.Range(4, 1, 4, headers.Length);
        headerRange.Style.Font.Bold = true;
        headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8F0EC");
        headerRange.Style.Border.BottomBorder = XLBorderStyleValues.Thin;

        var row = 5;
        var total = 0m;
        for (var index = 0; index < rows.Count; index++)
        {
            var item = rows[index];
            sheet.Cell(row, 1).Value = index + 1;
            sheet.Cell(row, 2).Value = item.Code;
            sheet.Cell(row, 3).Value = item.Name;
            sheet.Cell(row, 4).Value = item.BankName ?? string.Empty;
            sheet.Cell(row, 5).Value = item.Account ?? string.Empty;
            sheet.Cell(row, 6).Value = item.Iban ?? string.Empty;
            sheet.Cell(row, 7).Value = item.Amount;
            sheet.Cell(row, 7).Style.NumberFormat.Format = "#,##0.00";
            sheet.Cell(row, 8).Value = item.Reference;
            sheet.Cell(row, 9).Value = item.Month;
            total += item.Amount;
            row++;
        }

        sheet.Cell(row, 3).Value = "الإجمالي";
        sheet.Cell(row, 3).Style.Font.Bold = true;
        sheet.Cell(row, 7).Value = total;
        sheet.Cell(row, 7).Style.Font.Bold = true;
        sheet.Cell(row, 7).Style.NumberFormat.Format = "#,##0.00";

        sheet.Cell(row + 2, 1).Value =
            "ملاحظة: الملف بيحتوي على بيانات رواتب — يتسلم للبنك فقط وممنوع تداوله داخل الشركة.";
        sheet.Range(row + 2, 1, row + 2, 9).Merge();
        sheet.Columns().AdjustToContents();

        workbook.SaveAs(path);
        return rows.Count;
    }
}
