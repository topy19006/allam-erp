using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class MoneyRowItem
{
    public MoneyRowItem(string name, decimal amount, bool bold = false)
    {
        Name = name;
        Amount = MoneyFormat.Amount(amount);
        Bold = bold;
    }

    public string Name { get; }
    public string Amount { get; }
    public bool Bold { get; }
}

/// <summary>الميزانية والتدفق النقدي وتقرير الضريبة وتكلفة المراكز.</summary>
public sealed partial class StatementsViewModel : ObservableObject
{
    private readonly FinancialStatementsService _statements;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string asOfText = string.Empty;
    [ObservableProperty] private string balanceState = "—";
    /// <summary>لافتة التحقق: بتظهر بس لما الميزانية مش متوازنة أو فيها بند بإشارة غلط.</summary>
    [ObservableProperty] private string integrityBanner = string.Empty;
    [ObservableProperty] private bool hasIntegrityWarning;
    [ObservableProperty] private string outputVat = "0";
    [ObservableProperty] private string inputVat = "0";
    [ObservableProperty] private string netVat = "0";
    [ObservableProperty] private string invoiceCount = "0";
    [ObservableProperty] private string billCount = "0";

    public StatementsViewModel(FinancialStatementsService statements, IClock clock)
    {
        _statements = statements;
        _clock = clock;
        AsOfText = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<MoneyRowItem> Assets { get; } = new();
    public ObservableCollection<MoneyRowItem> Liabilities { get; } = new();
    public ObservableCollection<MoneyRowItem> Equity { get; } = new();
    public ObservableCollection<MoneyRowItem> CashFlow { get; } = new();
    public ObservableCollection<MoneyRowItem> CostCenters { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var asOf = DateOnly.TryParseExact(AsOfText, AppDate.AcceptedFormats, out var parsed) ? parsed : _clock.Today;

            // الميزانية أول بلوك: بمجرد ما تجهز بنشيل السكيلتون، فالمستخدم بيشوف محتوى بدل
            // ما يستنى الأربع تقارير كلهم (التدفق النقدي والضريبة والمراكز بيكملوا بعدها).
            var sheet = await _statements.BalanceSheetAsync(asOf);
            Assets.Clear();
            foreach (var row in sheet.Assets.Rows) Assets.Add(new MoneyRowItem($"{row.Code} {row.Name}", row.Amount));
            Assets.Add(new MoneyRowItem("إجمالي الأصول", sheet.Assets.Total, true));

            Liabilities.Clear();
            foreach (var row in sheet.Liabilities.Rows) Liabilities.Add(new MoneyRowItem($"{row.Code} {row.Name}", row.Amount));
            Liabilities.Add(new MoneyRowItem("إجمالي الخصوم", sheet.Liabilities.Total, true));

            Equity.Clear();
            foreach (var row in sheet.Equity.Rows) Equity.Add(new MoneyRowItem($"{row.Code} {row.Name}", row.Amount));
            Equity.Add(new MoneyRowItem("صافي ربح الفترة", sheet.NetProfit));
            Equity.Add(new MoneyRowItem("إجمالي حقوق الملكية", sheet.Equity.Total, true));
            BalanceState = sheet.IsBalanced
                ? sheet.Issues.Count > 0 ? $"متوازنة · {sheet.Issues.Count} بند محتاج مراجعة" : "متوازنة"
                : "غير متوازنة — راجع القيود";
            IntegrityBanner = sheet.IntegrityMessage;
            HasIntegrityWarning = !string.IsNullOrWhiteSpace(sheet.IntegrityMessage);

            // أول بلوك جاهز: الشاشة تعرضه فورًا بدل سكيلتون فاضي.
            IsLoading = false;

            CashFlow.Clear();
            foreach (var row in await _statements.CashFlowAsync(asOf.Year))
            {
                CashFlow.Add(new MoneyRowItem($"{row.MonthTitle} · تشغيل", row.Operating));
                CashFlow.Add(new MoneyRowItem($"{row.MonthTitle} · استثمار", row.Investing));
                CashFlow.Add(new MoneyRowItem($"{row.MonthTitle} · تمويل", row.Financing));
                CashFlow.Add(new MoneyRowItem($"{row.MonthTitle} · رصيد آخر الشهر", row.Closing, true));
            }

            var monthStart = new DateOnly(asOf.Year, asOf.Month, 1);
            var vat = await _statements.VatReportAsync(monthStart, asOf);
            OutputVat = MoneyFormat.Amount(vat.OutputVat);
            InputVat = MoneyFormat.Amount(vat.InputVat);
            NetVat = MoneyFormat.Amount(vat.Payable);
            InvoiceCount = vat.InvoiceCount.ToString(CultureInfo.InvariantCulture);
            BillCount = vat.BillCount.ToString(CultureInfo.InvariantCulture);

            CostCenters.Clear();
            foreach (var row in await _statements.CostCenterReportAsync(monthStart, asOf))
            {
                CostCenters.Add(new MoneyRowItem($"{row.Name} (مصروفات {(row.Expenses).ToString("N2", CultureInfo.InvariantCulture)} · أجور {(row.Wages).ToString("N2", CultureInfo.InvariantCulture)})", row.Total));
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task ReloadAsync() => await LoadAsync();
}
