using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// بند ١٤٨: ترويسة طباعة موحّدة للتقارير — اسم الورشة، تاريخ الطباعة، اسم اللي طبع،
/// وسطر فوتر فيه رقم الصفحة. بتتحط فوق أي تقرير جوه الشاشة أو في ملف الطباعة.
/// </summary>
public sealed class ReportPrintHeader : Border
{
    public static readonly DependencyProperty CompanyNameProperty = DependencyProperty.Register(
        nameof(CompanyName), typeof(string), typeof(ReportPrintHeader),
        new PropertyMetadata("علام تكستايل", OnChanged));

    public static readonly DependencyProperty ReportTitleProperty = DependencyProperty.Register(
        nameof(ReportTitle), typeof(string), typeof(ReportPrintHeader), new PropertyMetadata(string.Empty, OnChanged));

    public static readonly DependencyProperty PrintedByProperty = DependencyProperty.Register(
        nameof(PrintedBy), typeof(string), typeof(ReportPrintHeader), new PropertyMetadata(string.Empty, OnChanged));

    public static readonly DependencyProperty PeriodTextProperty = DependencyProperty.Register(
        nameof(PeriodText), typeof(string), typeof(ReportPrintHeader), new PropertyMetadata(string.Empty, OnChanged));

    private readonly TextBlock _company = new();
    private readonly TextBlock _title = new();
    private readonly TextBlock _meta = new();

    public ReportPrintHeader()
    {
        Padding = new Thickness(14, 10, 14, 10);
        CornerRadius = new CornerRadius(10);
        BorderThickness = new Thickness(0, 0, 0, 1);
        SetResourceReference(BackgroundProperty, "Surface2Brush");
        SetResourceReference(BorderBrushProperty, "BorderBrushSofter");

        _company.FontSize = 14;
        _company.FontWeight = FontWeights.SemiBold;
        _company.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");

        _title.FontSize = 12.5;
        _title.Margin = new Thickness(0, 2, 0, 0);
        _title.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryBrush");

        _meta.FontSize = 11;
        _meta.Margin = new Thickness(0, 6, 0, 0);
        _meta.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");

        var panel = new StackPanel();
        panel.Children.Add(_company);
        panel.Children.Add(_title);
        panel.Children.Add(_meta);
        Child = panel;
        // رأس الطباعة للورق بس: «تاريخ الطباعة» معلومة مش صحيحة في اللحظة اللي المستخدم شايفها
        // على الشاشة. مسار الطباعة (QuestPDF + PrintVisual على Visual مبني لوحده) بيبني رأس
        // الورق بنفسه، فالإخفاء هنا مش بيأثر على أي مطبوع. أي شاشة عايزة تعرضه تقدر
        // تظهره بتحديد Visibility صريح.
        Visibility = Visibility.Collapsed;


        Refresh();
    }

    public string CompanyName { get => (string)GetValue(CompanyNameProperty); set => SetValue(CompanyNameProperty, value); }
    public string ReportTitle { get => (string)GetValue(ReportTitleProperty); set => SetValue(ReportTitleProperty, value); }
    public string PrintedBy { get => (string)GetValue(PrintedByProperty); set => SetValue(PrintedByProperty, value); }
    public string PeriodText { get => (string)GetValue(PeriodTextProperty); set => SetValue(PeriodTextProperty, value); }

    /// <summary>سطر الفوتر الموحّد: رقم الصفحة وتاريخ الطباعة.</summary>
    public static string Footer(int page, int pages, DateTime printedAt) =>
        $"صفحة {page} من {pages} · اطبع {AllamErp.Wpf.Formatting.ArFormat.Isolate(printedAt.ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture))}";

    /// <summary>
    /// تضمين LTR بمحرك العزل الموحّد (ArFormat.Isolate = U+202A…U+202C) — مش حروف العزل
    /// U+2066/U+2069 اللي كانت هنا: محرك نصوص WPF بيتجاهلها، فالتاريخ والوقت كانوا
    /// بيترتّبوا «05:25 28/12/2026» (الوقت قبل التاريخ) في هيدر الطباعة.
    /// </summary>

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        (d as ReportPrintHeader)?.Refresh();

    private void Refresh()
    {
        _company.Text = CompanyName;
        _title.Text = ReportTitle;
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(PeriodText)) parts.Add(PeriodText);
        // التاريخ ثم الوقت، والاتنين معزولين LTR جوه سطر عربي: من غير العزل الـbidi
        // بيرتّبهم «05:25 28/12/2026» — الوقت قبل التاريخ — على الورق.
        var stamp = DateTime.Now.ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        parts.Add("تاريخ الطباعة " + AllamErp.Wpf.Formatting.ArFormat.Isolate(stamp));
        if (!string.IsNullOrWhiteSpace(PrintedBy)) parts.Add("بواسطة " + PrintedBy);
        _meta.Text = string.Join(" · ", parts);
    }
}
