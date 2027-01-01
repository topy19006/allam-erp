using AllamErp.Domain.Common;
using AllamErp.Application.Security;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// سطر في شجرة المخازن. <paramref name="Depth"/> صفر للمركزي، ١ لمخزن القسم،
/// و٢ للسطر التابع (أمانة العملاء تحت السبليميشن).
/// </summary>
public sealed record WarehouseTreeRow(int? WarehouseId, string Code, string Name, string KindLabel, int Depth,
    int ItemCount, decimal Qty, decimal Value, string? Note, bool IsCustodyLine,
    string Role = WarehouseTreeRoles.Branch);

/// <summary>
/// شجرة المخازن: المركزي فوق، وتحته مخازن الأقسام. مجموع الفروع = المركزي في الأصناف والقيمة،
/// وأي رصيد لسه في المركزي نفسه بيظهر في سطر لوحده عشان المعادلة تفضل مظبوطة.
/// </summary>
public sealed record WarehouseTree(IReadOnlyList<WarehouseTreeRow> Rows, int CentralItemCount, decimal CentralValue,
    int BranchItemCount, decimal BranchValue, int CentralOwnItemCount, decimal CentralOwnValue,
    decimal CustodyMetres, bool Balanced)
{
    /// <summary>الفرق بين المركزي ومجموع الفروع — صفر لما كل حاجة متوزعة.</summary>
    public decimal GapValue => RoundingPolicy.Money(CentralValue - BranchValue);
}

/// <summary>دور السطر في الشجرة — الشاشات بتقراه بدل ما تقارن نصوص أكواد مخازن ثابتة.</summary>
public static class WarehouseTreeRoles
{
    /// <summary>سطر الجذر: إجمالي المخزون كله، مش مخزن بعينه.</summary>
    public const string Total = "total";

    /// <summary>مخزن قسم (خياطة · سلك سكرين · DTF · سبليميشن).</summary>
    public const string Branch = "branch";

    /// <summary>مخزن تابع للمركزي (تام · هالك) أو رصيد المركزي نفسه.</summary>
    public const string CentralOwned = "centralOwned";

    /// <summary>سطر أمانة العملاء — قماش العميل، جرد منفصل ومش في القيمة.</summary>
    public const string Custody = "custody";

    /// <summary>مخزن نوعه مش متحدد.</summary>
    public const string Unclassified = "unclassified";
}

/// <summary>شجرة المخازن + سطر أمانة العملاء اللي تحت فرع السبليميشن.</summary>
public sealed partial class InventoryQueryService
{
    /// <summary>
    /// بتبني الشجرة من المخازن نفسها: أي مخزن نوعه قسم (خياطة/سلك/DTF/سبليميشن) بيتحط تحت المركزي،
    /// وباقي المخازن بتتجمع في المركزي. الأمانة بتظهر كسطر تابع ومش داخلة في القيمة.
    /// </summary>
    public async Task<WarehouseTree> WarehouseTreeAsync(CancellationToken cancellationToken = default)
    {
        // نفس نطاق المستخدم اللي القوايم والعمليات بيستخدموه — شجرة الأرصدة مش استثناء.
        var allowedWarehouses = _scope is null ? null : await _scope.AllowedAsync(cancellationToken);
        var warehouses = await _db.Warehouses.AsNoTracking()
            .Where(w => !w.IsDeleted && (allowedWarehouses == null || allowedWarehouses.Contains(w.Id)))
            .Select(w => new { w.Id, w.Code, w.NameAr, w.Kind, w.ParentWarehouseId })
            .ToListAsync(cancellationToken);

        var balances = await _db.StockBalances.AsNoTracking()
            .Select(b => new { b.WarehouseId, b.ItemId, b.Qty })
            .ToListAsync(cancellationToken);

        var costs = await _db.Items.AsNoTracking()
            .Select(i => new { i.Id, i.AvgCost })
            .ToDictionaryAsync(i => i.Id, i => i.AvgCost, cancellationToken);

        var perWarehouse = warehouses.ToDictionary(w => w.Id, w =>
        {
            var rows = balances.Where(b => b.WarehouseId == w.Id).ToList();
            var items = rows.Where(b => b.Qty != 0m).Select(b => b.ItemId).Distinct().Count();
            var qty = RoundingPolicy.Quantity(rows.Sum(b => b.Qty));
            var value = RoundingPolicy.Money(rows.Sum(b =>
                b.Qty * (costs.TryGetValue(b.ItemId, out var cost) ? cost : 0m)));
            return (Items: items, Qty: qty, Value: value);
        });

        // التصنيف بالنوع الصريح: مخزن القسم بنوعه، والمركزي بنوع central، وأي حاجة تانية «غير مصنف»
        // وبتطلع في سطر لوحدها بدل ما تتعدّ مركزي من غير ما حد يقرر.
        var branches = warehouses.Where(w => WarehouseKinds.IsDepartmentKind(w.Kind)).ToList();
        var explicitCentral = warehouses
            .Where(w => string.Equals(w.Kind, WarehouseKinds.Central, StringComparison.OrdinalIgnoreCase)).ToList();
        // التام والهالك ملك المخزن المركزي: بيتجمعوا في سطره، ومش «غير مصنفة».
        var centralOwned = warehouses.Where(w => WarehouseKinds.IsCentralOwned(w.Kind)).ToList();
        var unclassified = warehouses
            .Where(w => !WarehouseKinds.IsDepartmentKind(w.Kind)
                        && !explicitCentral.Contains(w)
                        && !centralOwned.Contains(w))
            .ToList();

        // قاعدة قديمة: لو مفيش ولا مخزن متسجل «central»، بنعرض غير المصنف في سطر المركزي
        // وبيكتب إن نوعه مش مضبوط — مش بنسيب الشجرة من غير مركزي.
        // والتام والهالك بيتجمعوا في سطر المركزي في الحالتين، لأنهم تابعينه بالنوع.
        var central = explicitCentral.Count > 0
            ? explicitCentral.Concat(centralOwned).ToList()
            : unclassified.Concat(centralOwned).ToList();
        var centralNote = explicitCentral.Count > 0 && unclassified.Count > 0
            ? "فيه مخازن نوعها مش متحدد — اضبطها من «ضبط شجرة المخازن»"
            : explicitCentral.Count == 0
                ? "مفيش مخزن متسجل بنوع «central» — السطر ده بيجمع المخازن غير المصنفة. اضبط النوع من «ضبط شجرة المخازن»"
                : null;

        var branchItems = branches.Sum(b => perWarehouse[b.Id].Items);
        var branchValue = RoundingPolicy.Money(branches.Sum(b => perWarehouse[b.Id].Value));
        var extraItems = explicitCentral.Count > 0 ? unclassified.Sum(u => perWarehouse[u.Id].Items) : 0;
        var extraValue = explicitCentral.Count > 0
            ? RoundingPolicy.Money(unclassified.Sum(u => perWarehouse[u.Id].Value))
            : 0m;
        var centralItems = branchItems + central.Sum(c => perWarehouse[c.Id].Items) + extraItems;
        var centralValue = RoundingPolicy.Money(branchValue + central.Sum(c => perWarehouse[c.Id].Value) + extraValue);

        var custodyBalances = await _db.CustomerCustodies.AsNoTracking()
            .Where(c => !c.IsDeleted)
            .Select(c => c.Balance)
            .ToListAsync(cancellationToken);
        var custodyMetres = RoundingPolicy.Quantity(custodyBalances.Sum());

        // كل سطر في الشجرة بقى مخزن متسجل في جدول المخازن بمعرّفه: مفيش سطر مركّب ولا سطر
        // ثابت في الكود. اللي بيتجمع في سطر الجذر هو الإجمالي بس (سطر عرض، مش مخزن).
        var custodyWarehouse = warehouses.FirstOrDefault(w => WarehouseKinds.IsCustody(w.Kind));
        var centralWarehouse = explicitCentral.FirstOrDefault();

        var rows = new List<WarehouseTreeRow>
        {
            new(null, "CENTER", centralWarehouse?.NameAr ?? "المخزن المركزي", "المركزي", 0,
                centralItems, RoundingPolicy.Quantity(warehouses.Sum(w => perWarehouse[w.Id].Qty)), centralValue,
                centralNote, false, WarehouseTreeRoles.Total)
        };

        var custodyLineAdded = false;
        foreach (var branch in branches
                     .OrderBy(b => DepartmentOrder(DepartmentOf(b.Kind)))
                     .ThenBy(b => b.Code, StringComparer.Ordinal))
        {
            var numbers = perWarehouse[branch.Id];
            var department = DepartmentOf(branch.Kind);
            rows.Add(new WarehouseTreeRow(branch.Id, branch.Code, branch.NameAr,
                Departments.TitleAr(department), 1, numbers.Items, numbers.Qty, numbers.Value, null, false,
                WarehouseTreeRoles.Branch));

            // أمانة العملاء بتظهر مرة واحدة تحت أول فرع سبليميشن: باينة في المخزن، وبتتجرد لوحدها، ومش في القيمة.
            if (department == SubDepartment && !custodyLineAdded && custodyWarehouse is not null)
            {
                custodyLineAdded = true;
                rows.Add(CustodyRow(custodyWarehouse.Id, custodyWarehouse.Code, custodyWarehouse.NameAr, custodyMetres, 2));
            }
        }

        // لو مفيش فرع سبليميشن خالص، سطر الأمانة بيتحط تحت المركزي — أمتار العميل ماتختفيش من الشجرة.
        if (!custodyLineAdded && custodyWarehouse is not null)
        {
            rows.Add(CustodyRow(custodyWarehouse.Id, custodyWarehouse.Code, custodyWarehouse.NameAr, custodyMetres, 1));
        }

        // التام والهالك: كل مخزن بسطر وبمعرّفه. قبل كده كانوا بيتجمعوا في سطر «متبقي في المركزي»،
        // فمخزن ليه رصيد مسجّل ماكانش ليه سطر في الشجرة أصلاً.
        foreach (var warehouse in centralOwned
                     .Where(w => !WarehouseKinds.IsCustody(w.Kind))
                     .OrderBy(w => w.Code, StringComparer.Ordinal))
        {
            var numbers = perWarehouse[warehouse.Id];
            rows.Add(new WarehouseTreeRow(warehouse.Id, warehouse.Code, warehouse.NameAr,
                WarehouseTreeService.KindLabel(warehouse.Kind), 1, numbers.Items, numbers.Qty, numbers.Value,
                null, false, WarehouseTreeRoles.CentralOwned));
        }

        // رصيد المخزن المركزي نفسه (لو فيه) بسطر منفصل، لأن سطر الجذر بيعرض الإجمالي مش رصيده هو.
        foreach (var warehouse in explicitCentral.OrderBy(w => w.Code, StringComparer.Ordinal))
        {
            var numbers = perWarehouse[warehouse.Id];
            if (numbers.Items == 0 && numbers.Qty == 0m && numbers.Value == 0m) continue;

            rows.Add(new WarehouseTreeRow(warehouse.Id, warehouse.Code, warehouse.NameAr + " — رصيده المباشر",
                "المركزي", 1, numbers.Items, numbers.Qty, numbers.Value,
                "الرصيد اللي لسه في المخزن المركزي نفسه — بيتحول لقسم بنقل مخزني", false,
                WarehouseTreeRoles.CentralOwned));
        }

        // أي مخزن نوعه مش متحدد: بسطر وبمعرّفه كمان — حتى لو رصيده صفر. قبل كده كان بيتخطّى
        // لو صفر، بينما التام والهالك والأمانة بيظهروا دايمًا، فالمستخدم يعمل مخزن ويشوفه في
        // ضبط الشجرة والفلاتر ومايشوفوش في الأرصدة فيفتكر إن الإنشاء فشل. الإخفاء آخر حل.
        foreach (var warehouse in unclassified.OrderBy(w => w.Code, StringComparer.Ordinal))
        {
            var numbers = perWarehouse[warehouse.Id];

            rows.Add(new WarehouseTreeRow(warehouse.Id, warehouse.Code, warehouse.NameAr,
                WarehouseTreeService.KindLabel(warehouse.Kind), 1, numbers.Items, numbers.Qty, numbers.Value,
                explicitCentral.Count > 0
                    ? "نوعه مش متحدد (مش قسم ومش مركزي) — اضبطه من «ضبط شجرة المخازن»"
                    : "نوعه مش متحدد — بيتحسب مع المركزي لحد ما يضبط نوعه من «ضبط شجرة المخازن»",
                false, WarehouseTreeRoles.Unclassified));
        }

        // رصيد «المركزي نفسه» = سطور المخزن المركزي المتسجل + التام والهالك (بيتحسبوا عليه في المعادلة).
        var centralOwnItems = central.Sum(c => perWarehouse[c.Id].Items);
        var centralOwnValue = RoundingPolicy.Money(central.Sum(c => perWarehouse[c.Id].Value));

        var balanced = branchItems == centralItems && branchValue == centralValue;
        return new WarehouseTree(rows, centralItems, centralValue, branchItems, branchValue,
            centralOwnItems, centralOwnValue, custodyMetres, balanced);
    }

    /// <summary>
    /// سطر أمانة العملاء من سجل المخزن نفسه: الكود والاسم من جدول المخازن، والأمتار من كشف
    /// الأمانة. القيمة صفر لأن القماش ملك العميل ومش داخل في قيمة المخزون.
    /// </summary>
    private static WarehouseTreeRow CustodyRow(int custodyWarehouseId, string code, string name,
        decimal custodyMetres, int depth) =>
        new(custodyWarehouseId, code, name, "جرد منفصل", depth, 0,
            custodyMetres, 0m,
            $"+ {custodyMetres.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} م أمانة عملاء " +
            "— جرد منفصل · مش في القيمة", true, WarehouseTreeRoles.Custody);

    /// <summary>ترتيب الأقسام تحت المركزي: الخياطة، السلك سكرين، DTF، السبليميشن.</summary>
    private static int DepartmentOrder(string department) => department switch
    {
        SewingDepartment => 0,
        SilkDepartment => 1,
        DtfDepartment => 2,
        SubDepartment => 3,
        _ => 9
    };
}
