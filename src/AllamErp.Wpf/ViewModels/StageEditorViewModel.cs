using System.Collections.ObjectModel;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// شاشة إضافة/تعديل مرحلة إنتاج (قص، خياطة، تشطيب…). المراحل كانت بتتعمل في التهيئة الأولية بس.
/// سعر القطعة مش هنا — بيتسجل لكل عامل في شاشة أسعار القطعة.
/// </summary>
public sealed partial class StageEditorViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly ProductionStageService _stages;
    private int? _stageId;

    public StageEditorViewModel(ProductionStageService stages) => _stages = stages;

    [ObservableProperty] private string title = "مرحلة جديدة";
    [ObservableProperty] private string name = string.Empty;
    [ObservableProperty] private string sortOrder = "10";
    [ObservableProperty] private string departmentKey = string.Empty;
    [ObservableProperty] private string defaultPieceRate = "0";
    [ObservableProperty] private bool isActive = true;
    [ObservableProperty] private string? message;
    /// <summary>
    /// اسم الحقل اللي سبب آخر رسالة خطأ — <see cref="Controls.ErrorFocus"/> بيرجّع التركيز عليه.
    /// بيتحط عند كل فحص بيخص حقل بعينه، وبيتفضّى مع بداية كل حفظ.
    /// </summary>
    public string? ErrorFieldName { get; private set; }

    [ObservableProperty] private bool isBusy;

    public event EventHandler? Saved;

    /// <summary>أقسام المصنع اللي المرحلة ممكن تتبعها (فاضي = مرحلة عامة).</summary>
    public ObservableCollection<(string Key, string Label)> Departments { get; } = new(new[]
    {
        (string.Empty, "عامة"),
        (AllamErp.Domain.Entities.Departments.Sewing, "خياطة"),
        (AllamErp.Domain.Entities.Departments.Silk, "سلك سكرين"),
        (AllamErp.Domain.Entities.Departments.Dtf, "DTF"),
        (AllamErp.Domain.Entities.Departments.Sub, "سبليميشن")
    });

    public async Task LoadAsync(int? stageId, CancellationToken cancellationToken = default)
    {
        _stageId = stageId;
        Title = stageId is null ? "مرحلة جديدة" : "تعديل مرحلة";
        if (stageId is null) return;

        var stages = await _stages.ListAsync(cancellationToken);
        var stage = stages.FirstOrDefault(s => s.Id == stageId.Value);
        if (stage is null) { Message = "المرحلة غير موجودة."; return; }

        Name = stage.Name;
        SortOrder = stage.SortOrder.ToString(System.Globalization.CultureInfo.InvariantCulture);
        IsActive = stage.IsActive;
        DepartmentKey = stage.DepartmentKey ?? string.Empty;
        DefaultPieceRate = stage.DefaultPieceRate.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        Message = null;
        ErrorFieldName = null;
        try
        {
            if (!AllamErp.Shared.ArabicInput.TryInt(SortOrder, out var order))
            {
                ErrorFieldName = "ترتيب المرحلة";
                Message = "الترتيب مش رقم صحيح.";
                return;
            }

            if (!AllamErp.Shared.ArabicInput.TryNumber(DefaultPieceRate, out var rate))
            {
                ErrorFieldName = "سعر القطعة";
                Message = "سعر القطعة مش رقم صحيح.";
                return;
            }

            var draft = new StageDraft(Name, order, IsActive, DepartmentKey, rate);
            var result = _stageId is null
                ? await _stages.CreateAsync(draft)
                : await _stages.UpdateAsync(_stageId.Value, draft);

            if (result.IsFailure) { Message = result.Error.Message; return; }
            Saved?.Invoke(this, EventArgs.Empty);
        }
        finally { IsBusy = false; }
    }
}
