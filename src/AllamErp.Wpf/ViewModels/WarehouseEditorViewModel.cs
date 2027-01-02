using System.Collections.ObjectModel;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>اختيار مخزن أب في شاشة المخزن.</summary>
public sealed record WarehouseParentOption(int? Id, string Label) { public override string ToString() => Label; }

/// <summary>شاشة إضافة/تعديل مخزن — المخازن كانت بتتعمل في التهيئة الأولية بس.</summary>
public sealed partial class WarehouseEditorViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly WarehouseService _warehouses;
    private int? _warehouseId;

    public WarehouseEditorViewModel(WarehouseService warehouses) => _warehouses = warehouses;

    public ObservableCollection<(string Key, string Label)> Kinds { get; } = new(WarehouseService.Kinds);
    public ObservableCollection<WarehouseParentOption> Parents { get; } = new();

    [ObservableProperty] private string title = "مخزن جديد";
    [ObservableProperty] private string code = string.Empty;
    [ObservableProperty] private string nameAr = string.Empty;
    [ObservableProperty] private string kind = WarehouseKinds.Central;
    [ObservableProperty] private WarehouseParentOption? selectedParent;
    [ObservableProperty] private string responsibleName = string.Empty;
    [ObservableProperty] private string? message;
    /// <summary>
    /// اسم الحقل اللي سبب آخر رسالة خطأ — <see cref="Controls.ErrorFocus"/> بيرجّع التركيز عليه.
    /// بيتحط عند كل فحص بيخص حقل بعينه، وبيتفضّى مع بداية كل حفظ.
    /// </summary>
    public string? ErrorFieldName { get; private set; }

    [ObservableProperty] private bool isBusy;

    public event EventHandler? Saved;

    public async Task LoadAsync(int? warehouseId, CancellationToken cancellationToken = default)
    {
        _warehouseId = warehouseId;
        Title = warehouseId is null ? "مخزن جديد" : "تعديل مخزن";

        Parents.Clear();
        Parents.Add(new WarehouseParentOption(null, "بدون مخزن أب"));
        foreach (var warehouse in await _warehouses.ListAsync(cancellationToken))
        {
            if (warehouseId is not null && warehouse.Id == warehouseId.Value) continue;
            Parents.Add(new WarehouseParentOption(warehouse.Id, warehouse.Code + " — " + warehouse.NameAr));
        }
        SelectedParent = Parents[0];

        if (warehouseId is null) return;

        var current = await _warehouses.FindAsync(warehouseId.Value, cancellationToken);
        if (current is null) { Message = "المخزن غير موجود."; return; }

        Code = current.Code;
        NameAr = current.NameAr;
        Kind = current.Kind;
        SelectedParent = Parents.FirstOrDefault(p => p.Id == current.ParentWarehouseId) ?? Parents[0];
        ResponsibleName = current.ResponsibleName ?? string.Empty;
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
            var draft = new WarehouseDraft(Code, NameAr, Kind, SelectedParent?.Id, null, ResponsibleName);
            var result = _warehouseId is null
                ? await _warehouses.CreateAsync(draft)
                : await _warehouses.UpdateAsync(_warehouseId.Value, draft);

            if (result.IsFailure) { Message = result.Error.Message; return; }
            Saved?.Invoke(this, EventArgs.Empty);
        }
        finally { IsBusy = false; }
    }
}
