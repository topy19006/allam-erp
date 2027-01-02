using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>كارت أمر في لوحة المراحل.</summary>
public sealed record DtfOrderCard(
    int Id,
    string OrderNumber,
    string JobName,
    string Customer,
    string QtyText,
    string StageLabel,
    string ModeLabel,
    string QualityLabel,
    string MarginText,
    string MarginTone,
    string FilmText,
    bool IsLate,
    bool AwaitingApproval);

/// <summary>عمود مرحلة في لوحة DTF.</summary>
public sealed partial class DtfStageColumn : ObservableObject
{
    public DtfStageColumn(string stage, string label, string hint)
    {
        Stage = stage;
        Label = label;
        Hint = hint;
    }

    public string Stage { get; }
    public string Label { get; }
    public string Hint { get; }

    [ObservableProperty] private int count;
    [ObservableProperty] private bool isEmpty = true;

    public ObservableCollection<DtfOrderCard> Items { get; } = new();
}

public sealed record DtfMachineCardVm(string Key, string Title, string Detail, string Value, string Tone,
    bool UnderThreshold);

public sealed record DtfTodoRow(string Title, string Detail, string Tone, int? OrderId)
{
    /// <summary>البند مربوط بأمر — بيتفتح من اللوحة على طول.</summary>
    public bool HasOrder => OrderId is > 0;
}

/// <summary>
/// لوحة قسم DTF: أربع مراحل (تصميم معتمد ← طباعة الفيلم ← بودر وتحريض ← كبس)،
/// أوامر شغالة بمراحلها، كروت الطابعة والمكبس والحبر الأبيض تحت الحد، و«مطلوب منك».
/// كل الأرقام جاية من <see cref="DtfService"/> — مفيش حساب في الشاشة.
/// </summary>
public sealed partial class DtfViewModel : ObservableObject, IReloadableScreen
{
    private readonly DtfService _dtf;

    public DtfViewModel(DtfService dtf)
    {
        _dtf = dtf;
        StageColumns = new ObservableCollection<DtfStageColumn>
        {
            new(DtfStage.DesignApproved, "تصميم معتمد", "جاهز لطباعة الفيلم"),
            new(DtfStage.FilmPrinted, "طباعة الفيلم", "الفيلم مطبوع ومستني البودر"),
            new(DtfStage.PowderCured, "بودر وتحريض", "جاهز للكبس على القطعة"),
            new(DtfStage.Pressed, "كبس على القطعة", "خلص ومستني التسليم")
        };
    }

    public ObservableCollection<DtfStageColumn> StageColumns { get; }
    public ObservableCollection<DtfMachineCardVm> Machines { get; } = new();
    public ObservableCollection<DtfTodoRow> Todo { get; } = new();
    public ObservableCollection<DtfOrderCard> Orders { get; } = new();

    private readonly List<DtfOrderCard> _allOrders = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyOrderFilter();

    /// <summary>بحث محلي في قائمة أوامر DTF (رقم الأمر/الشغل/العميل) — من غير إعادة تحميل.</summary>
    private void ApplyOrderFilter() => AllamErp.Wpf.Services.LocalSearch.Apply(Orders, _allOrders, SearchText);

    [ObservableProperty] private string openOrders = "0";
    [ObservableProperty] private string awaitingApproval = "0";
    [ObservableProperty] private string inFilm = "0";
    [ObservableProperty] private string inPowder = "0";
    [ObservableProperty] private string inPress = "0";
    [ObservableProperty] private string averageMargin = "0.00";
    [ObservableProperty] private string openRevenue = "0.00";
    [ObservableProperty] private string openProfit = "0.00";
    [ObservableProperty] private string pressedToday = "0";
    [ObservableProperty] private string metersThisMonth = "0.0";
    [ObservableProperty] private string defaultModeLabel = OperationModes.TitleAr(OperationMode.PrintForOthers);
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";
    [ObservableProperty] private bool showTable;
    [ObservableProperty] private bool hasTodo;

    // ---------------- حالة التحميل (علامة متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة) ----------------

    private const int VisualDelayMs = 180;

    private int _loadDepth;
    private int _visualToken;
    private bool _hasLoadedOnce;
    private bool _showLoadingVisual;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    private void BeginLoadVisual()
    {
        if (++_loadDepth != 1) return;
        var token = ++_visualToken;
        _ = ShowLoadingVisualAfterDelayAsync(token);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && _loadDepth > 0) SetLoadingVisual(true);
    }

    private void EndLoadVisual(bool success)
    {
        if (--_loadDepth > 0) return;
        if (success) _hasLoadedOnce = true;
        _visualToken++;
        SetLoadingVisual(false);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        try
        {
            var board = await _dtf.GetBoardAsync();
            var kpis = board.Kpis;

            OpenOrders = kpis.OpenOrders.ToString("N0", CultureInfo.InvariantCulture);
            AwaitingApproval = kpis.AwaitingApproval.ToString("N0", CultureInfo.InvariantCulture);
            InFilm = kpis.InFilm.ToString("N0", CultureInfo.InvariantCulture);
            InPowder = kpis.InPowder.ToString("N0", CultureInfo.InvariantCulture);
            InPress = kpis.InPress.ToString("N0", CultureInfo.InvariantCulture);
            // تكلفة مش مسجّلة = «مش معروف» («—»)، مش هامش ١٠٠٪ ولا صفر (قاعدة MarginMath).
            AverageMargin = kpis.CostRecorded
                ? ArFormat.Number(kpis.AverageMarginPct, "N2") + "٪"
                : "—";
            OpenRevenue = MoneyFormat.Amount(kpis.OpenRevenue);
            OpenProfit = MoneyFormat.Amount(kpis.OpenProfit);
            PressedToday = kpis.PressedPiecesToday.ToString("N0", CultureInfo.InvariantCulture);
            MetersThisMonth = kpis.MetersThisMonth.ToString("N1", CultureInfo.InvariantCulture);
            DefaultModeLabel = OperationModes.TitleAr(board.Settings.DefaultMode);
            Subtitle = $"نوع التشغيل الافتراضي: {OperationModes.TitleAr(board.Settings.DefaultMode)} · " +
                       $"وضع الجودة الافتراضي: {DtfQualityMode.Label(board.Settings.DefaultQualityMode)}";

            foreach (var column in StageColumns)
            {
                var bucket = board.Stages.FirstOrDefault(s => s.Stage == column.Stage);
                column.Count = bucket?.Count ?? 0;
                column.Items.Clear();
                if (bucket is not null)
                {
                    foreach (var row in bucket.Orders)
                    {
                        column.Items.Add(new DtfOrderCard(row.Id, row.OrderNumber, row.JobName, row.CustomerName,
                            row.QtyRequired.ToString("N0", CultureInfo.InvariantCulture), row.StageLabel,
                            row.ModeLabel, row.QualityLabel,
                            ArFormat.Percent(row.MarginPct, "0.#"), row.MarginTone,
                            row.FilmLengthM.ToString("0.##", CultureInfo.InvariantCulture) + " م", row.IsLate,
                            row.Status == DtfStatus.Draft));
                    }
                }

                column.IsEmpty = column.Items.Count == 0;
            }

            Machines.Clear();
            foreach (var machine in board.Machines)
            {
                Machines.Add(new DtfMachineCardVm(machine.Key, machine.Title, machine.Detail, machine.Value,
                    machine.Tone, machine.UnderThreshold));
            }

            Todo.Clear();
            foreach (var item in board.Todo) Todo.Add(new DtfTodoRow(item.Title, item.Detail, item.Tone, item.OrderId));
            HasTodo = Todo.Count > 0;

            _allOrders.Clear();
            foreach (var row in await _dtf.ListAsync(null, null, null, 300))
            {
                _allOrders.Add(new DtfOrderCard(row.Id, row.OrderNumber, row.JobName, row.CustomerName,
                    row.QtyRequired.ToString("N0", CultureInfo.InvariantCulture), row.StageLabel, row.ModeLabel,
                    row.QualityLabel, ArFormat.Percent(row.MarginPct, "0.#"),
                    row.MarginTone, row.FilmLengthM.ToString("0.##", CultureInfo.InvariantCulture) + " م",
                    row.IsLate, row.Status == DtfStatus.Draft));
            }
            ApplyOrderFilter();

            if (string.IsNullOrEmpty(Message))
            {
                Message = $"{(kpis.OpenOrders).ToString("N0", CultureInfo.InvariantCulture)} أمر مفتوح · إيراد مفتوح {OpenRevenue} · ربح متوقع {OpenProfit}";
                MessageTone = "neutral";
            }
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "DTF");
            MessageTone = "danger";
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    public Task ReloadAsync() => LoadAsync();

    [RelayCommand]
    private void NewOrder() => ShellNavigation.Show("DtfOrder");

    [RelayCommand]
    private void OpenOrder(DtfOrderCard? card)
    {
        if (card is null) return;
        ScreenRequest.Set("DtfOrder", card.Id);
        ShellNavigation.Show("DtfOrder");
    }

    [RelayCommand]
    private void OpenTodo(DtfTodoRow? row)
    {
        if (row?.OrderId is not > 0) return;
        ScreenRequest.Set("DtfOrder", row.OrderId!.Value);
        ShellNavigation.Show("DtfOrder");
    }

    [RelayCommand]
    private async Task ApproveAsync(DtfOrderCard? card)
    {
        if (card is null) return;
        try
        {
            await _dtf.ApproveDesignAsync(card.Id);
            Message = $"تم اعتماد تصميم {card.OrderNumber} — الأمر دخل مرحلة طباعة الفيلم.";
            MessageTone = "success";
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "DTF");
            MessageTone = "danger";
        }
    }

    [RelayCommand]
    private async Task AdvanceAsync(DtfOrderCard? card)
    {
        if (card is null) return;
        try
        {
            var next = await _dtf.AdvanceStageAsync(card.Id);
            Message = $"{card.OrderNumber} اتنقل لمرحلة {DtfStage.Label(next)}.";
            MessageTone = "success";
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "DTF");
            MessageTone = "danger";
        }
    }

    [RelayCommand]
    private void ShowCards() => ShowTable = false;

    [RelayCommand]
    private void ShowTableMode() => ShowTable = true;

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
