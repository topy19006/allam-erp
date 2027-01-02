using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>تصنيف صنف في القائمة المنسدلة.</summary>
public sealed record ItemCategoryOption(int? Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// شاشة إضافة/تعديل صنف. قبل كده الأصناف كانت بتتضاف باستيراد Excel بس، ومكانش فيه أي
/// طريقة لتعديل اسم أو وحدة أو سعر من البرنامج. الحفظ بيمشي على ItemService، وده بيسجل
/// أي تغيير في سعر البيع أو التكلفة في سجل تغيير الأسعار.
/// </summary>
public sealed partial class ItemEditorViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly ItemService _items;
    private int? _itemId;

    public ItemEditorViewModel(ItemService items) => _items = items;

    public ObservableCollection<ItemCategoryOption> Categories { get; } = new();

    [ObservableProperty] private string title = "صنف جديد";
    [ObservableProperty] private string sku = string.Empty;
    [ObservableProperty] private string name = string.Empty;
    [ObservableProperty] private string nameEn = string.Empty;
    [ObservableProperty] private string baseUnit = "متر";
    [ObservableProperty] private ItemCategoryOption? selectedCategory;
    [ObservableProperty] private string salePrice = "0";
    [ObservableProperty] private string minQty = "0";
    [ObservableProperty] private string avgCost = "0";
    [ObservableProperty] private string changeReason = string.Empty;
    [ObservableProperty] private bool isActive = true;
    [ObservableProperty] private string? message;
    /// <summary>
    /// اسم الحقل اللي سبب آخر رسالة خطأ — <see cref="Controls.ErrorFocus"/> بيرجّع التركيز عليه.
    /// بيتحط عند كل فحص بيخص حقل بعينه، وبيتفضّى مع بداية كل حفظ.
    /// </summary>
    public string? ErrorFieldName { get; private set; }

    [ObservableProperty] private bool isBusy;

    /// <summary>الشاشة بتقفل لما الحفظ ينجح — النافذة بتسمع الحدث ده.</summary>
    public event EventHandler? Saved;

    public async Task LoadAsync(int? itemId, CancellationToken cancellationToken = default)
    {
        _itemId = itemId;
        Title = itemId is null ? "صنف جديد" : "تعديل صنف";

        Categories.Clear();
        Categories.Add(new ItemCategoryOption(null, "بدون تصنيف"));
        foreach (var category in await _items.CategoriesAsync(cancellationToken))
            Categories.Add(new ItemCategoryOption(category.Id, category.Name));
        SelectedCategory = Categories[0];

        if (itemId is null) return;

        var item = await _items.FindAsync(itemId.Value, cancellationToken);
        if (item is null)
        {
            Message = "الصنف غير موجود.";
            return;
        }

        Sku = item.Sku;
        Name = item.Name;
        NameEn = item.NameEn ?? string.Empty;
        BaseUnit = item.BaseUnit ?? string.Empty;
        SalePrice = item.SalePrice.ToString("0.####", CultureInfo.InvariantCulture);
        MinQty = item.MinQty.ToString("0.####", CultureInfo.InvariantCulture);
        AvgCost = item.AvgCost.ToString("0.####", CultureInfo.InvariantCulture);
        IsActive = item.IsActive;
        SelectedCategory = Categories.FirstOrDefault(c => c.Id == item.CategoryId) ?? Categories[0];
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
            // السعر والتكلفة مش من عيلة «الفاضي = صفر»: التكلفة صفر بتغذّي تقارير التكلفة بأرقام غلط.
            if (!ArabicInput.TryRequiredNumber(SalePrice, out var sale))
            {
                ErrorFieldName = "سعر البيع";
                Message = string.IsNullOrWhiteSpace(SalePrice) ? "اكتب سعر البيع." : "سعر البيع مش رقم صحيح.";
                return;
            }

            // حد الطلب: الفاضي هنا معناه «مفيش حد أدنى»، فصفر مقبول.
            if (!ArabicInput.TryNumber(MinQty, out var min))
            {
                ErrorFieldName = "حد الطلب";
                Message = "حد الطلب مش رقم صحيح.";
                return;
            }

            if (!ArabicInput.TryRequiredNumber(AvgCost, out var cost))
            {
                ErrorFieldName = "متوسط التكلفة";
                Message = string.IsNullOrWhiteSpace(AvgCost) ? "اكتب متوسط التكلفة." : "متوسط التكلفة مش رقم صحيح.";
                return;
            }

            var draft = new ItemDraft(Sku, Name, NameEn, BaseUnit, SelectedCategory?.Id,
                sale, min, cost, IsActive,
                string.IsNullOrWhiteSpace(ChangeReason) ? null : ChangeReason.Trim());

            var result = _itemId is null
                ? await _items.CreateAsync(draft)
                : await _items.UpdateAsync(_itemId.Value, draft);

            // سعر بيع تحت التكلفة: رفض افتراضي، وتجاوز صريح بعد ما المستخدم يقرا الفرق.
            // نفس حوار شاشة الأسعار — الرفض من غير حوار بيقفل طريق المستخدم.
            if (result.IsFailure && result.Error.Code == "price.belowCost" && _itemId is not null)
            {
                var proceed = await Views.ConfirmDialog.AskAsync(null, "سعر بيع تحت التكلفة",
                    result.Error.Message + "\n\nتحفظ الصنف بالسعر ده برضه؟", "أعرف، كمّل", danger: true);
                if (!proceed)
                {
                    Message = result.Error.Message;
                    return;
                }

                result = await _items.UpdateAsync(_itemId.Value, draft, allowBelowCost: true);
            }

            if (result.IsFailure)
            {
                Message = result.Error.Message;
                return;
            }

            Saved?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
