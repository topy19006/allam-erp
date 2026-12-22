using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>One order card on the production board.</summary>
public sealed class KanbanCardItem
{
    private const double BarWidth = 132;

    public KanbanCardItem(KanbanCard card)
    {
        OrderNumber = card.OrderNumber;
        ProductName = string.IsNullOrWhiteSpace(card.ProductName) ? "بدون اسم صنف" : card.ProductName!;
        CustomerName = card.CustomerName;
        DepartmentLabel = card.Department == "printing" ? "طباعة" : "خياطة";
        DateLabel = card.DueDate.ToString("dd/MM", CultureInfo.InvariantCulture);
        QtyLabel = card.Qty.ToString("N0", CultureInfo.InvariantCulture);
        var percent = card.Qty <= 0 ? 0 : (int)Math.Round(100.0 * card.CompletedAtStage / card.Qty);
        Percent = Math.Clamp(percent, 0, 100);
        PercentLabel = ArFormat.Percent(Percent);
        BarFill = Math.Max(4, Math.Round(BarWidth * Percent / 100.0));
        IsOverdue = card.IsOverdue;
        DateBackground = card.IsOverdue ? "#F7E3DC" : "#EAF2ED";
        DateForeground = card.IsOverdue ? "#A84A32" : "#0B4A38";
        BarBrush = Percent >= 100 ? "#0B4A38" : Percent >= 50 ? "#1F6B4F" : "#B98A2E";
    }

    public string OrderNumber { get; }
    public string ProductName { get; }
    public string CustomerName { get; }
    public string DepartmentLabel { get; }
    public string DateLabel { get; }
    public string QtyLabel { get; }
    public string PercentLabel { get; }
    public int Percent { get; }
    public double BarFill { get; }
    public bool IsOverdue { get; }
    public string DateBackground { get; }
    public string DateForeground { get; }
    public string BarBrush { get; }
    public string ProgressText => $"{PercentLabel} · {QtyLabel}";
}

/// <summary>One column of the board.</summary>
public sealed class KanbanColumnItem
{
    public KanbanColumnItem(KanbanColumn column)
    {
        Title = column.Title;
        CountLabel = column.Cards.Count.ToString("N0", CultureInfo.InvariantCulture);
        IsReady = column.Key == "ready";
        DotBrush = IsReady ? "#2E8B57" : "#8C6420";
        Cards = new ObservableCollection<KanbanCardItem>(column.Cards.Select(c => new KanbanCardItem(c)));
        HasCards = Cards.Count > 0;
    }

    public string Title { get; }
    public string CountLabel { get; }
    public bool IsReady { get; }
    public bool HasCards { get; }
    public string DotBrush { get; }
    public ObservableCollection<KanbanCardItem> Cards { get; }
}

/// <summary>Production board: active orders grouped by the stage they stand at.</summary>
public sealed partial class ProductionViewModel : ObservableObject
{
    private static readonly string[] ArabicMonths =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
    };

    private readonly ProductionService _production;
    private readonly AllamErp.Shared.IClock _clock;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string activeCountLabel = "0";
    [ObservableProperty] private string activePiecesLabel = "0";
    [ObservableProperty] private string lateLabel = "0";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string monthLabel = string.Empty;
    [ObservableProperty] private string departmentFilter = "all";
    [ObservableProperty] private bool isAllDepartments = true;
    [ObservableProperty] private bool isPrintingOnly;
    [ObservableProperty] private bool isSewingOnly;

    public ProductionViewModel(ProductionService production, AllamErp.Shared.IClock clock)
    {
        _production = production;
        _clock = clock;
        var today = _clock.Today;
        MonthLabel = $"{ArabicMonths[today.Month - 1]} {today.Year.ToString(CultureInfo.InvariantCulture)}";
        Subtitle = "أوامر التشغيل حسب مرحلة العمل — اسحب الأمر بين المراحل لمتابعة التقدم.";
    }

    public ObservableCollection<KanbanColumnItem> Columns { get; } = new();

    /// <summary>شاشات الإنتاج اللي مش في القائمة الجانبية — كلها بتتوصل من هنا.</summary>
    public IReadOnlyList<AllamErp.Wpf.Navigation.SectionShortcut> Shortcuts { get; } = new[]
    {
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionOrderSheet", "ورقة التشغيل"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionDailyEntry", "التسجيل اليومي"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionLog", "سجل الإنتاج"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionSchedule", "جدول التشغيل"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionDelivery", "التسليم"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionWaste", "الهالك"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionVariance", "فروق التنفيذ"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionReopen", "إعادة فتح أمر"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionDistribution", "توزيع العمل"),
        new AllamErp.Wpf.Navigation.SectionShortcut("StagePayments", "دفعات المراحل")
    };

    [RelayCommand]
    private void OpenShortcut(AllamErp.Wpf.Navigation.SectionShortcut? shortcut)
    {
        if (shortcut is not null) AllamErp.Wpf.Navigation.ShellNavigation.Show(shortcut.Key);
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var board = await _production.KanbanAsync(DepartmentFilter);
            Columns.Clear();
            foreach (var column in board.Columns)
            {
                Columns.Add(new KanbanColumnItem(column));
            }

            ActiveCountLabel = board.ActiveOrders.ToString("N0", CultureInfo.InvariantCulture);
            ActivePiecesLabel = board.ActivePieces.ToString("N0", CultureInfo.InvariantCulture);
            LateLabel = board.LateOrders.ToString("N0", CultureInfo.InvariantCulture);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task FilterAsync(string department)
    {
        DepartmentFilter = department;
        IsAllDepartments = department == "all";
        IsPrintingOnly = department == "printing";
        IsSewingOnly = department == "sewing";
        await LoadAsync();
    }
}
