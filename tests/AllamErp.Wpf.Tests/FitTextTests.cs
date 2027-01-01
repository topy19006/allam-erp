using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.Controls;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// تصغير النص (FitText): الأرضية ٧٠٪ من الحجم **الأصلي**، مش من الحجم الحالي.
/// العيب اللي الاختبار ده بيقفله: عدّاد الأرقام بيغيّر نص الـTextBlock ٢٤ مرة وهو بيعدّ،
/// وكل تغيير كان بياخد الحجم الحالي كأقصى، فأرضية ٧٠٪ بتتنزّل معاه لحد ما الخط يوصل
/// صفر والنص يختفي — كارت «إجمالي المبيعات» في ملف الطرف كان بيطلع فاضي تمامًا.
/// </summary>
public sealed class FitTextTests
{
    private static void Layout(TextBlock text)
    {
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        text.Arrange(new Rect(new Point(0, 0), text.DesiredSize));
        text.UpdateLayout();
    }

    [Fact]
    public void Growing_counter_text_never_shrinks_below_the_original_floor()
    {
        var text = new TextBlock { FontSize = 44, Text = "0.00" };
        FitText.SetOn(text, true);
        Layout(text);

        // نفس اللي بيحصل في العدّاد: نص أطول كل خطوة، والتصغير بيتحسب قبل ما الليّاوت يلحق.
        foreach (var value in new[] { "5,507.62", "18,204.10", "31,004.55", "45,896.80" })
        {
            text.Text = value;
            Layout(text);

            text.FontSize.Should().BeGreaterThanOrEqualTo(44 * 0.7 - 0.1,
                "الأرضية محسوبة من الحجم الأصلي 44، مش من الحجم الحالي");
        }
    }

    [Fact]
    public void Fitting_text_recovers_the_original_size_when_it_fits_again()
    {
        var text = new TextBlock { FontSize = 44, Text = "45,896.80" };
        FitText.SetOn(text, true);
        Layout(text);
        FitText.Fit(text);

        // نص قصير في عرض واسع: الخط بيرجع لحجمه الأصلي، مش بيفضل على أصغر حجم وصله.
        text.Text = "1";
        Layout(text);
        FitText.Fit(text);

        text.FontSize.Should().BeApproximately(44, 0.2);
    }
}
