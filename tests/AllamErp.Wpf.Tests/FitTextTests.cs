using System;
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
/// كل الاختبارات على ثريد STA (عناصر WPF مابتتبنيش غير عليه).
/// </summary>
public sealed class FitTextTests
{
    /// <summary>يحط النص على مضيف ثابت العرض ويخطّطه — عشان ActualWidth يبقى عرض النص زي الشاشة.</summary>
    private static void Layout(TextBlock text, Border host)
    {
        if (ReferenceEquals(host.Child, text)) host.Child = null;
        host.Child = text;
        host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        host.Arrange(new Rect(new Point(0, 0), host.DesiredSize));
        host.UpdateLayout();
    }

    [Fact]
    public void Growing_counter_text_never_shrinks_below_the_original_floor()
    {
        UiTestThread.Run(() =>
        {
            var host = new Border();
            var text = new TextBlock { FontSize = 44, Text = "0.00" };
            FitText.SetOn(text, true);
            Layout(text, host);

            // نفس اللي بيحصل في العدّاد: نص أطول كل خطوة، والتصغير بيتحسب قبل ما الليّاوت يلحق.
            foreach (var value in new[] { "5,507.62", "18,204.10", "31,004.55", "45,896.80" })
            {
                text.Text = value;
                Layout(text, host);

                text.FontSize.Should().BeGreaterThanOrEqualTo(44 * 0.7 - 0.1,
                    "الأرضية محسوبة من الحجم الأصلي 44، مش من الحجم الحالي");
            }
        });
    }

    [Fact]
    public void The_real_counter_sequence_of_24_steps_keeps_the_number_visible()
    {
        // نفس سيناريو TangibleMotion.CountUp بالحرف: ٢٤ خطوة، والنص بيتغيّر قبل ما الليّاوت
        // يلحق العرض الجديد — ده اللي كان بيصفّر الخط. الرقم لازم يفضل مقروء بعدها.
        UiTestThread.Run(() =>
        {
            var host = new Border();
            var text = new TextBlock { FontSize = 44, Text = "0.00" };
            FitText.SetOn(text, true);
            Layout(text, host);

            const double target = 45896.80;
            for (var step = 1; step <= 24; step++)
            {
                var eased = 1 - Math.Pow(1 - step / 24d, 3);
                text.Text = (target * eased).ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
                Layout(text, host);
            }

            text.FontSize.Should().BeGreaterThan(10, "الخط كان بيوصل صفر بعد ٢٤ خطوة، والرقم بيختفي تمامًا");
            text.FontSize.Should().BeGreaterThanOrEqualTo(44 * 0.7 - 0.1);
            text.Text.Should().Be("45,896.80");
        });
    }

    [Fact]
    public void Fitting_text_recovers_the_original_size_when_it_fits_again()
    {
        UiTestThread.Run(() =>
        {
            var host = new Border();
            var text = new TextBlock { FontSize = 44, Text = "45,896.80" };
            FitText.SetOn(text, true);
            Layout(text, host);
            FitText.Fit(text);

            // نص قصير في عرض واسع: الخط بيرجع لحجمه الأصلي، مش بيفضل على أصغر حجم وصله.
            text.Text = "1";
            Layout(text, host);
            FitText.Fit(text);

            text.FontSize.Should().BeApproximately(44, 0.2);
        });
    }
}
