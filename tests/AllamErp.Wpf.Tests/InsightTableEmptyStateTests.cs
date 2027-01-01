using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.ViewModels.Insights;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// الحالة الفاضية في تقارير الجداول (تقارير القسم ٩): «IsEmpty» لازم يعبّر عن
/// الجدول المعروض فعليًا، مش عن نتيجة الخدمة قبل الفلترة.
/// العيب اللي الاختبارات دي بتحرسه: تقرير رجع ٠ صفوف — أو ات فلتر لحد ٠ —
/// والجدول بيفضل مرسوم فاضي والرسالة «مفيش بيانات» عمرها ما بتظهر.
/// </summary>
public sealed class InsightTableEmptyStateTests
{
    private static string[] Row(string a) => new[] { a, "١" };

    private sealed class FakeReport : InsightTableViewModel
    {
        private readonly IReadOnlyList<string[]> _rows;
        private readonly bool _cardsThrow;

        public FakeReport(IReadOnlyList<string[]> rows, bool cardsThrow = false)
        {
            _rows = rows;
            _cardsThrow = cardsThrow;
        }

        public override string ReportKey => "fake";

        public override string ReportTitle => "تقرير وهمي";

        protected override Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
            => Task.FromResult<(IReadOnlyList<string>, IReadOnlyList<string[]>)>((new[] { "البند", "العدد" }, _rows));

        protected override Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
            => _cardsThrow
                ? Task.FromException<IReadOnlyList<KpiCard>>(new InvalidOperationException("boom"))
                : Task.FromResult<IReadOnlyList<KpiCard>>(Array.Empty<KpiCard>());

        protected override IReadOnlyList<ExportSection> BuildSections() => Array.Empty<ExportSection>();
    }

    [Fact]
    public async Task No_rows_at_all_shows_the_empty_state()
    {
        var vm = new FakeReport(Array.Empty<string[]>());

        await vm.LoadAsync();

        vm.Table.Should().NotBeNull();
        vm.Table!.Count.Should().Be(0);
        vm.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task Filtering_down_to_zero_rows_shows_the_empty_state()
    {
        var vm = new FakeReport(new[] { Row("قطن"), Row("حرير") });
        await vm.LoadAsync();
        vm.IsEmpty.Should().BeFalse();

        vm.SearchText = "مفيش-حاجة-بالاسم-ده";

        vm.Table!.Count.Should().Be(0);
        vm.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task Clearing_the_search_brings_the_rows_back()
    {
        var vm = new FakeReport(new[] { Row("قطن"), Row("حرير") });
        await vm.LoadAsync();
        vm.SearchText = "قطن";
        vm.Table!.Count.Should().Be(1);

        vm.SearchText = string.Empty;

        vm.Table!.Count.Should().Be(2);
        vm.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public async Task A_failing_kpi_card_does_not_blank_the_table()
    {
        var vm = new FakeReport(new[] { Row("قطن") }, cardsThrow: true);

        await vm.LoadAsync();

        vm.Table.Should().NotBeNull("الجدول لازم يترسم حتى لو حساب كارت رقم رمى استثناء");
        vm.Table!.Count.Should().Be(1);
        vm.IsEmpty.Should().BeFalse();
    }
}
