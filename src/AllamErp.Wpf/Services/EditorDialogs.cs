using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Services;

/// <summary>
/// محرر الصنف. الشاشات بتعتمد على العقد ده بدل ما تنادي App.Services بنفسها، فالمحرر
/// بيتفتح بنفس الطريقة في التطبيق وأي مضيف تاني (أداة اللقطات) — App.Services كان بيرمي
/// InvalidCastException «Unable to cast System.Windows.Application to AllamErp.Wpf.App».
/// </summary>
public interface IItemEditorDialog
{
    /// <summary>true = الصنف اتحفظ. itemId فاضي = صنف جديد.</summary>
    bool? Show(int? itemId);
}

/// <summary>محرر الطرف (مورد أو عميل) — نفس الفكرة: عقد بدل الاعتماد على الـApp static.</summary>
public interface ISupplierEditorDialog
{
    /// <summary>true = الطرف اتحفظ. partyId فاضي = طرف جديد. kind = supplier أو customer.</summary>
    bool? Show(int? partyId, string kind = "supplier");
}

/// <summary>
/// المحرر بيتفتح في نطاق (scope) خاص بيه: الـViewModel محتاج خدمات Scoped (قاعدة البيانات)،
/// والحل من الجذر بيرمي «Cannot resolve scoped service from root provider».
/// </summary>
public sealed class ItemEditorDialog : IItemEditorDialog
{
    private readonly IServiceScopeFactory _scopes;

    public ItemEditorDialog(IServiceScopeFactory scopes) => _scopes = scopes;

    public bool? Show(int? itemId)
    {
        using var scope = _scopes.CreateScope();
        return ItemEditorWindow.ShowEditor(scope.ServiceProvider.GetRequiredService<ItemEditorViewModel>(), itemId);
    }
}

/// <inheritdoc cref="ItemEditorDialog"/>
public sealed class SupplierEditorDialog : ISupplierEditorDialog
{
    private readonly IServiceScopeFactory _scopes;

    public SupplierEditorDialog(IServiceScopeFactory scopes) => _scopes = scopes;

    public bool? Show(int? partyId, string kind = "supplier")
    {
        using var scope = _scopes.CreateScope();
        return SupplierEditorWindow.ShowEditor(
            scope.ServiceProvider.GetRequiredService<SupplierEditorViewModel>(), partyId, kind);
    }
}
