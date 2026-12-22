using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AllamErp.Application.Services;

namespace AllamErp.Wpf.Views;

/// <summary>
/// بند ١٤٦: سند التحصيل الموجود للشيك — عرض وطباعة بس.
/// مفيش محرر سند جديد هنا، عشان التحصيل بيرحّل قيده مرة واحدة ومحدش يعمل قيد تاني.
/// </summary>
public sealed class CollectionVoucherWindow : Window
{
    private CollectionVoucherWindow(ChequeCollectionEntry entry)
    {
        Title = $"سند تحصيل شيك {entry.ChequeNumber}";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        FlowDirection = FlowDirection.RightToLeft;
        SetResourceReference(BackgroundProperty, "CardBrush");
        SetResourceReference(FontFamilyProperty, "AppFont");
        Content = Build(entry);
    }

    public static void Show(ChequeCollectionEntry entry, Window? owner)
    {
        var window = new CollectionVoucherWindow(entry);
        if (owner is not null && !ReferenceEquals(owner, window)) window.Owner = owner;
        window.ShowDialog();
    }

    private static UIElement Build(ChequeCollectionEntry entry)
    {
        var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };

        var title = new TextBlock
        {
            Text = $"سند تحصيل شيك {entry.ChequeNumber}",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        panel.Children.Add(title);

        var meta = new TextBlock
        {
            Text = $"قيد رقم {entry.EntryNumber} · {entry.EntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}" +
                   (entry.IsPosted ? " · مرحّل" : " · غير مرحّل"),
            FontSize = 11.5,
            Margin = new Thickness(0, 6, 0, 0)
        };
        meta.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");
        panel.Children.Add(meta);

        if (!string.IsNullOrWhiteSpace(entry.Description))
        {
            var description = new TextBlock
            {
                Text = entry.Description,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            };
            description.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");
            panel.Children.Add(description);
        }

        var grid = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        for (var i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < entry.Lines.Count + 1; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        AddCell(grid, 0, 0, "الحساب", true);
        AddCell(grid, 0, 1, "مدين", true);
        AddCell(grid, 0, 2, "دائن", true);

        var totalDebit = 0m;
        var totalCredit = 0m;
        for (var index = 0; index < entry.Lines.Count; index++)
        {
            var line = entry.Lines[index];
            totalDebit += line.Debit;
            totalCredit += line.Credit;
            AddCell(grid, index + 1, 0, line.Account, false);
            AddCell(grid, index + 1, 1, line.Debit == 0m ? "—" : line.Debit.ToString("N2", CultureInfo.InvariantCulture), false);
            AddCell(grid, index + 1, 2, line.Credit == 0m ? "—" : line.Credit.ToString("N2", CultureInfo.InvariantCulture), false);
        }

        var totalRow = entry.Lines.Count + 1;
        AddCell(grid, totalRow, 0, "الإجمالي", true);
        AddCell(grid, totalRow, 1, totalDebit.ToString("N2", CultureInfo.InvariantCulture), true);
        AddCell(grid, totalRow, 2, totalCredit.ToString("N2", CultureInfo.InvariantCulture), true);
        panel.Children.Add(grid);

        var note = new TextBlock
        {
            Text = "ده القيد اللي اترحّل وقت التحصيل. مفيش سند تاني بيتعمل من الشيك.",
            FontSize = 11,
            Margin = new Thickness(0, 14, 0, 0)
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");
        panel.Children.Add(note);

        var close = new Button
        {
            Content = "إغلاق",
            MinWidth = 110,
            Height = 34,
            Margin = new Thickness(0, 16, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            IsCancel = true
        };
        if (System.Windows.Application.Current?.TryFindResource("SecondaryButton") is Style style) close.Style = style;
        panel.Children.Add(close);

        var window = new Window();
        close.Click += (_, _) => Window.GetWindow(close)?.Close();
        return panel;
    }

    private static void AddCell(Grid grid, int row, int column, string text, bool bold)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(0, 4, 8, 4),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, bold ? "InkBrush" : "SecondaryInkBrush");
        Grid.SetRow(block, row);
        Grid.SetColumn(block, column);
        grid.Children.Add(block);
    }
}
