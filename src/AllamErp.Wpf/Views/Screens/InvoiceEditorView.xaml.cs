using AllamErp.Wpf.Controls;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AllamErp.Wpf.Theme;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class InvoiceEditorView : UserControl
{
    private readonly InvoiceEditorViewModel _viewModel;

    public InvoiceEditorView(InvoiceEditorViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        PlayEnter();
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(InvoiceEditorView));
    }

    /// <summary>
    /// دخول المحرر: سبرينج A (260ms، من غير تجاوز) — شفافية وإزاحة 12px بس،
    /// فمفيش re-layout. لو «تقليل الحركة» مفعّل أو الجهاز بطيء، المحرك بيرجع
    /// لمدد v6 (90/140/220) بنفس الشكل من غير أي تغيير هنا.
    /// </summary>
    private void PlayEnter()
    {
        if (!IsLoaded || EditorSheet is null) return;

        EditorSheet.Opacity = 0;
        if (EditorSheet.RenderTransform is not TranslateTransform slide)
        {
            slide = new TranslateTransform();
            EditorSheet.RenderTransform = slide;
        }
        slide.Y = MotionTokens.ScreenOffsetPx;

        SpringMotion.Attach(EditorSheet, SpringProperty.Opacity, 1, SpringProfile.Surface);
        SpringMotion.Attach(EditorSheet, SpringProperty.TranslateY, 0, SpringProfile.Surface);
    }

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
        EntranceMotion.Play(this);
    
    }
}
