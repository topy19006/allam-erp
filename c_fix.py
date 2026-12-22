import subprocess, os
os.chdir('/home/sandbox/work/allam-erp')

# 1) payroll: approved bonuses/penalties now reach the run
p = 'src/AllamErp.Application/Services/PayrollService.cs'
s = open(p, encoding='utf-8').read()

s = s.replace('''        var activeLoans = await _db.Loans.Where(l => l.Status == "active").ToListAsync(cancellationToken);''',
'''        var activeLoans = await _db.Loans.Where(l => l.Status == "active").ToListAsync(cancellationToken);

        // المكافآت والجزاءات المعتمدة في الشهر — كانت مش داخلة في المسير خالص.
        var adjustments = await _db.EmployeeAdjustments
            .Where(a => a.Status == "approved" && a.EffectiveDate >= start && a.EffectiveDate <= end)
            .ToListAsync(cancellationToken);''')

s = s.replace('''            var loan = activeLoans.FirstOrDefault(l => l.EmployeeId == employee.Id);''',
'''            var employeeAdjustments = adjustments.Where(a => a.EmployeeId == employee.Id).ToList();
            var bonusAdjustments = RoundingPolicy.Money(employeeAdjustments
                .Where(a => a.Kind == "bonus").Sum(a => a.Amount));
            var penaltyAdjustments = RoundingPolicy.Money(employeeAdjustments
                .Where(a => a.Kind == "penalty").Sum(a => a.Amount));

            var loan = activeLoans.FirstOrDefault(l => l.EmployeeId == employee.Id);''')

s = s.replace('''                bonus: RoundingPolicy.Money(overtime + employee.FixedAllowance),
                otherDeductions: RoundingPolicy.Money(loanDeduction),''',
'''                bonus: RoundingPolicy.Money(overtime + employee.FixedAllowance + bonusAdjustments),
                otherDeductions: RoundingPolicy.Money(loanDeduction + penaltyAdjustments),''')

s = s.replace('''                AllowanceAmount = employee.FixedAllowance,
                LoanDeduction = RoundingPolicy.Money(loanDeduction),''',
'''                AllowanceAmount = employee.FixedAllowance,
                BonusAmount = bonusAdjustments,
                OtherDeductions = penaltyAdjustments,
                LoanDeduction = RoundingPolicy.Money(loanDeduction),''')

open(p, 'w', encoding='utf-8').write(s)
print('payroll updated')

# 2) sidebar: C's screens highlight their parent section
p = 'src/AllamErp.Wpf/ViewModels/ShellViewModel.cs'
s = open(p, encoding='utf-8').read()
s = s.replace('''        ["HomeAlerts"] = "Dashboard",''', '''        ["HomeAlerts"] = "Dashboard",
        ["ProductionOrderSheet"] = "Production",
        ["ProductionDailyEntry"] = "Production",
        ["ProductionDelivery"] = "Production",
        ["ProductionWaste"] = "Production",
        ["ProductionSchedule"] = "Production",
        ["ProductionVariance"] = "Production",
        ["ProductionReopen"] = "Production",
        ["ProductionDistribution"] = "Production",
        ["WorkerDues"] = "Employees",
        ["Attendance"] = "Employees",
        ["Loans"] = "Employees",
        ["Leaves"] = "Employees",
        ["Adjustments"] = "Employees",
        ["EmployeeFile"] = "Employees",
        ["Settlement"] = "Employees",
        ["LabourCost"] = "Employees",
        ["PieceRates"] = "Employees",''')
open(p, 'w', encoding='utf-8').write(s)
print('sidebar map updated')

subprocess.run(['git', 'add', '-A'], check=True)
subprocess.run(['git', 'commit', '-q', '-m', 'feat(payroll): approved bonuses and penalties reach the run; map the production and HR screens to their sections'], check=True)
subprocess.run(['git', 'push', 'https://github.com/topy19006/allam-erp.git', 'HEAD:refs/heads/main'], check=True)
print('pushed')
