using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>عقدة في شجرة الحسابات: رصيد الحساب نفسه + مجموع كل ما تحته.</summary>
public sealed record AccountTreeNode(
    int Id,
    string Code,
    string Name,
    string AccountType,
    string NormalSide,
    bool IsHeader,
    bool IsActive,
    int Depth,
    decimal OwnBalance,
    decimal RollupBalance,
    int MovementCount,
    IReadOnlyList<string> MappingKeys,
    IReadOnlyList<AccountTreeNode> Children)
{
    public string TypeLabel => AccountTaxonomy.TypeLabel(AccountType);
    public string SideLabel => NormalSide == "debit" ? "مدين" : "دائن";
    public bool HasChildren => Children.Count > 0;
    public bool HasMovement => MovementCount > 0;
}

/// <summary>أسماء وأنواع الحسابات في مكان واحد — الشجرة والتحقق بيقروا من هنا.</summary>
public static class AccountTaxonomy
{
    public const string Asset = "asset";
    public const string Liability = "liability";
    public const string Equity = "equity";
    public const string Revenue = "revenue";
    public const string Expense = "expense";

    public static readonly string[] Types = { Asset, Liability, Equity, Revenue, Expense };

    public static string TypeLabel(string type) => type switch
    {
        Asset => "أصول",
        Liability => "التزامات",
        Equity => "حقوق ملكية",
        Revenue => "إيرادات",
        Expense => "مصروفات",
        _ => type
    };

    /// <summary>الطبيعة الافتراضية: الأصول والمصروفات مدينة، والباقي دائن.</summary>
    public static string DefaultSide(string type) => type is Asset or Expense ? "debit" : "credit";

    public static bool IsKnown(string type) => Array.IndexOf(Types, type) >= 0;
}

/// <summary>طلب إضافة أو تعديل حساب من شجرة الحسابات.</summary>
public sealed record AccountEditRequest(
    int? Id,
    string Code,
    string Name,
    string AccountType,
    string? NormalSide,
    int? ParentId,
    bool IsHeader,
    bool IsActive);

/// <summary>سطر ربط: مفتاح منطقي في الكود ← حساب حقيقي في الدليل.</summary>
public sealed record AccountMappingRow(string MappingKey, string MappingTitle, string? AccountCode,
    string? AccountName, bool IsMissing, bool IsWrongNature);

/// <summary>لقطة لوحة قسم الحسابات: الأرصدة اللي بتفرق للمحاسب في أول الشاشة.</summary>
public sealed record AccountingHubSnapshot(
    DateOnly AsOf,
    decimal CashAndBank,
    decimal Receivable,
    decimal Payable,
    decimal VatDue,
    decimal InventoryValue,
    decimal MonthRevenue,
    decimal MonthExpense,
    decimal MonthProfit,
    decimal TotalAssets,
    decimal TotalLiabilities,
    decimal TrialDebit,
    decimal TrialCredit,
    int AccountCount,
    int LeafAccountCount,
    int PostedThisMonth,
    int DraftCount,
    int OverdueOpenPeriods,
    int UnmappedKeys,
    IReadOnlyList<AccountingHubEntry> RecentEntries,
    IReadOnlyList<AccountingHubAlert> Alerts)
{
    public bool IsBalanced => Math.Abs(TrialDebit - TrialCredit) < 0.01m;
    public decimal TrialDifference => RoundingPolicy.Money(TrialDebit - TrialCredit);
}

public sealed record AccountingHubEntry(int Id, string Number, DateOnly Date, string? Description, string JournalType,
    decimal Amount, bool IsPosted)
{
    public string DateLabel => Date.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
    public string TypeLabel => JournalType switch
    {
        "manual" => "يدوي",
        "system" => "تلقائي",
        "reversal" => "قيد عكسي",
        "opening" => "افتتاحي",
        "closing" => "إقفال",
        _ => JournalType
    };
}

public sealed record AccountingHubAlert(string Kind, string Title, string Detail, string ScreenKey);

/// <summary>
/// قسم الحسابات: دليل الحسابات (الشجرة والربط) ولقطة القسم. القراءة من الدفاتر نفسها،
/// وكل كتابة هنا على الحسابات فقط — القيود بتمر من JournalPostingService ومش بتتعدل.
/// </summary>
public sealed partial class AccountingSectionService
{
    private readonly IAppDbContext _db;
    private readonly AccountingService _accounting;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public AccountingSectionService(IAppDbContext db, AccountingService accounting, JournalPostingService posting,
        IAuditWriter audit, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _accounting = accounting;
        _posting = posting;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    // ===== دليل الحسابات =====

    /// <summary>
    /// الشجرة كاملة: الأب من ParentId، ولو مش متسجل بيرجع لبادئة الكود (1110 تحت 11 تحت 1)،
    /// فالبيانات القديمة اللي اتزرعت من غير أب بتظهر شجرة برضه.
    /// </summary>
    public async Task<IReadOnlyList<AccountTreeNode>> ChartTreeAsync(bool includeInactive,
        CancellationToken cancellationToken = default)
    {
        var accounts = await _db.Accounts.AsNoTracking()
            .OrderBy(a => a.Code)
            .Select(a => new
            {
                a.Id, a.Code, a.Name, a.AccountType, a.NormalSide, a.IsHeader, a.IsActive, a.ParentId
            })
            .ToListAsync(cancellationToken);

        if (!includeInactive) accounts = accounts.Where(a => a.IsActive).ToList();

        var balances = await AccountBalancesAsync(cancellationToken);
        var movements = await AccountMovementCountsAsync(cancellationToken);
        var mappings = await _db.AccountMappings.AsNoTracking().ToListAsync(cancellationToken);

        var parentOf = ResolveParents(accounts.Select(a => (a.Id, a.Code, a.ParentId, a.IsHeader)).ToList());

        var nodes = accounts.ToDictionary(
            a => a.Id,
            a => new AccountTreeNode(
                a.Id, a.Code, a.Name, a.AccountType, a.NormalSide, a.IsHeader, a.IsActive,
                DepthOf(a.Code, parentOf, accounts.ToDictionary(x => x.Id, x => x.Code)),
                balances.GetValueOrDefault(a.Id),
                0m,
                movements.GetValueOrDefault(a.Id),
                mappings.Where(m => m.AccountCode == a.Code).Select(m => m.MappingKey).OrderBy(k => k).ToList(),
                Array.Empty<AccountTreeNode>()));

        // الأب اللي مش ظاهر في الشجرة (حساب موقوف ومخفي) بيتعامل كأن مفيش أب، فالابن ميضيعش.
        var visibleParentOf = accounts.ToDictionary(
            a => a.Id,
            a => parentOf.TryGetValue(a.Id, out var parent) && parent is not null && nodes.ContainsKey(parent.Value)
                ? parent
                : null);

        var childrenOf = accounts
            .Where(a => visibleParentOf[a.Id] is not null)
            .GroupBy(a => visibleParentOf[a.Id]!.Value)
            .ToDictionary(g => g.Key, g => g.Select(a => a.Id).OrderBy(id => nodes[id].Code).ToList());

        AccountTreeNode Build(int id)
        {
            var node = nodes[id];
            if (!childrenOf.TryGetValue(id, out var childIds) || childIds.Count == 0)
                return node with { RollupBalance = node.OwnBalance };

            var children = childIds.Select(Build).ToList();
            return node with { Children = children, RollupBalance = node.OwnBalance + children.Sum(c => c.RollupBalance) };
        }

        var roots = accounts
            .Where(a => visibleParentOf[a.Id] is null)
            .Select(a => a.Id)
            .OrderBy(id => nodes[id].Code)
            .ToList();

        return roots.Select(Build).ToList();
    }

    /// <summary>أب كل حساب: المسجل، وإلا أقرب بادئة كود أطول منه.</summary>
    private static Dictionary<int, int?> ResolveParents(IReadOnlyList<(int Id, string Code, int? ParentId, bool IsHeader)> accounts)
    {
        var byCode = accounts
            .GroupBy(a => a.Code)
            .ToDictionary(g => g.Key, g => g.First().Id);
        var headerCodes = accounts.Where(a => a.IsHeader).Select(a => a.Code).OrderByDescending(c => c.Length).ToList();

        var result = new Dictionary<int, int?>(accounts.Count);
        foreach (var account in accounts)
        {
            if (account.ParentId is int parentId && accounts.Any(a => a.Id == parentId))
            {
                result[account.Id] = parentId;
                continue;
            }

            var prefix = headerCodes
                .Where(code => code.Length < account.Code.Length
                               && account.Code.StartsWith(code, StringComparison.Ordinal)
                               && byCode[code] != account.Id)
                .OrderByDescending(code => code.Length)
                .FirstOrDefault();

            result[account.Id] = prefix is null ? null : byCode[prefix];
        }

        return result;
    }

    private static int DepthOf(string code, IReadOnlyDictionary<int, int?> parentOf, IReadOnlyDictionary<int, string> codeOf,
        int guard = 0)
    {
        if (guard > 12) return 0;
        var id = codeOf.FirstOrDefault(pair => pair.Value == code).Key;
        if (id == 0 || !parentOf.TryGetValue(id, out var parent) || parent is null) return 0;
        return 1 + DepthOf(codeOf[parent.Value], parentOf, codeOf, guard + 1);
    }

    private async Task<Dictionary<int, decimal>> AccountBalancesAsync(CancellationToken cancellationToken,
        DateOnly? asOf = null)
    {
        var query = from line in _db.JournalLines
                    join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
                    where entry.IsPosted
                    select new { line.AccountId, line.Debit, line.Credit, entry.EntryDate };

        if (asOf is not null) query = query.Where(x => x.EntryDate <= asOf);

        var rows = await query
            .GroupBy(x => x.AccountId)
            .Select(g => new { AccountId = g.Key, Balance = g.Sum(x => x.Debit - x.Credit) })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.AccountId, r => RoundingPolicy.Money(r.Balance));
    }

    private async Task<Dictionary<int, int>> AccountMovementCountsAsync(CancellationToken cancellationToken)
    {
        var rows = await (
                from line in _db.JournalLines
                join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
                where entry.IsPosted
                group line by line.AccountId
                into g
                select new { AccountId = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.AccountId, r => r.Count);
    }

    /// <summary>
    /// إضافة أو تعديل حساب. القواعد: كود فريد، النوع معروف، الأب لازم يكون حساب رئيسي من نفس النوع،
    /// والحساب اللي عليه حركة ميتغيرش كوده ولا نوعه ولا يتحول لحساب رئيسي.
    /// </summary>
    public async Task<Result<Account>> SaveAccountAsync(AccountEditRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure<Account>(new Error("accounts.permission", "تعديل دليل الحسابات محتاج صلاحية تعديل على الحسابات"));

        var code = (request.Code ?? string.Empty).Trim();
        var name = (request.Name ?? string.Empty).Trim();
        var type = (request.AccountType ?? string.Empty).Trim().ToLowerInvariant();
        var side = string.IsNullOrWhiteSpace(request.NormalSide) ? AccountTaxonomy.DefaultSide(type) : request.NormalSide.Trim();

        if (code.Length == 0) return Result.Failure<Account>(new Error("accounts.code", "كود الحساب مطلوب"));
        if (code.Any(c => !char.IsDigit(c)))
            return Result.Failure<Account>(new Error("accounts.code", "كود الحساب أرقام فقط"));
        if (name.Length == 0) return Result.Failure<Account>(new Error("accounts.name", "اسم الحساب مطلوب"));
        if (!AccountTaxonomy.IsKnown(type))
            return Result.Failure<Account>(new Error("accounts.type", "نوع الحساب غير معروف"));
        if (side is not ("debit" or "credit"))
            return Result.Failure<Account>(new Error("accounts.side", "طبيعة الحساب مدين أو دائن"));

        var duplicate = await _db.Accounts.AnyAsync(a => a.Code == code && a.Id != (request.Id ?? 0), cancellationToken);
        if (duplicate) return Result.Failure<Account>(new Error("accounts.duplicate", $"الكود {code} مستخدم بالفعل"));

        Account? parent = null;
        if (request.ParentId is int parentId)
        {
            parent = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == parentId, cancellationToken);
            if (parent is null) return Result.Failure<Account>(new Error("accounts.parent", "الحساب الأب غير موجود"));
            if (!parent.IsHeader)
                return Result.Failure<Account>(new Error("accounts.parentLeaf", "الحساب الأب لازم يكون حسابًا رئيسيًا"));
            if (!string.Equals(parent.AccountType, type, StringComparison.Ordinal))
                return Result.Failure<Account>(new Error("accounts.parentType", "نوع الحساب لازم يطابق نوع الأب"));
            if (!code.StartsWith(parent.Code, StringComparison.Ordinal) || code.Length <= parent.Code.Length)
                return Result.Failure<Account>(new Error("accounts.parentCode",
                    $"كود الحساب لازم يبدأ بكود الأب {parent.Code} ويكون أطول منه"));
        }

        Account account;
        if (request.Id is int id)
        {
            var existing = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
            if (existing is null) return Result.Failure<Account>(new Error("accounts.missing", "الحساب غير موجود"));
            account = existing;

            var movementCount = await MovementCountAsync(account.Id, cancellationToken);
            if (movementCount > 0)
            {
                if (!string.Equals(account.Code, code, StringComparison.Ordinal))
                    return Result.Failure<Account>(new Error("accounts.codeLocked",
                        "الحساب عليه حركة — الكود ميتغيرش. الصح: حساب جديد وتحويل الرصيد بقيد"));
                if (!string.Equals(account.AccountType, type, StringComparison.Ordinal))
                    return Result.Failure<Account>(new Error("accounts.typeLocked", "الحساب عليه حركة — النوع ميتغيرش"));
                if (request.IsHeader)
                    return Result.Failure<Account>(new Error("accounts.headerLocked",
                        "الحساب عليه حركة — مينفعش يتحول لحساب رئيسي"));
            }

            var children = await _db.Accounts.CountAsync(a => a.ParentId == account.Id, cancellationToken);
            if (children > 0 && !request.IsHeader)
                return Result.Failure<Account>(new Error("accounts.hasChildren",
                    "الحساب تحته حسابات فرعية — لازم يفضل رئيسيًا"));
        }
        else
        {
            account = new Account { Balance = 0m };
            _db.Accounts.Add(account);
        }

        account.Code = code;
        account.Name = name;
        account.AccountType = type;
        account.NormalSide = side;
        account.ParentId = request.ParentId;
        account.IsHeader = request.IsHeader;
        account.IsActive = request.IsActive;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("accounts.save", nameof(Account), account.Id.ToString(),
            reason: $"{code} {name}", cancellationToken: cancellationToken);

        return Result.Success(account);
    }

    /// <summary>تفعيل أو إيقاف حساب. الإيقاف ممنوع لو عليه حركة أو رصيد أو تحته حسابات.</summary>
    public async Task<Result> SetAccountActiveAsync(int accountId, bool active,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure(new Error("accounts.permission", "تعديل دليل الحسابات محتاج صلاحية تعديل على الحسابات"));

        var account = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == accountId, cancellationToken);
        if (account is null) return Result.Failure(new Error("accounts.missing", "الحساب غير موجود"));
        if (account.IsActive == active) return Result.Success();

        if (!active)
        {
            var movementCount = await MovementCountAsync(account.Id, cancellationToken);
            if (movementCount > 0)
                return Result.Failure(new Error("accounts.inUse", "الحساب عليه حركة — مينفعش يتوقف"));

            var children = await _db.Accounts.CountAsync(a => a.ParentId == account.Id, cancellationToken);
            if (children > 0)
                return Result.Failure(new Error("accounts.hasChildren", "الحساب تحته حسابات — مينفعش يتوقف"));

            // الرصيد من سطور القيود المرحّلة — مش من العمود المخزّن (اللي ممكن يزيغ لو
            // الـtransaction الخارجي اترولّباك بعد ما الرصيد اتحدّث في الذاكرة).
            var ledgerBalance = RoundingPolicy.Money(await (
                from line in _db.JournalLines
                join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
                where entry.IsPosted && line.AccountId == account.Id
                select (decimal?)(line.Debit - line.Credit)).SumAsync(cancellationToken) ?? 0m);
            if (ledgerBalance != 0m)
                return Result.Failure(new Error("accounts.hasBalance", "الحساب عليه رصيد — مينفعش يتوقف"));
        }

        account.IsActive = active;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync(active ? "accounts.activate" : "accounts.deactivate", nameof(Account),
            account.Id.ToString(), reason: account.Code, cancellationToken: cancellationToken);
        return Result.Success();
    }

    private async Task<int> MovementCountAsync(int accountId, CancellationToken cancellationToken) =>
        await (from line in _db.JournalLines
               join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
               where entry.IsPosted && line.AccountId == accountId
               select line.Id).CountAsync(cancellationToken);

    // ===== ربط المفاتيح المحاسبية =====

    /// <summary>كل مفاتيح النظام مع الحساب اللي بيربطها — والمفقود منها بيتعلّم.</summary>
    public async Task<IReadOnlyList<AccountMappingRow>> MappingsAsync(CancellationToken cancellationToken = default)
    {
        var mappings = await _db.AccountMappings.AsNoTracking().ToListAsync(cancellationToken);
        var accounts = await _db.Accounts.AsNoTracking()
            .Select(a => new { a.Code, a.Name, a.AccountType, a.IsHeader })
            .ToListAsync(cancellationToken);
        var byCode = accounts.ToDictionary(a => a.Code, a => a);

        var rows = new List<AccountMappingRow>(AccountKeys.All.Length);
        foreach (var key in AccountKeys.All)
        {
            var mapping = mappings.FirstOrDefault(m => string.Equals(m.MappingKey, key, StringComparison.OrdinalIgnoreCase));
            var account = mapping is null ? null : byCode.GetValueOrDefault(mapping.AccountCode);
            rows.Add(new AccountMappingRow(
                key,
                MappingTitle(key),
                mapping?.AccountCode,
                account?.Name,
                mapping is null || account is null,
                account is not null && (account.IsHeader || !NatureMatches(key, account.AccountType))));
        }

        return rows;
    }

    /// <summary>ربط مفتاح بحساب: الحساب لازم يكون موجود، فرعي، ومتفعّل.</summary>
    public async Task<Result> SaveMappingAsync(string mappingKey, string accountCode,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure(new Error("mapping.permission", "ربط الحسابات محتاج صلاحية تعديل على الحسابات"));

        if (Array.IndexOf(AccountKeys.All, mappingKey) < 0)
            return Result.Failure(new Error("mapping.key", "المفتاح المحاسبي غير معروف"));

        var code = (accountCode ?? string.Empty).Trim();
        var account = await _db.Accounts.FirstOrDefaultAsync(a => a.Code == code, cancellationToken);
        if (account is null) return Result.Failure(new Error("mapping.account", "الحساب غير موجود"));
        if (account.IsHeader)
            return Result.Failure(new Error("mapping.header", "الربط بيتعمل على حساب فرعي مش رئيسي"));
        if (!account.IsActive)
            return Result.Failure(new Error("mapping.inactive", "الحساب موقوف — فعّله الأول"));
        if (!NatureMatches(mappingKey, account.AccountType))
            return Result.Failure(new Error("mapping.nature",
                $"طبيعة الحساب ({AccountTaxonomy.TypeLabel(account.AccountType)}) مش مناسبة للمفتاح «{MappingTitle(mappingKey)}»"));

        var mapping = await _db.AccountMappings
            .FirstOrDefaultAsync(m => m.MappingKey == mappingKey, cancellationToken);
        if (mapping is null)
        {
            mapping = new AccountMapping { MappingKey = mappingKey };
            _db.AccountMappings.Add(mapping);
        }

        var previous = mapping.AccountCode;
        mapping.AccountCode = code;
        mapping.Description = MappingTitle(mappingKey);

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("mapping.save", nameof(AccountMapping), mappingKey,
            oldValueJson: previous, newValueJson: code, cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>المفاتيح اللي طبيعتها معروفة: الربط على نوع مختلف بيطلع قيود في الحساب الغلط.</summary>
    private static bool NatureMatches(string key, string accountType) => key switch
    {
        AccountKeys.Cash or AccountKeys.Bank or AccountKeys.AccountsReceivable or AccountKeys.Inventory
            or AccountKeys.LoansReceivable or AccountKeys.InputVat or AccountKeys.FixedAssets
            or AccountKeys.AccumulatedDepreciation => accountType is AccountTaxonomy.Asset,

        AccountKeys.AccountsPayable or AccountKeys.OutputVat or AccountKeys.SalariesPayable
            or AccountKeys.WithholdingTax or AccountKeys.CustomerAdvances or AccountKeys.IncomeTaxPayable
            or AccountKeys.SocialInsurancePayable or AccountKeys.EndOfServiceProvision
            or AccountKeys.CommissionsPayable => accountType is AccountTaxonomy.Liability,

        AccountKeys.OpeningBalanceEquity or AccountKeys.RetainedEarnings => accountType is AccountTaxonomy.Equity,

        AccountKeys.SalesRevenue or AccountKeys.PrintingRevenue or AccountKeys.OtherRevenue
            or AccountKeys.DiscountsAllowed => accountType is AccountTaxonomy.Revenue,

        AccountKeys.CostOfGoodsSold or AccountKeys.DirectWages or AccountKeys.OperatingExpenses
            or AccountKeys.SalariesExpense or AccountKeys.DepreciationExpense or AccountKeys.BankFees
            or AccountKeys.CommissionsExpense or AccountKeys.ScrapExpense or AccountKeys.SocialInsuranceExpense
            or AccountKeys.EndOfServiceExpense or AccountKeys.CashVariance
            or AccountKeys.RoundingDifference or AccountKeys.FxDifference
            or AccountKeys.BankAdjustments => accountType is AccountTaxonomy.Expense,

        _ => true
    };

    private static string MappingTitle(string key) => key switch
    {
        AccountKeys.Cash => "الخزينة النقدية",
        AccountKeys.Bank => "البنك",
        AccountKeys.AccountsReceivable => "عملاء (مدينون)",
        AccountKeys.AccountsPayable => "موردون (دائنون)",
        AccountKeys.Inventory => "المخزون",
        AccountKeys.SalesRevenue => "إيراد المبيعات",
        AccountKeys.PrintingRevenue => "إيراد الطباعة",
        AccountKeys.OtherRevenue => "إيرادات أخرى",
        AccountKeys.OutputVat => "ضريبة المخرجات",
        AccountKeys.InputVat => "ضريبة المدخلات",
        AccountKeys.CostOfGoodsSold => "تكلفة المبيعات",
        AccountKeys.DirectWages => "أجور مباشرة",
        AccountKeys.OperatingExpenses => "مصروفات تشغيل",
        AccountKeys.SalariesExpense => "رواتب وأجور",
        AccountKeys.SalariesPayable => "رواتب مستحقة",
        AccountKeys.LoansReceivable => "سلف العاملين",
        AccountKeys.CustomerAdvances => "دفعات مقدمة من العملاء",
        AccountKeys.DepreciationExpense => "مصروف الإهلاك",
        AccountKeys.AccumulatedDepreciation => "مجمع الإهلاك",
        AccountKeys.FixedAssets => "الأصول الثابتة",
        AccountKeys.RetainedEarnings => "أرباح محتجزة",
        AccountKeys.OpeningBalanceEquity => "أرصدة افتتاحية",
        AccountKeys.DiscountsAllowed => "خصومات مسموحة",
        AccountKeys.WithholdingTax => "ضريبة خصم وإضافة",
        AccountKeys.BankFees => "مصاريف بنكية",
        AccountKeys.IncomeTaxPayable => "ضريبة كسب العمل مستحقة",
        AccountKeys.SocialInsurancePayable => "تأمينات اجتماعية مستحقة",
        AccountKeys.SocialInsuranceExpense => "مصروف التأمينات",
        AccountKeys.EndOfServiceProvision => "مخصص نهاية الخدمة",
        AccountKeys.EndOfServiceExpense => "مصروف نهاية الخدمة",
        AccountKeys.CashVariance => "فروق جرد الخزينة",
        AccountKeys.RoundingDifference => "فروق تقريب",
        AccountKeys.FxDifference => "فروق عملة",
        AccountKeys.BankAdjustments => "تسويات بنكية",
        AccountKeys.CommissionsExpense => "عمولات مندوبين",
        AccountKeys.CommissionsPayable => "عمولات مستحقة",
        AccountKeys.ScrapExpense => "هالك وتالف",
        _ => key
    };

    // ===== لوحة القسم =====

    /// <summary>لقطة أول الشاشة: أرصدة الدفاتر، صافي الشهر، واللي محتاج تصرف.</summary>
    public async Task<AccountingHubSnapshot> HubAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        var balances = await AccountBalancesAsync(cancellationToken, today);
        var accounts = await _db.Accounts.AsNoTracking()
            .Select(a => new { a.Id, a.Code, a.AccountType, a.IsHeader, a.IsActive })
            .ToListAsync(cancellationToken);

        decimal BalanceOf(string key)
        {
            var code = _db.AccountMappings.AsNoTracking()
                .Where(m => m.MappingKey == key).Select(m => m.AccountCode).FirstOrDefault();
            if (code is null) return 0m;
            var account = accounts.FirstOrDefault(a => a.Code == code);
            return account is null ? 0m : balances.GetValueOrDefault(account.Id);
        }

        var cash = BalanceOf(AccountKeys.Cash);
        var bank = BalanceOf(AccountKeys.Bank);
        var receivable = BalanceOf(AccountKeys.AccountsReceivable);
        var payable = -BalanceOf(AccountKeys.AccountsPayable);
        var outputVat = -BalanceOf(AccountKeys.OutputVat);
        var inputVat = BalanceOf(AccountKeys.InputVat);
        var inventory = BalanceOf(AccountKeys.Inventory);

        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthRows = await (
                from line in _db.JournalLines
                join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
                join account in _db.Accounts on line.AccountId equals account.Id
                where entry.IsPosted && entry.EntryDate >= monthStart && entry.EntryDate <= today
                      && (account.AccountType == AccountTaxonomy.Revenue || account.AccountType == AccountTaxonomy.Expense)
                select new { account.AccountType, line.Debit, line.Credit })
            .ToListAsync(cancellationToken);

        var revenue = RoundingPolicy.Money(monthRows.Where(r => r.AccountType == AccountTaxonomy.Revenue)
            .Sum(r => r.Credit - r.Debit));
        var expense = RoundingPolicy.Money(monthRows.Where(r => r.AccountType == AccountTaxonomy.Expense)
            .Sum(r => r.Debit - r.Credit));

        var assets = RoundingPolicy.Money(balances
            .Where(b => accounts.Any(a => a.Id == b.Key && a.AccountType == AccountTaxonomy.Asset))
            .Sum(b => b.Value));
        var liabilities = RoundingPolicy.Money(-balances
            .Where(b => accounts.Any(a => a.Id == b.Key && a.AccountType == AccountTaxonomy.Liability))
            .Sum(b => b.Value));

        var trial = await (
                from line in _db.JournalLines
                join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
                where entry.IsPosted && entry.EntryDate <= today
                select new { line.Debit, line.Credit })
            .ToListAsync(cancellationToken);

        var postedThisMonth = await _db.JournalEntries
            .CountAsync(e => e.IsPosted && e.EntryDate >= monthStart && e.EntryDate <= today, cancellationToken);
        var drafts = await _db.JournalEntries.CountAsync(e => !e.IsPosted, cancellationToken);
        var overduePeriods = await _db.FiscalPeriods
            .CountAsync(p => p.Status == FiscalStatus.Open && p.EndDate < today, cancellationToken);

        var recent = await _db.JournalEntries.AsNoTracking()
            .OrderByDescending(e => e.EntryDate).ThenByDescending(e => e.Id)
            .Take(8)
            .Select(e => new AccountingHubEntry(e.Id, e.EntryNumber, e.EntryDate, e.Description, e.JournalType,
                e.Lines.Sum(l => l.Debit), e.IsPosted))
            .ToListAsync(cancellationToken);

        var unmapped = (await MappingsAsync(cancellationToken)).Count(m => m.IsMissing || m.IsWrongNature);

        var alerts = new List<AccountingHubAlert>();
        var difference = RoundingPolicy.Money(trial.Sum(t => t.Debit) - trial.Sum(t => t.Credit));
        if (Math.Abs(difference) >= 0.01m)
            alerts.Add(new AccountingHubAlert("danger", "الميزان مش متوازن",
                $"فرق {(difference).ToString("N2", CultureInfo.InvariantCulture)} ج.م بين المدين والدائن — القيود محتاجة مراجعة", "Accounting"));

        if (drafts > 0)
            alerts.Add(new AccountingHubAlert("warning", "قيود مسودة بانتظار اعتماد",
                $"{drafts} قيد يدوي لسه مااترحّلش", "ManualJournals"));

        if (overduePeriods > 0)
            alerts.Add(new AccountingHubAlert("warning", "فترات مالية مفتوحة بعد ميعادها",
                $"{overduePeriods} فترة عدّت ومتقفلتش — الأرقام هتتغير بعد الإقفال", "PeriodClose"));

        if (unmapped > 0)
            alerts.Add(new AccountingHubAlert("warning", "مفاتيح محاسبية مش مربوطة",
                $"{unmapped} مفتاح مش مربوط بحساب صح — الترحيل التلقائي ممكن يفشل", "ChartOfAccounts"));

        var vatDue = RoundingPolicy.Money(outputVat - inputVat);
        if (Math.Abs(vatDue) >= 0.01m)
            alerts.Add(new AccountingHubAlert("info", "ضريبة الشهر",
                $"المستحق على الدفاتر لحد {today:dd/MM/yyyy}: {(vatDue).ToString("N2", CultureInfo.InvariantCulture)} ج.م", "VatReturn"));

        return new AccountingHubSnapshot(
            today,
            RoundingPolicy.Money(cash + bank),
            RoundingPolicy.Money(receivable),
            RoundingPolicy.Money(payable),
            vatDue,
            RoundingPolicy.Money(inventory),
            revenue,
            expense,
            RoundingPolicy.Money(revenue - expense),
            assets,
            liabilities,
            RoundingPolicy.Money(trial.Sum(t => t.Debit)),
            RoundingPolicy.Money(trial.Sum(t => t.Credit)),
            accounts.Count,
            accounts.Count(a => !a.IsHeader),
            postedThisMonth,
            drafts,
            overduePeriods,
            unmapped,
            recent,
            alerts);
    }
}
