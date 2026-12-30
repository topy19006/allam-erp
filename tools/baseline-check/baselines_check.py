"""مراجعة مستقلة لأرقام البذور الاثنعشر.

كل رقم هنا محسوب من المدخلات الخام بـDecimal، من غير أي كود من التطبيق.
المقارنة مع الأرقام المكتوبة في التستات؛ أي فرق بيطلع بسطر FAIL.
"""

from decimal import Decimal as D

results = []


def check(name, computed, expected):
    ok = D(str(computed)) == D(str(expected))
    results.append((ok, name, computed, expected))


# ============================================================
# ١) التقارير المالية — البذرة الأساسية
# ============================================================
capital = D("50000")
sale = D("20000")
purchase = D("8000")
collected = D("11500")
opex = D("2000")
cogs = D("8000")
salaries = D("4000")

cash = capital + collected - opex - salaries
ar = sale - collected
inventory = purchase - cogs
ap = purchase

check("reports/cash closing", cash, "55500")
check("reports/AR closing", ar, "8500")
check("reports/inventory closing", inventory, "0")
check("reports/AP closing", -ap, "-8000")
check("reports/capital closing", -capital, "-50000")
check("reports/sales closing", -sale, "-20000")

movement_debit = capital + collected + sale + purchase + cogs + opex + salaries
movement_credit = (opex + salaries) + collected + cogs + ap + capital + sale
check("reports/movement debit", movement_debit, "103500")
check("reports/movement credit", movement_credit, "103500")

closing_debit = cash + ar + cogs + opex + salaries
closing_credit = ap + capital + sale
check("reports/closing debit", closing_debit, "78000")
check("reports/closing credit", closing_credit, "78000")

gross = sale - cogs
expenses = opex + salaries
net = gross - expenses
check("reports/gross profit", gross, "12000")
check("reports/expenses", expenses, "6000")
check("reports/net profit", net, "6000")

assets = cash + ar + inventory
liab = ap
equity = capital + net
check("reports/total assets", assets, "64000")
check("reports/liabilities", liab, "8000")
check("reports/equity", equity, "56000")
check("reports/assets = liab+equity", assets, liab + equity)

# الإقفال: صافي الربح دائن على الأرباح المحتجزة
check("reports/retained after close", -net, "-6000")
# إعادة الفتح: القيد العكسي بيرجّع الصفر
check("reports/retained after reopen", -net + net, "0")
extra = D("1000")
check("reports/net after extra expense", net - extra, "5000")
check("reports/retained after second close", -(net - extra), "-5000")
check("reports/assets after extra", assets - extra, "63000")

# نص السنة: تكلفة المبيعات والرواتب لسه ماترحّلوش، فالمخزون لسه بقيمته الكاملة
inventory_mid = purchase
mid_cash = capital + collected - opex
mid_assets = mid_cash + ar + inventory_mid
mid_net = sale - opex
check("reports/mid assets", mid_assets, "76000")
check("reports/mid equity", capital + mid_net, "68000")
check("reports/mid net", mid_net, "18000")

# القروش
sale2 = D("1000.01")
sale3 = D("1000.02")
opex2 = D("333.33")
check("piasters/AR closing", ar + sale2 + sale3, "10500.03")
check("piasters/cash closing", mid_cash - opex2, "59166.67")
check("piasters/revenue", sale + sale2 + sale3, "22000.03")
check("piasters/expenses", opex + opex2, "2333.33")
check("piasters/net", (sale + sale2 + sale3) - (opex + opex2), "19666.70")

# ============================================================
# ٢) تكلفة السلك سكرين
# ============================================================
qty = D("1000")
ink_red = D("2.5") / D("1000") * D("600")
ink_blue = D("2") / D("1000") * D("600")
ink_yellow = D("1.5") / D("1000") * D("500")
check("silk/ink red per piece", ink_red, "1.50")
check("silk/ink blue per piece", ink_blue, "1.20")
check("silk/ink yellow per piece", ink_yellow, "0.75")
ink_total = (ink_red + ink_blue + ink_yellow) * qty
check("silk/ink total", ink_total, "3450")

screens_total = D("120") * 4
film_total = D("80") * 3
emulsion_total = D("40") * 4
sensitizer_total = D("15") * 4
blocker, benzine, solvent = D("50"), D("30"), D("200")
blanks_total = D("4") * qty

materials = (ink_total + screens_total + film_total + emulsion_total + sensitizer_total
             + blocker + benzine + solvent + blanks_total)
check("silk/materials own account", materials, "8670")
materials_for_others = materials - blanks_total
check("silk/materials for others", materials_for_others, "4670")

labour = D("0.75") * qty
electricity = D("0.40") * qty
waste_own = materials * D("2") / D("100")
waste_others = materials_for_others * D("2") / D("100")
check("silk/waste own", waste_own, "173.40")
check("silk/waste for others", waste_others, "93.40")

total_own = materials + labour + electricity + waste_own
total_others = materials_for_others + labour + electricity + waste_others
check("silk/total own", total_own, "9993.40")
check("silk/total for others", total_others, "5913.40")
check("silk/unit cost own", total_own / qty, "9.9934")

revenue = D("12.50") * qty
profit = revenue - total_own
check("silk/profit own", profit, "2506.60")
check("silk/margin own", round(profit / revenue * 100, 1), "20.1")
check("silk/profit for others", revenue - total_others, "6586.60")
check("silk/margin for others", round((revenue - total_others) / revenue * 100, 1), "52.7")

under = D("9") * qty
check("silk/loss profit", under - total_own, "-993.40")
check("silk/loss margin", round((under - total_own) / under * 100, 1), "-11.0")

# أعمدة اللون والشبلونة
color_red = ink_red * qty + D("80")
color_blue = ink_blue * qty + D("80")
color_yellow = ink_yellow * qty + D("80")
check("silk/colour red total", color_red, "1580")
check("silk/colour red per piece", ink_red + D("80") / qty, "1.58")
check("silk/colour blue per piece", ink_blue + D("80") / qty, "1.28")
check("silk/colour yellow per piece", ink_yellow + D("80") / qty, "0.83")
colors_cost = color_red + color_blue + color_yellow
screens_cost = (D("120") + D("40") + D("15")) * 4
other_materials = blocker + benzine + solvent + blanks_total
check("silk/colours cost", colors_cost, "3690")
check("silk/screens cost", screens_cost, "700")
check("silk/other materials", other_materials, "4280")
check("silk/columns = total", colors_cost + screens_cost + other_materials + labour + electricity + waste_own,
      total_own)

# ============================================================
# ٣) كشوف الحساب والأعمار
# ============================================================
opening = D("500")
inv1, inv2 = D("10000"), D("6000")
paid = D("4000")
credit_note = D("1000")
check("statement/customer closing", opening + inv1 - paid + inv2 - credit_note, "11500")
check("statement/customer debit total", inv1 + inv2, "16000")
check("statement/customer credit total", paid + credit_note, "5000")
check("statement/customer aging total", inv1 - paid + inv2 - credit_note, "11000")
check("statement/aging over90", inv1 - paid, "6000")
check("statement/aging 31-60", inv2 - credit_note, "5000")

bill1, bill2, paid_sup = D("8000"), D("2000"), D("3000")
check("statement/supplier closing", bill1 + bill2 - paid_sup, "7000")
check("statement/supplier aging +90", bill1 - paid_sup, "5000")
check("statement/supplier aging 30", bill2, "2000")

# ============================================================
# ٤) ربحية الأمر + التقرير
# ============================================================
order_qty = D("1000")
sale_price = D("25")
sewing = D("6000") + D("4000") + D("500")
printing = D("9000") + D("500")
order_revenue = order_qty * sale_price
order_cost = sewing + printing
check("profit/order revenue", order_revenue, "25000")
check("profit/sewing cost", sewing, "10500")
check("profit/printing cost", printing, "9500")
check("profit/order cost", order_cost, "20000")
check("profit/order profit", order_revenue - order_cost, "5000")
check("profit/order margin", round((order_revenue - order_cost) / order_revenue * 100, 1), "20.0")
job_revenue = D("1000") * D("12.50")
check("profit/job revenue", job_revenue, "12500")
check("profit/job profit", job_revenue - printing, "3000")
check("profit/summary total cost", sewing + printing + D("0"), "20000")

# ============================================================
# ٥) دورة الحياة
# ============================================================
life_qty = D("100")
unit_cost = D("40")
life_price = D("120")
piece_rate = D("10")
life_collected = D("5000")
returned = D("10")

life_material = life_qty * unit_cost
life_wages = life_qty * piece_rate
life_cost = life_material + life_wages
life_revenue = life_qty * life_price
life_return = returned * life_price
check("lifecycle/quote total", life_revenue, "12000")
check("lifecycle/material cost", life_material, "4000")
check("lifecycle/wages", life_wages, "1000")
check("lifecycle/order cost", life_cost, "5000")
check("lifecycle/order profit", life_revenue - life_cost, "7000")
check("lifecycle/margin", round((life_revenue - life_cost) / life_revenue * 100, 2), "58.33")
check("lifecycle/return value", life_return, "1200")
check("lifecycle/customer balance", life_revenue - life_collected - life_return, "5800")
check("lifecycle/closing stock", D("100") - life_qty + returned, "10")
check("lifecycle/cash", life_collected, "5000")
check("lifecycle/aging", life_revenue - life_collected - life_return, "5800")

# الإغلاق
check("close/actual cost", life_cost, "5000")
check("close/profit", life_revenue - life_cost, "7000")
check("close/second close cost", life_cost + unit_cost, "5040")
check("close/second close profit", life_revenue - life_cost - unit_cost, "6960")

# ============================================================
failed = [r for r in results if not r[0]]
for ok, name, computed, expected in results:
    if not ok:
        print(f"FAIL  {name}: computed={computed} expected={expected}")
print(f"\n{len(results)} check(s), {len(failed)} mismatch(es)")
