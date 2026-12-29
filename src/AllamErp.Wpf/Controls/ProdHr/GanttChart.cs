using System.Collections;
using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>سطر في الشريط الزمني: أمر ومرحلة، من يوم لكام يوم.</summary>
public sealed record GanttRowItem(string Label, string SubLabel, int Start, int Span, string Status, int DaysLate)
{
    public string StatusLabel => Status switch
    {
        "done" => "خلصت",
        "active" => "شغال",
        "late" => "متأخر",
        _ => "مخطط"
    };
}

/// <summary>يوم في رأس الشريط الزمني.</summary>
public sealed record GanttDayItem(string Label, bool IsToday, bool IsWeekend);

/// <summary>
/// جدول تشغيل زمني بالأيام: كل أمر ومرحلة شريط من يوم البداية لليوم النهاية،
/// مخطط رمادي، شغال أخضر، متأخر أحمر، مع خط النهارده.
/// </summary>
public sealed class GanttChart : Border
{
    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
        nameof(Rows), typeof(IEnumerable), typeof(GanttChart), new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty DaysProperty = DependencyProperty.Register(
        nameof(Days), typeof(IEnumerable), typeof(GanttChart), new PropertyMetadata(null, OnChanged));

    private readonly Grid _grid = new();
    private readonly StackPanel _empty = new();

    public GanttChart()
    {
        CornerRadius = new CornerRadius(12);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(0);
        SetResourceReference(BackgroundProperty, "CardBrush");
        SetResourceReference(BorderBrushProperty, "BorderBrushSofter");
        _empty.Children.Add(new TextBlock { Text = "مفيش مراحل في الفترة دي", FontSize = 12, Margin = new Thickness(18) });
        Child = _grid;
    }

    public IEnumerable? Rows { get => (IEnumerable?)GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
    public IEnumerable? Days { get => (IEnumerable?)GetValue(DaysProperty); set => SetValue(DaysProperty, value); }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not GanttChart chart) return;

        // الـViewModel بيعمل Clear() + Add() بعد الـbinding، فالقيمة نفسها مابتتغيّرش والـRebuild
        // مكانش بيتنادى تاني — الشريط الزمني كان بيفضل أبيض مع إن فيه مراحل. الاشتراك في
        // CollectionChanged بيعيد البناء مع كل تغيير في المحتوى.
        if (e.Property == RowsProperty)
        {
            if (e.OldValue is INotifyCollectionChanged oldRows) oldRows.CollectionChanged -= chart.OnRowsChanged;
            if (e.NewValue is INotifyCollectionChanged newRows) newRows.CollectionChanged += chart.OnRowsChanged;
        }
        else if (e.Property == DaysProperty)
        {
            if (e.OldValue is INotifyCollectionChanged oldDays) oldDays.CollectionChanged -= chart.OnDaysChanged;
            if (e.NewValue is INotifyCollectionChanged newDays) newDays.CollectionChanged += chart.OnDaysChanged;
        }

        chart.Rebuild();
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();
    private void OnDaysChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void Rebuild()
    {
        _grid.Children.Clear();
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();

        var days = Days?.Cast<GanttDayItem>().ToList() ?? new List<GanttDayItem>();
        var rows = Rows?.Cast<GanttRowItem>().ToList() ?? new List<GanttRowItem>();

        // مفيش أيام أو مفيش صفوف = حالة فاضية بالرسالة، مش كارت أبيض فاضي.
        if (days.Count == 0 || rows.Count == 0)
        {
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _grid.Children.Add(_empty);
            return;
        }

        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        foreach (var _ in days) _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var _ in rows) _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });

        var todayIndex = days.FindIndex(d => d.IsToday);

        // خلفية اليوم الحالي وشبكة الأيام
        for (var i = 0; i < days.Count; i++)
        {
            var column = new Border { BorderThickness = new Thickness(0.5, 0, 0, 0) };
            column.SetResourceReference(Border.BorderBrushProperty, "BorderBrushSofter");
            if (days[i].IsToday)
            {
                column.SetResourceReference(BackgroundProperty, "PrimarySoftBrush");
                column.Opacity = 0.7;
            }
            else if (days[i].IsWeekend)
            {
                column.SetResourceReference(BackgroundProperty, "Surface2Brush");
                column.Opacity = 0.55;
            }

            Grid.SetColumn(column, i + 1);
            Grid.SetRow(column, 0);
            Grid.SetRowSpan(column, rows.Count + 1);
            _grid.Children.Add(column);
        }

        var corner = new TextBlock
        {
            Text = "الأمر / المرحلة", FontSize = 11, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 8, 12, 8)
        };
        corner.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");
        Grid.SetColumn(corner, 0);
        Grid.SetRow(corner, 0);
        _grid.Children.Add(corner);

        for (var i = 0; i < days.Count; i++)
        {
            var label = new TextBlock
            {
                Text = days[i].Label, FontSize = 9.5, TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                FlowDirection = FlowDirection.LeftToRight
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, days[i].IsToday ? "PrimaryBrush" : "Ink4Brush");
            if (days[i].IsToday) label.FontWeight = FontWeights.Bold;
            Grid.SetColumn(label, i + 1);
            Grid.SetRow(label, 0);
            _grid.Children.Add(label);
        }

        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            var text = new StackPanel
            {
                Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 12, 0)
            };
            var order = new TextBlock { Text = row.Label, FontSize = 11.5, FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight };
            order.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            var stage = new TextBlock { Text = row.SubLabel, FontSize = 11, Margin = new Thickness(8, 0, 0, 0) };
            stage.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");
            text.Children.Add(order);
            text.Children.Add(stage);
            Grid.SetColumn(text, 0);
            Grid.SetRow(text, r + 1);
            _grid.Children.Add(text);

            var start = Math.Clamp(row.Start, 0, days.Count - 1);
            var span = Math.Clamp(row.Span, 1, days.Count - start);
            var bar = new Border
            {
                CornerRadius = new CornerRadius(6), Height = 16, Margin = new Thickness(2, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = $"{row.Label} {row.SubLabel} — {row.StatusLabel}"
            };
            bar.SetResourceReference(BackgroundProperty, row.Status switch
            {
                "done" => "PrimarySoftBrush",
                "active" => "PrimaryBrush",
                "late" => "DangerBrush",
                _ => "Surface3Brush"
            });
            if (row.Status == "late") bar.Opacity = 0.9;

            Grid.SetColumn(bar, start + 1);
            Grid.SetColumnSpan(bar, span);
            Grid.SetRow(bar, r + 1);
            _grid.Children.Add(bar);

            // تأخير الصف بيتحط جوّه عمود الأسماء كبادج، مش على الكانفس: قبل كده كان
            // في آخر عمود يوم بمحاذاة شمال فكان بيتقصّ ويطلع «منا» على طرف الشاشة.
            if (row.DaysLate > 0)
            {
                var late = new TextBlock
                {
                    Text = $"{row.DaysLate} يوم", FontSize = 9.5, FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
                };
                late.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
                text.Children.Add(late);
            }
        }

        if (todayIndex >= 0)
        {
            var line = new Border { Width = 2, HorizontalAlignment = HorizontalAlignment.Stretch };
            line.SetResourceReference(BackgroundProperty, "DangerBrush");
            line.Opacity = 0.65;
            Grid.SetColumn(line, todayIndex + 1);
            Grid.SetRow(line, 0);
            Grid.SetRowSpan(line, rows.Count + 1);
            _grid.Children.Add(line);
        }
    }

    public static string DayLabel(DateOnly date) => date.ToString("dd", CultureInfo.InvariantCulture);
}
