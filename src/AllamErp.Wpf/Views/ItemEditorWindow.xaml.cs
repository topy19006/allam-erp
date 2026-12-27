using System.Windows;
using AllamErp.Wpf.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

/// <summary>
/// نافذة إضافة/تعديل صنف. بتتفتح من شاشة الأصناف (زر إضافة) ومن كارت الصنف (زر تعديل)،
/// وبترجع true لو الصنف اتحفظ عشان الشاشة اللي فتحتها تحدّث القائمة.
/// </summary>
public partial class ItemEditorWindow : Window
{
    private readonly ItemEditorViewModel _viewModel;

    public ItemEditorWindow(ItemEditorViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.Saved += OnSaved;
        Closed += (_, _) => _viewModel.Saved -= OnSaved;
    }

    private void OnSaved(object? sender, EventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    /// <summary>يفتح النافذة على صنف موجود أو صنف جديد، ويرجّع true لو اتحفظ.</summary>
    public static bool? ShowEditor(Window? owner, int? itemId)
    {
        var viewModel = App.Services.GetRequiredService<ItemEditorViewModel>();
        var window = new ItemEditorWindow(viewModel) { Owner = owner };
        AllamErp.Wpf.Services.UiTask.Run(async () => await viewModel.LoadAsync(itemId), nameof(ItemEditorWindow));
        return window.ShowDialog();
    }
}
