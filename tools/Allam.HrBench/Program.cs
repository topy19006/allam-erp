using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.HrBench;

/// <summary>
/// مقياس محرك الموارد البشرية: بيبني قاعدة بحجم كبير (موظفين، مسيرات، حضور، سلف، إجازات، جزاءات، عقود)،
/// بيقيس كل عملية HR بالمللي ثانية، ويتحقق من صحة الأرقام مقابل SQL مستقل.
/// الاستخدام: dotnet run --project tools/Allam.HrBench -c Release -- small|large [/tmp/out.json] [/tmp/db]
/// </summary>
public static class Program
{
    private const string Month = "2026-06";
    private const int Year = 2026;

    public sealed record Profile(string Name, int Employees, int Months, int AttendanceDays, int Loans,
        int Leaves, int Adjustments, int Contracts)
    {
        public static Profile Of(string name) => name switch
        {
            "small" => new Profile("small", 200, 12, 60, 500, 300, 300, 200),
            "large" => new Profile("large", 5000, 12, 300, 20000, 10000, 10000, 5000),
            _ => new Profile("small", 200, 12, 60, 500, 300, 300, 200)
        };
    }

    public sealed record Measure(string Name, long Ms, int Rows, string? Error);
    public sealed record Check(string Name, bool Passed, string Detail);

    public static async Task<int> Main(string[] args)
    {
        var scale = args.ElementAtOrDefault(0) ?? "small";
        var outPath = args.ElementAtOrDefault(1) ?? $"/tmp/hr-bench-{scale}.json";
        var dbPath = args.ElementAtOrDefault(2) ?? $"/tmp/hr-bench-{scale}.db";
        var reuse = args.Contains("reuse");
        if (!reuse && File.Exists(dbPath)) File.Delete(dbPath);

        var profile = Profile.Of(scale);
        var services = new ServiceCollection();
        services.AddAllamErpInfrastructure($"Data Source={dbPath}");
        services.AddSingleton<ICurrentUser>(new BenchUser());
        using var provider = services.BuildServiceProvider();

        long seedMs;
        int employees;
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            var connection = db.Database.GetDbConnection();
            await connection.OpenAsync();
            var sql = new SqlSeeder(connection);

            if (reuse && sql.Count("Employees") > 0)
            {
                employees = sql.Count("Employees");
                seedMs = -1;
                Console.WriteLine($"reuse {dbPath} — employees {employees}");
            }
            else
            {
                var watch = Stopwatch.StartNew();
                await new DbSeeder(db, new AllamErp.Infrastructure.Security.Pbkdf2PasswordHasher(),
                    new SystemClock()).SeedAsync();
                db.ChangeTracker.Clear();
                Seed(sql, profile);
                watch.Stop();
                seedMs = watch.ElapsedMilliseconds;
                employees = profile.Employees;
                Console.WriteLine($"seed {profile.Name}: {seedMs} ms — db {new FileInfo(dbPath).Length / 1024 / 1024} MB — " +
                                  $"employees {employees}, attendance {sql.Count("Attendance")}, loans {sql.Count("Loans")}");
            }
        }

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var connection = db.Database.GetDbConnection();
            if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync();
            foreach (var statement in new[]
                     {
                         $"DELETE FROM PayrollLines WHERE PayrollRunId IN (SELECT Id FROM PayrollRuns WHERE Month = '{Month}')",
                         $"DELETE FROM PayrollRuns WHERE Month = '{Month}'"
                     })
            {
                using var command = connection.CreateCommand();
                command.CommandText = statement;
                command.ExecuteNonQuery();
            }
        }

        var measures = new List<Measure>();

        async Task Run(string name, Func<IServiceProvider, Task<int>> body)
        {
            using var scope = provider.CreateScope();
            var watch = Stopwatch.StartNew();
            try
            {
                var rows = await body(scope.ServiceProvider);
                watch.Stop();
                measures.Add(new Measure(name, watch.ElapsedMilliseconds, rows, null));
            }
            catch (Exception ex)
            {
                watch.Stop();
                measures.Add(new Measure(name, watch.ElapsedMilliseconds, -1, ex.GetType().Name + ": " + ex.Message));
            }

            var last = measures[^1];
            Console.WriteLine($"{(last.Error is null ? "ok  " : "FAIL")} {name,-32} {last.Ms,7} ms  rows {last.Rows}" + (last.Error is null ? "" : "  << " + last.Error));
        }

        await Run("payroll.compute", async sp =>
        {
            var result = await sp.GetRequiredService<PayrollService>().ComputeAsync(Month);
            if (result.IsFailure) throw new InvalidOperationException(result.Error.Message);
            return result.Value.Employees;
        });
        await Run("payroll.draft", async sp =>
        {
            var result = await sp.GetRequiredService<PayrollService>().DraftAsync(Month);
            if (result.IsFailure) throw new InvalidOperationException(result.Error.Message);
            return result.Value.Employees;
        });
        await Run("loans.open", async sp => (await sp.GetRequiredService<PayrollService>().OpenLoansAsync()).Count);
        await Run("adjustments.pending",
            async sp => (await sp.GetRequiredService<HrAdjustmentService>().PendingAdjustmentsAsync()).Count);
        await Run("adjustments.apply",
            async sp =>
            {
                var result = await sp.GetRequiredService<HrAdjustmentService>().ApplyRulesAsync(Month);
                if (result.IsFailure) throw new InvalidOperationException(result.Error.Message);
                return result.Value.Count;
            });
        await Run("leave.balances", async sp => (await sp.GetRequiredService<LeaveService>().BalancesAsync(Year)).Count);
        await Run("leave.balanceSheet",
            async sp => (await sp.GetRequiredService<LeaveService>().BalanceSheetAsync(Year)).Count);
        await Run("leave.requests", async sp => (await sp.GetRequiredService<LeaveService>().RequestsAsync(Year)).Count);
        await Run("contracts.expiring", async sp => (await sp.GetRequiredService<ContractService>().ExpiringAsync()).Count);
        await Run("evaluations.month", async sp =>
        {
            var result = await sp.GetRequiredService<EvaluationService>().EvaluateMonthAsync(Month);
            if (result.IsFailure) throw new InvalidOperationException(result.Error.Message);
            return result.Value.Count;
        });
        await Run("evaluations.topBottom", async sp =>
        {
            var (top, bottom, insufficient) = await sp.GetRequiredService<EvaluationService>().TopAndBottomAsync(Month);
            return top.Count + bottom.Count + insufficient.Count;
        });
        await Run("alerts.daily", async sp =>
        {
            var alert = await sp.GetRequiredService<HrAlertsService>().DailyAsync(new DateOnly(2026, 6, 15));
            return alert.Absent.Count + alert.Late.Count + alert.MissingCheckout.Count
                   + alert.CustodyOverdue.Count + alert.ContractsExpiring.Count;
        });
        await Run("labour.monthly",
            async sp => (await sp.GetRequiredService<LabourCostService>().MonthlyAsync(Month)).Count);
        await Run("attendance.day", async sp =>
        {
            var day = await sp.GetRequiredService<AttendanceService>().DayAsync(new DateOnly(2026, 6, 15));
            return day.Rows.Count;
        });
        await Run("attendance.monthPreview", async sp =>
        {
            var preview = await sp.GetRequiredService<AttendanceService>().MonthPreviewAsync(Month, "calendar");
            return preview.Rows.Count;
        });
        await Run("search.employees", async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var rows = await db.Employees.AsNoTracking().Where(e => !e.IsDeleted && e.Status == "active")
                .Select(e => new { e.Code, e.FullName, e.Department, e.JobTitle, e.Status }).ToListAsync();
            var watch = Stopwatch.StartNew();
            var term = "12";
            var hits = rows.Where(r =>
                r.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                || r.FullName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || r.Department.Contains(term, StringComparison.OrdinalIgnoreCase)
                || r.JobTitle.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
            watch.Stop();
            Console.WriteLine($"     search over {rows.Count} rows took {watch.ElapsedMilliseconds} ms, {hits.Count} hits");
            return hits.Count;
        });

        var checks = new List<Check>();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var connection = db.Database.GetDbConnection();
            if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync();
            var sql = new SqlSeeder(connection);

            var run = await db.PayrollRuns.AsNoTracking().Where(r => r.Month == Month)
                .OrderByDescending(r => r.Id).FirstOrDefaultAsync();
            var linesSum = sql.Sum("PayrollLines", $"WHERE PayrollRunId = {run?.Id ?? 0}", "NetPay") ?? 0m;
            checks.Add(new Check("payroll.total == sum(lines)",
                run is not null && Math.Abs(run.TotalNet - linesSum) < 0.05m,
                $"run.TotalNet {run?.TotalNet.ToString(CultureInfo.InvariantCulture) ?? "none"} vs lines {linesSum.ToString(CultureInfo.InvariantCulture)}"));

            var pending = await db.LeaveRequests.AsNoTracking()
                .Where(r => r.Status == "pending").OrderBy(r => r.Id).FirstOrDefaultAsync();
            if (pending is not null)
            {
                var balance = await db.LeaveBalances.AsNoTracking()
                    .FirstOrDefaultAsync(b => b.EmployeeId == pending.EmployeeId && b.Year == Year);
                var before = balance?.UsedDays ?? -1m;
                var result = await scope.ServiceProvider.GetRequiredService<LeaveService>().ApproveAsync(pending.Id);
                db.ChangeTracker.Clear();
                var after = (await db.LeaveBalances.AsNoTracking()
                    .FirstOrDefaultAsync(b => b.EmployeeId == pending.EmployeeId && b.Year == Year))?.UsedDays ?? -2m;
                checks.Add(new Check("leave.balance deducted on approve",
                    result.IsSuccess && Math.Abs(after - before - pending.Days) < 0.01m,
                    $"used {before.ToString(CultureInfo.InvariantCulture)} → {after.ToString(CultureInfo.InvariantCulture)} for {pending.Days} days"));
            }

            var loan = await db.Loans.AsNoTracking().Where(l => l.Status == "active").OrderBy(l => l.Id).FirstOrDefaultAsync();
            if (loan is not null)
            {
                var before = loan.Remaining;
                var result = await scope.ServiceProvider.GetRequiredService<LoanService>().RepayAsync(loan.Id);
                db.ChangeTracker.Clear();
                var after = (await db.Loans.AsNoTracking().FirstOrDefaultAsync(l => l.Id == loan.Id))?.Remaining ?? -1m;
                checks.Add(new Check("loan.remaining decreased by installment",
                    result.IsSuccess && Math.Abs(before - after - loan.InstallmentAmount) < 0.01m,
                    $"remaining {before.ToString(CultureInfo.InvariantCulture)} → {after.ToString(CultureInfo.InvariantCulture)} by {loan.InstallmentAmount.ToString(CultureInfo.InvariantCulture)}"
                    + (result.IsSuccess ? "" : " — " + result.Error.Message)));
            }

            var monthFilter = $"WHERE Status = 'approved' AND EffectiveDate >= '{Month}-01' AND EffectiveDate <= '{Month}-31'";
            var approvedDeductions = sql.Sum("EmployeeAdjustments", monthFilter + " AND Kind = 'penalty'", "Amount") ?? 0m;
            var approvedBonuses = sql.Sum("EmployeeAdjustments", monthFilter + " AND Kind = 'bonus'", "Amount") ?? 0m;
            var lineDeductions = sql.Sum("PayrollLines", $"WHERE PayrollRunId = {run?.Id ?? 0}", "OtherDeductions") ?? 0m;
            var lineBonuses = sql.Sum("PayrollLines", $"WHERE PayrollRunId = {run?.Id ?? 0}", "BonusAmount") ?? 0m;
            checks.Add(new Check("penalties in payroll net",
                Math.Abs(approvedDeductions - lineDeductions) < 0.05m,
                $"approved deductions {approvedDeductions.ToString(CultureInfo.InvariantCulture)} vs OtherDeductions {lineDeductions.ToString(CultureInfo.InvariantCulture)}"));
            var lineLoan = sql.Sum("PayrollLines", $"WHERE PayrollRunId = {run?.Id ?? 0}", "LoanDeduction") ?? 0m;
            var paidInstallments = sql.Sum("LoanInstallments", $"WHERE PayrollRunId = {run?.Id ?? 0}", "PaidAmount") ?? 0m;
            checks.Add(new Check("loan deduction persisted on installments",
                Math.Abs(lineLoan - paidInstallments) < 0.05m,
                $"lines LoanDeduction {lineLoan.ToString(CultureInfo.InvariantCulture)} vs installments PaidAmount {paidInstallments.ToString(CultureInfo.InvariantCulture)}"));

            checks.Add(new Check("bonuses in payroll net",
                Math.Abs(approvedBonuses - lineBonuses) < 0.05m,
                $"approved bonuses {approvedBonuses.ToString(CultureInfo.InvariantCulture)} vs BonusAmount {lineBonuses.ToString(CultureInfo.InvariantCulture)}"));
        }

        foreach (var check in checks)
            Console.WriteLine($"{(check.Passed ? "PASS" : "FAIL")} {check.Name}: {check.Detail}");

        var slow = measures.Where(m => m.Error is not null || m.Ms > 2000).ToList();
        Console.WriteLine($"\n{measures.Count} measures, {slow.Count} over 2s or failing: " +
                          string.Join(", ", slow.Select(m => m.Name + " " + m.Ms + "ms")));

        await File.WriteAllTextAsync(outPath, JsonSerializer.Serialize(new
        {
            profile = profile.Name, employees, seedMs, measures, checks,
            slow = slow.Select(m => m.Name).ToArray()
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"written {outPath}");
        return 0;
    }

    private static void Seed(SqlSeeder sql, Profile profile)
    {
        var employees = profile.Employees;

        if (sql.Count("Shifts") == 0)
        {
            sql.Insert("Shifts", 3, i => new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["Name"] = i == 1 ? "صباحي" : i == 2 ? "مسائي" : "ليلي",
                ["Kind"] = i == 1 ? "morning" : i == 2 ? "evening" : "night",
                ["StartTime"] = new TimeOnly(8, 0).ToString("HH:mm"),
                ["EndTime"] = new TimeOnly(17, 0).ToString("HH:mm"),
                ["GraceMinutes"] = 10,
                ["LateDeductionPerMin"] = 1m,
                ["IsDefault"] = i == 1,
                ["OvertimeFactorNormal"] = 1.5m,
                ["OvertimeFactorHoliday"] = 2m,
                ["OvertimeFactorNight"] = 2m,
                ["OvertimeRoundingMinutes"] = 15
            });
        }

        sql.Insert("EmployeeAdjustmentRules", 3, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Name"] = i == 1 ? "٣ تأخيرات = جزاء" : i == 2 ? "غياب بدون إذن" : "مكافأة انتظام",
            ["Kind"] = i == 3 ? "bonus" : "deduction",
            ["TriggerKind"] = i == 2 ? "unexcused_absence" : "late_count",
            ["Threshold"] = 3m,
            ["Amount"] = i == 3 ? 100m : 50m,
            ["Unit"] = "amount",
            ["IsActive"] = true,
            ["CreatedAt"] = new DateTime(2026, 1, 1)
        });

        sql.Insert("Employees", employees, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Code"] = $"E{i:D5}",
            ["FullName"] = i % 4 == 0 ? "Worker " + i : "عامل " + i,
            ["Department"] = (i % 4) switch { 0 => "sewing", 1 => "printing", 2 => "cutting", _ => "dtf" },
            ["JobTitle"] = "عامل",
            ["BadgeCode"] = $"B{i:D5}",
            ["PayType"] = "monthly",
            ["BaseSalaryOrRate"] = 6000m + i % 4000,
            ["FixedAllowance"] = 500m,
            ["HireDate"] = new DateOnly(2023, 1, 1),
            ["Status"] = "active",
            ["IsDeleted"] = false,
            ["CreatedAt"] = new DateTime(2025, 1, 1)
        });

        sql.Insert("PayrollRuns", profile.Months, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["Month"] = new DateOnly(2026, 1, 1).AddMonths(i - 1).ToString("yyyy-MM"),
            ["Status"] = "approved",
            ["TotalGross"] = 0m,
            ["TotalNet"] = 0m,
            ["TotalTax"] = 0m,
            ["TotalEmployeeInsurance"] = 0m,
            ["TotalEmployerInsurance"] = 0m,
            ["GrossTotal"] = 0m,
            ["IncomeTaxTotal"] = 0m,
            ["SocialInsuranceTotal"] = 0m,
            ["EndOfServiceTotal"] = 0m,
            ["CreatedAt"] = new DateTime(2026, 1, 1)
        });

        sql.Insert("PayrollLines", profile.Months * employees, i =>
        {
            var run = 1 + (i - 1) % profile.Months;
            var employee = 1 + (i - 1) / profile.Months % employees;
            var net = 3000m + (i % 6000);
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["PayrollRunId"] = run,
                ["EmployeeId"] = employee,
                ["BaseAmount"] = net,
                ["GrossAmount"] = net,
                ["NetPay"] = net,
                ["AllowanceAmount"] = 0m,
                ["OvertimeAmount"] = 0m,
                ["BonusAmount"] = 0m,
                ["AbsenceDeduction"] = 0m,
                ["LoanDeduction"] = 0m,
                ["OtherDeductions"] = 0m,
                ["IncomeTaxAmount"] = 0m,
                ["SocialInsuranceEmployee"] = 0m,
                ["SocialInsuranceEmployer"] = 0m,
                ["EmployeeInsuranceAmount"] = 0m,
                ["EmployerInsuranceAmount"] = 0m,
                ["EndOfServiceProvision"] = 0m,
                ["PieceworkAmount"] = 0m,
                ["DisbursedAmount"] = 0m
            };
        });

        var attendance = employees * profile.AttendanceDays;
        sql.Insert("Attendance", attendance, i =>
        {
            var employee = 1 + (i - 1) % employees;
            var day = new DateOnly(2026, 1, 1).AddDays((i - 1) / employees % profile.AttendanceDays);
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["EmployeeId"] = employee,
                ["WorkDate"] = day,
                ["Status"] = i % 17 == 0 ? "absent" : "present",
                ["CheckIn"] = "08:05",
                ["CheckOut"] = "17:00",
                ["LateMinutes"] = i % 13 == 0 ? 15 : 0,
                ["OvertimeHours"] = 0m,
                ["OvertimeKind"] = "normal",
                ["Source"] = "manual",
                ["DeductionAmount"] = 0m
            };
        });

        sql.Insert("Loans", profile.Loans, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["EmployeeId"] = 1 + (i - 1) % employees,
            ["Amount"] = 6000m,
            ["InstallmentCount"] = 6,
            ["InstallmentAmount"] = 1000m,
            ["Remaining"] = 6000m - (i % 6) * 1000m,
            ["StartMonth"] = "2026-01",
            ["Status"] = "active"
        });

        sql.Insert("LoanInstallments", profile.Loans * 3, i =>
        {
            var loan = 1 + (i - 1) % profile.Loans;
            var seq = 1 + (i - 1) / profile.Loans;
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["LoanId"] = loan,
                ["Seq"] = seq,
                ["DueDate"] = new DateOnly(2026, seq, 1),
                ["Amount"] = 1000m,
                ["PaidAmount"] = 0m,
                ["Status"] = "pending"
            };
        });

        sql.Insert("LeaveBalances", employees, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["EmployeeId"] = i,
            ["Year"] = Year,
            ["EntitlementDays"] = 21m,
            ["CarriedDays"] = 0m,
            ["UsedDays"] = (decimal)(i % 5)
        });

        sql.Insert("LeaveRequests", profile.Leaves, i =>
        {
            var from = new DateOnly(2026, 1, 1).AddDays(i % 180);
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["EmployeeId"] = 1 + (i - 1) % employees,
                ["LeaveType"] = i % 3 == 0 ? "sick" : "annual",
                ["FromDate"] = from,
                ["ToDate"] = from.AddDays(1),
                ["Days"] = 2,
                ["Status"] = i % 5 == 0 ? "pending" : "approved"
            };
        });

        sql.Insert("EmployeeAdjustments", profile.Adjustments, i => new Dictionary<string, object?>
        {
            ["Id"] = i,
            ["EmployeeId"] = 1 + (i - 1) % employees,
            ["Kind"] = i % 3 == 1 ? "bonus" : "penalty",
            ["Amount"] = 50m + i % 200,
            ["Reason"] = i % 3 == 1 ? "مكافأة إنتاج" : "جزاء تأخير",
            ["EffectiveDate"] = new DateOnly(2026, 6, 1),
            ["Status"] = i % 3 == 2 ? "pending" : "approved",
            ["CreatedAt"] = new DateTime(2026, 6, 1)
        });

        sql.Insert("EmployeeContracts", profile.Contracts, i =>
        {
            var end = i % 3 == 0 ? new DateOnly(2027, 6, 1) : new DateOnly(2026, 12, 31);
            return new Dictionary<string, object?>
            {
                ["Id"] = i,
                ["EmployeeId"] = 1 + (i - 1) % employees,
                ["ContractType"] = "permanent",
                ["StartDate"] = new DateOnly(2024, 1, 1),
                ["EndDate"] = end,
                ["Salary"] = 7000m,
                ["Status"] = "active",
                ["CreatedAt"] = new DateTime(2024, 1, 1)
            };
        });
    }

    private sealed class BenchUser : ICurrentUser
    {
        public int? UserId => 1;
        public string? UserName => "bench";
        public string? FullName => "Bench";
        public string? RoleName => "admin";
        public bool CanViewCost => true;
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
    }
}
