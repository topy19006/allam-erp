using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Theme;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

/// <summary>
/// أمر طباعة السلك سكرين — واجهة «ملموس»: رِيل غامق بأرقام بتعدّ، شرائح تكلفة
/// طولها بنسبة كل بند، وحركة على Transform/Opacity بس. مفيش أي حساب هنا:
/// كل رقم معروض جايه من الـViewModel زي ما هي، والحركة عرض بس.
/// </summary>
public partial class SilkJobFormView : UserControl
{
    private readonly SilkJobFormViewModel _viewModel;

    private NumberRoll? _totalCostRoll;
    private NumberRoll? _unitCostRoll;
    private NumberRoll? _revenueRoll;
    private NumberRoll? _profitRoll;
    private NumberRoll? _marginRoll;

    private bool _wired;

    public SilkJobFormView(SilkJobFormViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Wire();
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(SilkJobFormView));
    }

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    }

    /// <summary>أول مرة بس: العدّادات بتتظبط على القيمة الحالية، والشرائح بتدخل لطولها.</summary>
    private void Wire()
    {
        if (_wired) return;
        _wired = true;

        _totalCostRoll = new NumberRoll(TotalCostText, MoneyFormat.Amount);
        _unitCostRoll = new NumberRoll(UnitCostText, MoneyFormat.Amount);
        _revenueRoll = new NumberRoll(RevenueText, MoneyFormat.Amount);
        _profitRoll = new NumberRoll(ProfitText, MoneyFormat.Amount);
        _marginRoll = new NumberRoll(MarginText, value => ArFormat.Percent(value, "N2"));

        _totalCostRoll.Set(Parse(_viewModel.TotalJobCost));
        _unitCostRoll.Set(Parse(_viewModel.TotalUnitCost));
        _revenueRoll.Set(Parse(_viewModel.TotalRevenue));
        _profitRoll.Set(Parse(_viewModel.NetProfit));
        _marginRoll.Set(Parse(_viewModel.ProfitMargin));

        _viewModel.PropertyChanged += OnViewModelChanged;
        Unloaded += (_, _) => _viewModel.PropertyChanged -= OnViewModelChanged;

        AnimateShares();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SilkJobFormViewModel.TotalJobCost):
                _totalCostRoll?.RollTo(Parse(_viewModel.TotalJobCost));
                break;
            case nameof(SilkJobFormViewModel.TotalUnitCost):
                _unitCostRoll?.RollTo(Parse(_viewModel.TotalUnitCost));
                break;
            case nameof(SilkJobFormViewModel.TotalRevenue):
                _revenueRoll?.RollTo(Parse(_viewModel.TotalRevenue));
                break;
            case nameof(SilkJobFormViewModel.NetProfit):
                _profitRoll?.RollTo(Parse(_viewModel.NetProfit));
                break;
            case nameof(SilkJobFormViewModel.ProfitMargin):
                _marginRoll?.RollTo(Parse(_viewModel.ProfitMargin));
                break;
            case nameof(SilkJobFormViewModel.InkShare):
            case nameof(SilkJobFormViewModel.LaborShare):
            case nameof(SilkJobFormViewModel.PrepShare):
            case nameof(SilkJobFormViewModel.OverheadShare):
                AnimateShares();
                break;
        }
    }

    /// <summary>شريحة كل بند طولها نسبي لأكبر بند — Transform على المحور الأفقي بس.</summary>
    private void AnimateShares()
    {
        var shares = new[]
        {
            _viewModel.InkShare,
            _viewModel.LaborShare,
            _viewModel.PrepShare,
            _viewModel.OverheadShare
        };
        var max = shares.Max();

        SetBar(InkBar, shares[0], max);
        SetBar(LaborBar, shares[1], max);
        SetBar(PrepBar, shares[2], max);
        SetBar(OverheadBar, shares[3], max);
    }

    private static void SetBar(Border? bar, double share, double max)
    {
        if (bar?.RenderTransform is not ScaleTransform scale) return;

        var fraction = max <= 0d ? 0d : Math.Clamp(share / max, 0d, 1d);
        if (!MotionEngine.Enabled)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.ScaleX = fraction;
            return;
        }

        var ease = System.Windows.Application.Current?.TryFindResource("EaseOut") as IEasingFunction
                   ?? new CubicEase { EasingMode = EasingMode.EaseOut };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(fraction, MotionDuration()) { EasingFunction = ease });
    }

    /// <summary>مدة الحركة من ورقة الحركة (مش رقم مكتوب في الشاشة).</summary>
    private static Duration MotionDuration() =>
        System.Windows.Application.Current?.TryFindResource("DurCard") is Duration duration
            ? duration
            : new Duration(TimeSpan.FromMilliseconds(260));

    /// <summary>«5,136.00» / «(1,240.00)» / «65.80%» / أرقام عربية → رقم واحد.</summary>
    private static decimal Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0m;

        var negative = text.Contains('(') || text.Contains('-');
        var buffer = new char[text.Length];
        var length = 0;
        foreach (var character in text)
        {
            if (character is >= '\u0660' and <= '\u0669') buffer[length++] = (char)('0' + (character - '\u0660'));
            else if (character is >= '\u06F0' and <= '\u06F9') buffer[length++] = (char)('0' + (character - '\u06F0'));
            else if (character is >= '0' and <= '9' or '.') buffer[length++] = character;
        }

        if (length == 0) return 0m;
        return decimal.TryParse(new string(buffer, 0, length), NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? negative ? -value : value
            : 0m;
    }

    /// <summary>
    /// عدّاد رقم: بيطلع من القيمة اللي على الشاشة للقيمة الجديدة في مدة ورقة الحركة،
    /// ولو «تقليل الحركة» مفعّل بيكتب الرقم على طول. نفس فكرة عدّاد الكروت الموجود،
    /// بس بيشتغل على نص جاهز (المبالغ بتيجي من الـViewModel كنص منسّق).
    /// </summary>
    private sealed class NumberRoll
    {
        private readonly TextBlock _target;
        private readonly Func<decimal, string> _format;
        private DispatcherTimer? _timer;
        private decimal _current;

        public NumberRoll(TextBlock target, Func<decimal, string> format)
        {
            _target = target;
            _format = format;
        }

        public void Set(decimal value)
        {
            Stop();
            _current = value;
            _target.Text = _format(value);
        }

        public void RollTo(decimal value)
        {
            Stop();

            if (!MotionEngine.Enabled || _current == value || !_target.IsLoaded)
            {
                Set(value);
                return;
            }

            var from = _current;
            var total = Math.Max(1, (int)MotionDuration().TimeSpan.TotalMilliseconds);
            const int interval = 16;
            var steps = Math.Max(1, total / interval);
            var tick = 0;

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(interval) };
            timer.Tick += (_, _) =>
            {
                tick++;
                var progress = Math.Min(1d, tick / (double)steps);
                var eased = 1d - Math.Pow(1d - progress, 3d);
                _current = from + ((value - from) * (decimal)eased);
                _target.Text = _format(_current);
                if (progress < 1d) return;

                Stop();
                Set(value);
            };

            _timer = timer;
            timer.Start();
        }

        private void Stop()
        {
            if (_timer is null) return;
            _timer.Stop();
            _timer = null;
        }
    }
}
