using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AllamErp.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

/// <summary>سطر واحد في نتايج البحث السريع.</summary>
public sealed record PaletteHit(string Kind, string Title, string Detail, string ScreenKey)
{
    public string Label => string.IsNullOrWhiteSpace(Detail)
        ? $"{Kind} · {Title}"
        : $"{Kind} · {Title} — {Detail}";
}

/// <summary>
/// بحث واحد لكل البرنامج على Ctrl+K: أصناف، عملاء، موردين، أوامر شراء، وشاشات.
/// بيدور وهو بتكتب، والأسهم بتنقل، وEnter بيفتح الشاشة اللي عليها الدور.
/// </summary>
public sealed class SearchPalette : Window
{
    private readonly IReadOnlyList<(string Key, string Title)> _screens;
    private readonly IServiceScopeFactory _scopes;
    private readonly Action<string> _navigate;
    private readonly TextBox _box = new();
    private readonly ListBox _list = new();
    private readonly TextBlock _hint = new();
    private CancellationTokenSource? _pending;

    public SearchPalette(IReadOnlyList<(string Key, string Title)> screens, IServiceScopeFactory scopes,
        Action<string> navigate)
    {
        _screens = screens;
        _scopes = scopes;
        _navigate = navigate;

        Title = "بحث في البرنامج";
        Width = 640;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.ToolWindow;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        FlowDirection = FlowDirection.RightToLeft;
        SetResourceReference(BackgroundProperty, "CardBrush");
        SetResourceReference(FontFamilyProperty, "AppFont");
        Content = Build();

        Loaded += (_, _) => _box.Focus();
        PreviewKeyDown += OnKeyDown;
        Closed += (_, _) => _pending?.Cancel();
    }

    /// <summary>نص البحث — بيتحدد من اللقطة عشان نتأكد إن البحث بيرجع نتايج.</summary>
    public string SearchText
    {
        get => _box.Text;
        set
        {
            _box.Text = value;
            _box.CaretIndex = value.Length;
        }
    }

    private UIElement Build()
    {
        var panel = new StackPanel { Margin = new Thickness(16, 14, 16, 12) };

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var icon = new TextBlock
        {
            Text = "\uE721",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 16,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");
        Grid.SetColumn(icon, 0);
        row.Children.Add(icon);

        _box.Height = 38;
        _box.FontSize = 15;
        _box.BorderThickness = new Thickness(0);
        _box.Background = Brushes.Transparent;
        _box.VerticalContentAlignment = VerticalAlignment.Center;
        _box.SetResourceReference(Control.ForegroundProperty, "InkBrush");
        _box.TextChanged += (_, _) => Queue();
        Grid.SetColumn(_box, 1);
        row.Children.Add(_box);
        panel.Children.Add(row);

        var divider = new Border { Height = 1, Margin = new Thickness(0, 10, 0, 8) };
        divider.SetResourceReference(BackgroundProperty, "BorderBrushSofter");
        panel.Children.Add(divider);

        _list.DisplayMemberPath = nameof(PaletteHit.Label);
        _list.BorderThickness = new Thickness(0);
        _list.Background = Brushes.Transparent;
        _list.MaxHeight = 380;
        _list.FontSize = 13;
        _list.SetResourceReference(Control.ForegroundProperty, "InkBrush");
        _list.MouseDoubleClick += (_, _) => Activate();
        panel.Children.Add(_list);

        _hint.Text = "اكتب اسم صنف أو عميل أو مورد أو أمر شراء أو شاشة…";
        _hint.FontSize = 11.5;
        _hint.Margin = new Thickness(0, 8, 0, 0);
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");
        panel.Children.Add(_hint);

        return panel;
    }

    private void Queue()
    {
        _pending?.Cancel();
        var cts = new CancellationTokenSource();
        _pending = cts;
        var term = _box.Text.Trim();
        _ = RunAsync(term, cts.Token);
    }

    private async Task RunAsync(string term, CancellationToken token)
    {
        var hits = new List<PaletteHit>();

        if (term.Length > 0)
        {
            // مفيش سقف على الشاشات: أي شاشة في البرنامج لازم تلاقيها من البحث.
            hits.AddRange(_screens
                .Where(s => s.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                            || s.Key.Contains(term, StringComparison.OrdinalIgnoreCase))

                .Select(s => new PaletteHit("شاشة", s.Title, string.Empty, s.Key)));
        }

        if (term.Length >= 2)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();

                var items = await db.Items.AsNoTracking()
                    .Where(i => !i.IsDeleted && (i.Name.Contains(term) || i.Sku.Contains(term)))
                    .OrderBy(i => i.Name).Take(5).Select(i => new { i.Name, i.Sku }).ToListAsync(token);
                hits.AddRange(items.Select(i => new PaletteHit("صنف", i.Name, i.Sku, "Items")));

                var customers = await db.Customers.AsNoTracking()
                    .Where(c => !c.IsDeleted && (c.Name.Contains(term) || c.Code.Contains(term)))
                    .OrderBy(c => c.Name).Take(4).Select(c => new { c.Name, c.Code }).ToListAsync(token);
                hits.AddRange(customers.Select(c => new PaletteHit("عميل", c.Name, c.Code, "Parties")));

                var suppliers = await db.Suppliers.AsNoTracking()
                    .Where(s => !s.IsDeleted && s.Name.Contains(term))
                    .OrderBy(s => s.Name).Take(3).Select(s => new { s.Name }).ToListAsync(token);
                hits.AddRange(suppliers.Select(s => new PaletteHit("مورد", s.Name, string.Empty, "Parties")));

                var orders = await db.PurchaseOrders.AsNoTracking()
                    .Where(o => !o.IsDeleted && o.PoNumber.Contains(term))
                    .OrderByDescending(o => o.Id).Take(3).Select(o => new { o.PoNumber }).ToListAsync(token);
                hits.AddRange(orders.Select(o => new PaletteHit("أمر شراء", o.PoNumber, string.Empty, "Purchases")));
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                // البحث مايكسرش الشاشة لو الاستعلام اتأخر أو القاعدة مش جاهزة.
            }
        }

        if (token.IsCancellationRequested || !IsVisible) return;

        _list.ItemsSource = hits;
        _list.SelectedIndex = hits.Count > 0 ? 0 : -1;
        _hint.Text = hits.Count == 0
            ? "مفيش نتايج للبحث ده."
            : $"{hits.Count} نتيجة · Enter يفتح، Esc يقفل";
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                if (_list.Items.Count > 0)
                    _list.SelectedIndex = Math.Min(_list.Items.Count - 1, _list.SelectedIndex + 1);
                e.Handled = true;
                break;
            case Key.Up:
                if (_list.Items.Count > 0)
                    _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 1);
                e.Handled = true;
                break;
            case Key.Enter:
                Activate();
                e.Handled = true;
                break;
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
        }
    }

    private void Activate()
    {
        if (_list.SelectedItem is not PaletteHit hit) return;
        Close();
        _navigate(hit.ScreenKey);
    }
}
