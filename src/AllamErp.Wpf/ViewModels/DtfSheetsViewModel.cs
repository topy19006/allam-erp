using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>صف شيت في جدول الشيتات.</summary>
public sealed record DtfSheetRowVm(int Id, string SheetNumber, string PrinterName, string QualityLabel,
    string StatusLabel, string StatusTone, string PlannedLength, string UsedLength, string SpoiledLength,
    string OrdersLabel, string PressedText, string LastWorkDate);

/// <summary>أمر معتمد ممكن يتحط على شيت — بيتحدد بمربع اختيار.</summary>
public sealed partial class DtfOrderPick : ObservableObject
{
    public DtfOrderPick(int id, string label, string qtyText)
    {
        Id = id;
        Label = label;
        QtyText = qtyText;
    }

    public int Id { get; }
    public string Label { get; }
    public string QtyText { get; }
    [ObservableProperty] private bool isSelected;
}

public sealed partial class DtfSheetsViewModel : ObservableObject, IReloadableScreen, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "CreateSheetCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly DtfService _dtf;

    public DtfSheetsViewModel(DtfService dtf)
    {
        _dtf = dtf;
        QualityOptions = new ObservableCollection<DtfOption>(DtfQualityMode.All
            .Select((q, index) => new DtfOption(index, DtfQualityMode.Label(q))));
        selectedQuality = QualityOptions.First(o => o.Id == 1);
    }

    public ObservableCollection<DtfSheetRowVm> Sheets { get; } = new();

    private readonly List<DtfSheetRowVm> _allSheets = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplySheetFilter();

    /// <summary>بحث محلي في شيتات DTF (رقم الشيت/الطابعة/الحالة) — من غير إعادة تحميل.</summary>
    private void ApplySheetFilter() => AllamErp.Wpf.Services.LocalSearch.Apply(Sheets, _allSheets, SearchText);
    public ObservableCollection<DtfOrderPick> OrderPicks { get; } = new();
    public ObservableCollection<DtfOption> Printers { get; } = new();
    public ObservableCollection<DtfOption> QualityOptions { get; }

    [ObservableProperty] private DtfOption? selectedPrinter;
    [ObservableProperty] private DtfOption? selectedQuality;
    [ObservableProperty] private DtfSheetRowVm? selectedSheet;

    [ObservableProperty] private string workDate = string.Empty;
    [ObservableProperty] private string metersPrinted = string.Empty;
    [ObservableProperty] private string metersSpoiled = string.Empty;
    [ObservableProperty] private string cmykMl = string.Empty;
    [ObservableProperty] private string whiteMl = string.Empty;
    [ObservableProperty] private string powderOut = string.Empty;
    [ObservableProperty] private string powderReturned = string.Empty;
    [ObservableProperty] private string curingMinutes = string.Empty;
    [ObservableProperty] private string pressedGood = string.Empty;
    [ObservableProperty] private string pressedDefect = string.Empty;
    [ObservableProperty] private string spoilReason = string.Empty;
    [ObservableProperty] private bool issueMaterials = true;

    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";
    [ObservableProperty] private bool hasOrdersToPick;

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
            WorkDate = DateTime.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

            Printers.Clear();
            foreach (var printer in await _dtf.ListPrintersAsync())
                Printers.Add(new DtfOption(printer.Id, printer.Name));
            SelectedPrinter = Printers.FirstOrDefault();

            OrderPicks.Clear();
            var approved = await _dtf.ListAsync(null, null, DtfStatus.Approved, 100);
            foreach (var order in approved)
            {
                OrderPicks.Add(new DtfOrderPick(order.Id,
                    $"{order.OrderNumber} · {order.JobName} · {order.CustomerName}",
                    order.QtyRequired.ToString("N0", CultureInfo.InvariantCulture)));
            }
            HasOrdersToPick = OrderPicks.Count > 0;

            _allSheets.Clear();
            foreach (var sheet in await _dtf.ListSheetsAsync())
            {
                _allSheets.Add(new DtfSheetRowVm(sheet.Id, sheet.SheetNumber, sheet.PrinterName,
                    sheet.QualityLabel, sheet.StatusLabel, ToneFor(sheet.Status),
                    sheet.PlannedLengthM.ToString("0.##", CultureInfo.InvariantCulture),
                    sheet.UsedLengthM.ToString("0.##", CultureInfo.InvariantCulture),
                    sheet.SpoiledLengthM.ToString("0.##", CultureInfo.InvariantCulture),
                    sheet.OrdersLabel,
                    ArFormat.Isolate($"{(sheet.PressedGoodQty).ToString("N0", CultureInfo.InvariantCulture)} / {(sheet.PressedDefectQty).ToString("N0", CultureInfo.InvariantCulture)}"),
                    sheet.LastWorkDate?.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture) ?? "—"));
            }
            ApplySheetFilter();

            if (string.IsNullOrEmpty(Message))
            {
                Message = Sheets.Count == 0
                    ? "مفيش شيتات لسه — اختار أوامر معتمدة واعمل شيت، وبعدها سجّل التشغيل الفعلي."
                    : $"{(Sheets.Count).ToString("N0", CultureInfo.InvariantCulture)} شيت مسجل.";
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

    private static string ToneFor(string status) => status switch
    {
        "done" => "success",
        "pressed" => "success",
        "cured" => "warning",
        "printed" => "warning",
        _ => "neutral"
    };

    public Task ReloadAsync() => LoadAsync();

    [RelayCommand]
    private async Task CreateSheetAsync()
    {
        try
        {
            var selected = OrderPicks.Where(p => p.IsSelected).Select(p => p.Id).ToList();
            var result = await _dtf.CreateSheetAsync(new DtfSheetRequest(selected, SelectedPrinter?.Id,
                SelectedQuality?.Id switch { 0 => DtfQualityMode.Draft, 2 => DtfQualityMode.High, _ => DtfQualityMode.Normal }));
            if (result.IsFailure)
            {
                Message = result.Error.Message;
                MessageTone = "danger";
                return;
            }

            Message = "اتعمل الشيت — سجّل الأمتار والحبر والكبس على الشيت ده.";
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
    private async Task RecordLogAsync()
    {
        if (SelectedSheet is null)
        {
            Message = "اختار شيت من الجدول الأول.";
            MessageTone = "warning";
            return;
        }

        try
        {
            if (!DtfInput.TryParseDate(WorkDate, out var workDate))
            {
                Message = $"تاريخ التشغيل ({WorkDate}) مش مفهوم — اكتبه 2026-12-31 أو 31/12/2026.";
                MessageTone = "danger";
                return;
            }

            // أرقام الورقة: النص اللي مش رقم كان بيتحوّل صفر وينزل في سجل التشغيل،
            // فورقة الورشة تقول «تم التسليم: 0» والرقم الحقيقي حاجة تانية.
            var fields = new (string Label, string? Text)[]
            {
                ("الأمتار المطبوعة", MetersPrinted), ("الأمتار التالفة", MetersSpoiled),
                ("CMYK (مل)", CmykMl), ("الأبيض (مل)", WhiteMl), ("البودرة الخارج", PowderOut),
                ("البودرة المرتجع", PowderReturned), ("زمن التثبيت (دقيقة)", CuringMinutes),
                ("المطبوع السليم", PressedGood), ("المطبوع التالف", PressedDefect)
            };
            var parsed = new decimal[fields.Length];
            for (var i = 0; i < fields.Length; i++)
            {
                if (!DtfInput.TryParse(fields[i].Text, out parsed[i]))
                {
                    Message = $"{fields[i].Label} «{fields[i].Text}» مش رقم — صحّحه قبل الحفظ.";
                    MessageTone = "danger";
                    return;
                }
            }

            var request = new DtfSheetLogRequest(
                workDate, parsed[0], parsed[1], parsed[2], parsed[3], parsed[4], parsed[5],
                parsed[6], (int)parsed[7], (int)parsed[8],
                string.IsNullOrWhiteSpace(SpoilReason) ? null : SpoilReason, null, IssueMaterials);

            var result = await _dtf.RecordSheetLogAsync(SelectedSheet.Id, request);
            if (result.IsFailure)
            {
                Message = result.Error.Message;
                MessageTone = "danger";
                return;
            }

            var log = result.Value;
            Message = log.IssuesCount > 0
                ? $"اتسجل التشغيل — {log.IssuesCount} سند صرف بتكلفة {MoneyFormat.Amount(log.IssuedCost)} دخلت في تكلفة الأوامر."
                : "اتسجل التشغيل — مفيش صرف خامات (الحبر والبودر والأمتار كانت أصفار أو الخامات مش مربوطة بأصناف).";
            MessageTone = log.IssuesCount > 0 ? "success" : "warning";
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "DTF");
            MessageTone = "danger";
        }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void OpenBoard() => ShellNavigation.Show("Dtf");

}
