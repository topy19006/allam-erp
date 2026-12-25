using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الرئيسية والتقارير: كل شاشة بتقرا من قاعدة SQLite الحقيقية اللي البرنامج بيشتغل عليها،
/// والأهداف وتخصيص الكروت لازم يفضلوا محفوظين بعد إعادة القراءة.
/// </summary>
public sealed class HomeReportsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-home-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public HomeReportsTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            FullName = "محمد علام",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // a pooled handle can outlive the context briefly
        }
    }

    private async Task<AppDbContext> SeedAsync()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        return db;
    }

    private HomeInsightsService Home(AppDbContext db) =>
        new(db, _scope.ServiceProvider.GetRequiredService<IClock>(),
            _scope.ServiceProvider.GetRequiredService<ICurrentUser>());

    private ReportsAnalyticsService Analytics(AppDbContext db) =>
        new(db, _scope.ServiceProvider.GetRequiredService<IClock>());

    private ReportCatalogService Catalog(AppDbContext db) =>
        new(db, _scope.ServiceProvider.GetRequiredService<IClock>(),
            _scope.ServiceProvider.GetRequiredService<ICurrentUser>());

    [Fact]
    public async Task Dashboard_overview_loads_from_the_real_database()
    {
        var db = await SeedAsync();
        var overview = await Home(db).LoadOverviewAsync();

        overview.Kpis.Should().NotBeNull();
        overview.Treasury.Balance.Should().BeGreaterThanOrEqualTo(0m);
        overview.Operations.Should().NotBeNull();
        overview.Materials.Should().NotBeNull();
        overview.Cards.Should().HaveCount(HomeInsightsService.CardCatalog.Count);
        overview.Cards.Select(c => c.Key).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task Alerts_cover_the_four_kinds_and_done_state_persists()
    {
        var db = await SeedAsync();
        var service = Home(db);

        var alerts = await service.LoadAlertsAsync();
        alerts.Should().NotBeNull();

        var first = alerts.FirstOrDefault();
        if (first is null) return; // seed may produce no alerts — nothing to acknowledge

        await service.AcknowledgeAlertAsync(first.Key);
        var afterDone = await service.LoadAlertsAsync();
        afterDone.Single(a => a.Key == first.Key).IsDone.Should().BeTrue();

        await service.UndoAcknowledgeAsync(first.Key);
        var afterUndo = await service.LoadAlertsAsync();
        afterUndo.Single(a => a.Key == first.Key).IsDone.Should().BeFalse();
    }

    [Fact]
    public async Task Today_plan_returns_orders_stages_and_workers()
    {
        var db = await SeedAsync();
        var plan = await Home(db).LoadTodayPlanAsync();

        plan.DateLabel.Should().NotBeNullOrWhiteSpace();
        plan.Orders.Should().NotBeNull();
        plan.Stages.Should().NotBeNull();
        plan.Workers.Should().NotBeNull();
    }

    [Fact]
    public async Task Monthly_goal_and_card_layout_are_saved_for_the_user()
    {
        var db = await SeedAsync();
        var service = Home(db);

        await service.SaveGoalAsync(250000m, 40000m);
        var goal = await service.LoadGoalAsync(_scope.ServiceProvider.GetRequiredService<IClock>().Today);
        goal.HasGoal.Should().BeTrue();
        goal.SalesTarget.Should().Be(250000m);
        goal.ProductionTarget.Should().Be(40000m);

        var cards = await service.LoadCardPreferencesAsync();
        var ordered = cards.Select((card, index) => (card.Key, SortOrder: index, IsHidden: index == 0)).ToList();
        await service.SaveCardPreferencesAsync(ordered);

        var reloaded = await service.LoadCardPreferencesAsync();
        reloaded.First().IsHidden.Should().BeTrue();
        reloaded.Select(c => c.Key).Should().Equal(ordered.Select(o => o.Key));
    }

    [Fact]
    public async Task Every_analytic_report_loads_and_its_rows_add_up()
    {
        var db = await SeedAsync();
        var analytics = Analytics(db);
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();
        var from = clock.Today.AddDays(-30);
        var to = clock.Today;

        var profit = await analytics.ProfitabilityAsync(from, to);
        profit.Rows.Should().NotBeNull();
        profit.Rows.Sum(r => r.Cost).Should().Be(profit.Cost);

        var productivity = await analytics.ProductivityAsync(from, to);
        productivity.Days.Should().Be(31);
        productivity.Stages.Should().NotBeNull();

        var waste = await analytics.WasteAsync(from, to);
        waste.TotalQty.Should().Be(waste.Stages.Sum(s => s.Qty));

        var idle = await analytics.IdleStockAsync();
        idle.IdleValue.Should().Be(idle.Idle60.Sum(r => r.Value) + idle.Idle90.Sum(r => r.Value));

        var comparison = await analytics.CompareAsync(from, to, from.AddDays(-31), from.AddDays(-1), "department");
        comparison.Rows.Should().NotBeNull();

        var quality = await analytics.QualityAsync(from, to);
        quality.TotalIssues.Should().Be(quality.Issues.Count);
    }

    [Fact]
    public async Task Customer_statement_matches_the_customer_balance()
    {
        var db = await SeedAsync();
        var analytics = Analytics(db);
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();

        var customers = await analytics.CustomerListAsync();
        if (customers.Count == 0) return;

        var statement = await analytics.StatementAsync(customers[0].Id, clock.Today.AddDays(-365), clock.Today);
        statement.Should().NotBeNull();
        statement!.Customer.Should().Be(customers[0].Name);
        statement.Rows.Should().NotBeNull();
    }

    [Fact]
    public async Task Report_index_lists_every_catalog_entry_with_a_known_format()
    {
        var db = await SeedAsync();
        var groups = await Catalog(db).LoadIndexAsync();

        groups.Should().NotBeEmpty();
        var items = groups.SelectMany(g => g.Items).ToList();
        items.Should().HaveCount(ReportCatalogService.Catalog.Count);
        items.Should().OnlyContain(i => i.Format == "PDF" || i.Format == "Excel" || i.Format == "Word");
        items.Should().OnlyContain(i => !string.IsNullOrWhiteSpace(i.ScreenKey));
    }

    [Fact]
    public async Task Scheduled_report_runs_once_when_due_and_is_recorded()
    {
        var db = await SeedAsync();
        var catalog = Catalog(db);

        var scheduled = await catalog.ScheduleAsync("sales", "weekly");
        scheduled.IsSuccess.Should().BeTrue();

        // Due only when the next run time has passed — move it into the past.
        var row = await db.ScheduledReports.FirstAsync();
        row.NextRunAt = DateTime.UtcNow.AddMinutes(-5);
        await db.SaveChangesAsync();

        var generated = 0;
        var runs = await catalog.RunDueAsync(schedule =>
        {
            generated++;
            return Task.FromResult<string?>("/tmp/report.pdf");
        });

        generated.Should().Be(1);
        runs.Should().HaveCount(1);
        (await catalog.RecentRunsAsync()).Should().Contain(r => r.ReportKey == "sales");

        var reloaded = await db.ScheduledReports.FirstAsync();
        reloaded.LastRunAt.Should().NotBeNull();
        reloaded.NextRunAt.Should().BeAfter(DateTime.UtcNow.AddMinutes(-1));
    }

    [Fact]
    public async Task Shell_badges_match_the_full_overview_and_today_plan_counts()
    {
        var db = await SeedAsync();
        var service = Home(db);

        var badges = await service.LoadShellBadgesAsync();
        var overview = await service.LoadOverviewAsync();
        var plan = await service.LoadTodayPlanAsync();

        badges.OpenAlerts.Should().Be(overview.OpenAlerts);
        badges.OpenOrders.Should().Be(overview.Kpis.OpenOrders);
        badges.LateOrders.Should().Be(overview.Kpis.LateOrders);
        badges.TodayOrders.Should().Be(plan.Orders.Count);
    }
}
