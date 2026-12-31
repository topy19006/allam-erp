using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AllamErp.Wpf.Theme;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class InvoiceView : UserControl
{
    /// <summary>إزاحة دخول المستند — نفس رقم ورقة الحركة (12px).</summary>
    private const double EnterOffset = MotionTokens.ScreenOffsetPx;

    private readonly InvoiceViewModel _viewModel;

    public InvoiceView(InvoiceViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>
    /// الفاتورة اللي الشاشة بتفتح عليها: طلب من شاشة المبيعات (<see cref="Navigation.ScreenRequest"/>)
    /// وإلا آخر فاتورة مسجلة.
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        _viewModel.PropertyChanged += OnViewModelChanged;
        PlayEnter();
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(InvoiceView));
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) =>
        _viewModel.PropertyChanged -= OnViewModelChanged;

    private async Task OnLoadedAsync()
    {
        var requested = AllamErp.Wpf.Navigation.ScreenRequest.Take("Invoice");
        await _viewModel.LoadAsync(requested);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // تبديل الفاتورة من المنتقي: المستند بيدخل سبرينج من جديد والأرقام بتمشي معاه
        if (e.PropertyName == nameof(InvoiceViewModel.SelectedInvoice)) PlayEnter();
    }

    /// <summary>
    /// دخول مستند الفاتورة: سبرينج A (260ms، من غير تجاوز) — شفافية وإزاحة 12px بس،
    /// فمفيش re-layout. لو «تقليل الحركة» مفعّل أو الجهاز بطيء، المحرك بيرجع لمدد v6
    /// (90/140/220) بنفس الشكل من غير أي تغيير هنا.
    /// </summary>
    private void PlayEnter()
    {
        if (!IsLoaded || InvoiceSheet is null) return;

        InvoiceSheet.Opacity = 0;
        var slide = SheetSlide();
        if (slide is not null) slide.Y = EnterOffset;

        SpringMotion.Attach(InvoiceSheet, SpringProperty.Opacity, 1, SpringProfile.Surface);
        SpringMotion.Attach(InvoiceSheet, SpringProperty.TranslateY, 0, SpringProfile.Surface);

        PlayPaidBar();
    }

    /// <summary>شريط التحصيل بيدخل من اليمين بـScaleX — transform بس، والعرض نفسه مربوط بالـViewModel.</summary>
    private void PlayPaidBar()
    {
        if (PaidBarFill is null || PaidBarScale is null) return;

        PaidBarScale.ScaleX = 0;
        SpringMotion.Attach(PaidBarFill, SpringProperty.ScaleX, 1, SpringProfile.Surface);
    }

    private TranslateTransform? SheetSlide()
    {
        if (InvoiceSheet.RenderTransform is TranslateTransform existing) return existing;

        var slide = new TranslateTransform();
        InvoiceSheet.RenderTransform = slide;
        return slide;
    }
}
