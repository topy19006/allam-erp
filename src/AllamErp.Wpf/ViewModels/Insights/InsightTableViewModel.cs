using System.Data;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>عمود في رسم الاتجاه: شهر وارتفاع بالبكسل.</summary>
public sealed record TrendBar(string Label, double Height, string Value);

/// <summary>كارت رقم فوق التقرير: عنوان وقيمة ولون.</summary>
public sealed record KpiCard(string Title, string Value, string Tone = "neutral", string? Note = null);

/// <summary>
/// أساس تقارير القسم ٩: كل تقرير بيبني جدول واحد بعناوين عربية وكروت أرقام،
/// والتصدير (PDF/إكسل/ورد/طباعة) بيطلع من نفس الجدول، فمفيش مسار طباعة جديد.
/// </summary>
public abstract partial class InsightTableViewModel : ReportPageViewModel
{
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private DataView? table;
    [ObservableProperty] private bool isEmpty;

    /// <summary>كل الصفوف — التصدير بياخد منها كلها.</summary>
    private IReadOnlyList<string[]> _allRows = Array.Empty<string[]>();

    /// <summary>المعروض على الشاشة: أول <see cref="ListCap.DefaultLimit"/> صف بنفس مكوّن باقي الشاشات.</summary>
    private CappedList<string[]> _capped = CappedList<string[]>.All(Array.Empty<string[]>());

    /// <summary>سطر «عرض أول ٥٠٠ من X — الباقي في التصدير» (فاضي لو الصفوف أقل من السقف).</summary>
    public string CapNote => _capped.Note;

    /// <summary>هل الليستة اتقصّت؟ بيستخدمه سطر <c>ListCapNote</c> في الشاشات.</summary>
    public bool HasCapNote => _capped.IsCapped;

    protected InsightTableViewModel()
    {
    }

    protected InsightTableViewModel(ReportCatalogService? catalog, SettingsService? settings) : base(catalog, settings)
    {
    }

    /// <summary>بحث محلي في الجدول المعروض — بيصفّي الصفوف اللي اتحمّلت خلاص، مش استعلام جديد على الداتابيز.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    private DataTable? _allTable;
    private string _baseSubtitle = string.Empty;

    /// <summary>
    /// عنوان فرعي بتحدده الشاشة بنفسها لما <see cref="ShowPeriod"/> مقفول (زي التقرير الإداري
    /// اللي فترته شهر مختار مش مدى تواريخ). القاعدة: **أي تقرير بيقرا من فترة لازم يقول
    /// الفترة على الشاشة** — رقم من غير فترته بيبقى رقم غامض، وواحد بيشوف ٠ في يناير
    /// وتحته ١٧٣٤ في شاشة تانية يفتكر النظام بايظ.
    /// </summary>
    protected virtual string? PeriodSubtitle => null;

    /// <summary>فيه كلمة بحث مكتوبة — بيفرّق بين «مفيش بيانات» و«مفيش نتائج للبحث».</summary>
    public bool HasSearch => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    public System.Collections.ObjectModel.ObservableCollection<KpiCard> Cards { get; } = new();

    /// <summary>أعمدة رسم بسيط (اتجاه ١٢ شهر) — الارتفاع بالبكسل جاهز من الـVM.</summary>
    public System.Collections.ObjectModel.ObservableCollection<TrendBar> TrendBars { get; } = new();
    [ObservableProperty] private string trendTitle = string.Empty;
    public bool HasTrend => TrendBars.Count > 0;

    /// <summary>الجدول المعروض: أعمدة + صفوف. التقرير بيرجّعه من الخدمة.</summary>
    protected abstract Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync();

    /// <summary>اتجاه شهري اختياري (بند ١٦٨) — بيرجع أعمدة جاهزة للرسم.</summary>
    protected virtual Task<IReadOnlyList<TrendBar>> BuildTrendAsync() =>
        Task.FromResult<IReadOnlyList<TrendBar>>(Array.Empty<TrendBar>());

    /// <summary>أرقام فوق الجدول — بتتحسب من نفس الداتا.</summary>
    protected virtual Task<IReadOnlyList<KpiCard>> BuildCardsAsync() =>
        Task.FromResult<IReadOnlyList<KpiCard>>(Array.Empty<KpiCard>());

    public override async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var (columns, rows) = await BuildTableAsync();
            _allRows = rows;
            _capped = CappedList<string[]>.All(rows);
            OnPropertyChanged(nameof(CapNote));
            OnPropertyChanged(nameof(HasCapNote));
            var dataTable = new DataTable();
            foreach (var column in columns) dataTable.Columns.Add(column, typeof(string));
            foreach (var row in _capped.Items)
            {
                var values = new object[columns.Count];
                for (var i = 0; i < columns.Count; i++)
                    values[i] = i < row.Length ? row[i] : string.Empty;
                dataTable.Rows.Add(values);
            }

            _allTable = dataTable;

            // العنوان الفرعي بيوصف الفترة بس — عدد الصفوف بيتعرض في فوتر الجدول،
            // فما ينفعش يتكرر هنا كمان (كان بيطلع «١٢ سطر» فوق و«عدد الصفوف ١٢» تحت).
            _baseSubtitle = PeriodSubtitle ?? (ShowPeriod ? PeriodLabel : string.Empty);

            // الجدول بيتحط قبل الكروت والرسم: لو حساب كارت أو رسم اتجاه رمى استثناء،
            // الجدول كان بيفضل null و«IsEmpty» فاضل false — فالكارت بيبان فاضي تمامًا
            // (لا صفوف ولا حالة فاضية). الترتيب ده بيمنع الحالة دي من أصلها.
            ApplyFilter();

            string? cardWarning = null;
            try
            {
                Cards.Clear();
                foreach (var card in await BuildCardsAsync()) Cards.Add(card);
            }
            catch (Exception ex)
            {
                // كارت رقم زيادة مالوش حق يخفّي الجدول — بنسجّل ونكمّل.
                cardWarning = $"بعض أرقام التقرير مش جاهزة: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
            }

            string? trendWarning = null;
            try
            {
                TrendBars.Clear();
                foreach (var bar in await BuildTrendAsync()) TrendBars.Add(bar);
            }
            catch (Exception ex)
            {
                // رسم فاضي شكله «مفيش بيانات» وهو «فشل تحميل» — والمستخدم بيبني قرار على صفر
                // مش حقيقي. لازم يقول إن الاتجاه مش متاح وليه.
                TrendBars.Clear();
                trendWarning = $"الاتجاه مش متاح: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
            }

            OnPropertyChanged(nameof(HasTrend));
            MarkUpdated();
            var warnings = new[] { cardWarning, trendWarning }.Where(w => !string.IsNullOrWhiteSpace(w)).ToArray();
            SetStatus(warnings.Length > 0
                ? string.Join(" · ", warnings)
                : rows.Count == 0 ? "مفيش بيانات في الفترة دي" : string.Empty);
        }
        catch (Exception ex)
        {
            // فشل التحميل = مفيش صفوف معروضة. من غير السطر ده الجدول بيفضل null
            // و«IsEmpty» فاضل false، فالمستخدم بيشوف صندوق فاضي من غير أي رسالة.
            if (Table is null) IsEmpty = true;
            SetStatus($"التحميل فشل: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// البحث بيعمل نسخة من الجدول فيها الصفوف اللي فيها الكلمة في أي عمود.
    /// التصدير والطباعة بيقروا الجدول الكامل (_allTable) عشان التقرير ما ينقصش بسبب بحث على الشاشة.
    /// </summary>
    private void ApplyFilter()
    {
        if (_allTable is null) return;

        var term = (SearchText ?? string.Empty).Trim();
        var view = _allTable.DefaultView;

        if (term.Length > 0)
        {
            var filtered = _allTable.Clone();
            foreach (DataRow row in _allTable.Rows)
            {
                if (row.ItemArray.Any(cell => cell is not null
                        && cell.ToString()!.Contains(term, StringComparison.OrdinalIgnoreCase)))
                    filtered.ImportRow(row);
            }
            view = filtered.DefaultView;
        }

        Table = view;
        IsEmpty = view.Count == 0;
        Subtitle = term.Length == 0
            ? _baseSubtitle
            : (_baseSubtitle.Length == 0
                ? $"نتائج البحث: {(view.Count).ToString("N0", CultureInfo.InvariantCulture)}"
                : $"{_baseSubtitle} · نتائج البحث: {(view.Count).ToString("N0", CultureInfo.InvariantCulture)}");
    }

    protected override IReadOnlyList<ExportSection> BuildSections()
    {
        var source = _allTable ?? Table?.Table;
        if (source is null || source.Columns.Count == 0)
            return Array.Empty<ExportSection>();

        var columns = source.Columns.Cast<DataColumn>()
            .Select(c => new ExportColumn(c.ColumnName, 1f, IsNumeric(c.ColumnName)))
            .ToList();
        var rows = source.Rows.Cast<DataRow>()
            .Select(r => (IReadOnlyList<string>)r.ItemArray.Select(v => v?.ToString() ?? string.Empty).ToList())
            .ToList();

        return new[] { new ExportSection(ReportTitle, columns, rows, Cards.Select(c => $"{c.Title}: {c.Value}").ToList()) };
    }

    protected override IReadOnlyList<string> BuildSummary() => Cards.Select(c => $"{c.Title}: {c.Value}").ToList();

    private static bool IsNumeric(string column) =>
        column.Contains("مبلغ", StringComparison.Ordinal) || column.Contains("قيمة", StringComparison.Ordinal)
        || column.Contains("ج.م", StringComparison.Ordinal) || column.Contains("٪", StringComparison.Ordinal)
        || column.Contains("عدد", StringComparison.Ordinal) || column.Contains("كمية", StringComparison.Ordinal)
        || column.Contains("قطعة", StringComparison.Ordinal) || column.Contains("تكلفة", StringComparison.Ordinal)
        || column.Contains("ربح", StringComparison.Ordinal) || column.Contains("أيام", StringComparison.Ordinal);

    protected static string Money(decimal value) => MoneyFormat.Amount(value);
    protected static string Number(decimal value) => value.ToString("N0", CultureInfo.InvariantCulture);
    protected static string Quantity(decimal value) => QtyFormat.Value(value);
    protected static string Percent(decimal value) => ArFormat.Percent(value, "0.0");

    /// <summary>نسبة ممكن تكون مش معروفة: <c>null</c> بتتعرض «—» مش ٠٪.</summary>
    protected static string Percent(decimal? value) => ArFormat.Percent(value, "0.0");
    protected static string Day(DateOnly value) => value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
