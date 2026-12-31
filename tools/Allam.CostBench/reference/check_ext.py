#!/usr/bin/env python3
"""Independent reference check for the cost engines that had no reference before.

Covers, with exact decimal arithmetic and nothing taken from the engine:
  - silk screen calculator (SilkScreenCosting, the 11-input calculator)
  - silk screen order sheet (SilkOrderCosting, integer 1/10000 units)
  - sewing order (SewingCosting, CMT / own account / outsource)
  - operation-mode costing (OperationModeCosting, the three modes)
  - sublimation profitability (SublimationProfitabilityCalculator)

Every money line is recomputed from the scenario's own printed inputs using the
rules documented in docs/CostingFormulas.md and the engine's own doc comments.
A mismatch is printed with its delta; exit code 1 when a money field differs by
more than one cent (0.011) and 1 unit (0.0001 EGP) for the unit-based sheet.

Usage: python3 check_ext.py /tmp/cost-bench.json
"""

import json
import sys
from decimal import Decimal as D, ROUND_HALF_UP, ROUND_CEILING, getcontext

getcontext().prec = 40
TOL = D("0.011")
UNIT_TOL = D("0.0002")  # one 1/10000 unit, plus float noise


def d(v):
    return D(str(v))


def r4(x):
    return D(x).quantize(D("0.0001"), rounding=ROUND_HALF_UP)


def r3(x):
    return D(x).quantize(D("0.001"), rounding=ROUND_HALF_UP)


def r1(x):
    return D(x).quantize(D("0.1"), rounding=ROUND_HALF_UP)


def units(x):
    """SilkMoney.Units: round(x * 10000) to a whole unit, half away from zero."""
    scaled = D(x) * D(10000)
    return int(scaled.quantize(D("1"), rounding=ROUND_HALF_UP))


def margin_pct(profit, revenue, total_cost, dp=r4):
    if revenue > 0:
        return dp(profit / revenue * D(100))
    if total_cost > 0:
        return D("-100")
    return D(0)


# ------------------------------------------------------------ silk calculator
def silk_calc_ref(s):
    p = s["input"]
    qty = int(p["qty"])
    colors = max(1, int(p["colors"]))
    screens = max(1, int(p["screens"]))
    ink = r4(d(p["grams"]) / D(1000) * d(p["inkPerKg"]) * colors)
    prep_fixed = d(p["film"]) * colors + d(p["emulsion"]) * screens
    prep_per_piece = r4(prep_fixed / qty)
    labour = r4(p["labour"])
    solvents = d(p["solvents"])
    solvents_per_piece = r4(solvents / qty) if solvents > 0 else D(0)
    overhead = r4(d(p["electricity"]) + solvents_per_piece)
    unit_cost = r4(ink + prep_per_piece + labour + overhead)
    job_cost = r4((ink + labour + overhead) * qty + prep_fixed)

    has_price = p["price"] is not None
    price = d(p["price"]) if has_price else D(0)
    revenue = r4(price * qty) if has_price else D(0)
    profit = r4(revenue - job_cost) if has_price else D(0)
    per_piece = r4(price - unit_cost) if has_price else D(0)
    margin = D(0)
    if has_price:
        margin = r4(profit / revenue * D(100)) if revenue > 0 else (D(-100) if profit < 0 else D(0))

    def suggested(m):
        return r4(unit_cost / (D(1) - D(m))) if unit_cost > 0 else D(0)

    return {
        "inkPerPiece": ink,
        "prepPerPiece": prep_per_piece,
        "labourPerPiece": labour,
        "overheadPerPiece": overhead,
        "unitCost": unit_cost,
        "jobCost": job_cost,
        "revenue": revenue,
        "profit": profit,
        "profitPerPiece": per_piece,
        "marginPct": margin,
        "breakEven": unit_cost,
        "price20": suggested("0.20"),
        "price30": suggested("0.30"),
        "price40": suggested("0.40"),
        "price50": suggested("0.50"),
        "hasPrice": has_price,
        "isLoss": has_price and profit < 0,
    }


# ------------------------------------------------------------- silk order sheet
def silk_order_ref(s):
    p = s["input"]
    qty = int(p["qty"])
    mode = p["mode"]
    blanks_in = mode == "OwnAccount"
    if qty <= 0:
        return {
            "materialsUnits": 0, "labourUnits": 0, "overheadUnits": 0, "wasteUnits": 0,
            "totalUnits": 0, "unitCostUnits": 0, "revenueUnits": 0, "profitUnits": 0,
            "marginPct": D(0), "blanksInCost": blanks_in, "colorsCost": D(0),
            "screensCost": D(0), "otherMaterialsCost": D(0), "lines": [],
        }

    materials = 0
    labour = 0
    overhead = 0
    color_units = 0
    screen_units = 0
    lines = []

    for ink in p["inks"]:
        per_piece = units(d(ink["grams"]) / D(1000) * d(ink["priceKg"]))
        if per_piece == 0 and d(ink["priceKg"]) <= 0:
            continue
        total = per_piece * qty
        materials += total
        # The sheet's per-colour column carries the film of that colour too.
        color_units += total + units(p["filmCost"])
        lines.append(("Ink", total, per_piece))

    screens_count = max(0, int(p["screensCount"]))
    colors_count = max(0, int(p["colorsCount"]))

    def fixed(kind, total):
        nonlocal materials
        if total == 0:
            return
        materials += total
        per_piece = int(D(total / qty).quantize(D("1"), rounding=ROUND_HALF_UP)) if qty else 0
        lines.append((kind, total, per_piece))

    fixed("Screen", units(p["screenCost"]) * screens_count)
    fixed("Film", units(p["filmCost"]) * colors_count)
    fixed("Emulsion", units(p["emulsionCost"]) * screens_count)
    fixed("Sensitizer", units(p["sensitizerCost"]) * screens_count)
    fixed("Blocker", units(p["blocker"]))
    fixed("Benzine", units(p["benzine"]))
    fixed("Solvent", units(p["solvent"]))

    per_screen = units(p["screenCost"]) + units(p["emulsionCost"]) + units(p["sensitizerCost"])
    screen_units = per_screen * screens_count

    if blanks_in:
        per_piece = units(p["blanks"])
        total = per_piece * qty
        materials += total
        lines.append(("Blanks", total, per_piece))

    labour_per_piece = units(p["labour"])
    if labour_per_piece != 0:
        labour = labour_per_piece * qty
        lines.append(("Labour", labour, labour_per_piece))

    electricity_per_piece = units(p["electricity"])
    if electricity_per_piece != 0:
        overhead = electricity_per_piece * qty
        lines.append(("Electricity", overhead, electricity_per_piece))

    waste = 0
    if d(p["wastePct"]) > 0:
        waste = int((d(materials) * d(p["wastePct"]) / D(100)).quantize(D("1"), rounding=ROUND_HALF_UP))
        if waste != 0:
            per_piece = int((D(waste) / qty).quantize(D("1"), rounding=ROUND_HALF_UP)) if qty else 0
            lines.append(("Waste", waste, per_piece))

    total = materials + labour + overhead + waste
    unit_cost = int((D(total) / qty).quantize(D("1"), rounding=ROUND_HALF_UP)) if qty else 0
    revenue = units(p["revenue"]) * qty
    profit = revenue - total
    margin = r1(D(profit) / D(revenue) * D(100)) if revenue > 0 else (D(-100) if profit < 0 else D(0))

    other_materials = materials - color_units - screen_units
    return {
        "materialsUnits": materials,
        "labourUnits": labour,
        "overheadUnits": overhead,
        "wasteUnits": waste,
        "totalUnits": total,
        "unitCostUnits": unit_cost,
        "revenueUnits": revenue,
        "profitUnits": profit,
        "marginPct": margin,
        "blanksInCost": blanks_in,
        "colorsCost": D(color_units) / D(10000),
        "screensCost": D(screen_units) / D(10000),
        "otherMaterialsCost": D(other_materials) / D(10000),
        "lines": lines,
    }


# ---------------------------------------------------------------------- sewing
def sewing_ref(s):
    p = s["input"]
    qty = int(p["qty"])
    mode = p["mode"]
    fabric_in = mode == "OwnAccount"
    revenue_is_sale = mode == "OwnAccount"

    fees = []
    wages = []
    minutes = []
    for st in p["stages"]:
        sq = int(st["qty"]) if int(st["qty"]) > 0 else qty
        fees.append(r4(sq * d(st["fee"])))
        wages.append(r4(sq * d(st["wage"])))
        minutes.append(r3(sq * d(st["minutes"])))

    fees_total = r4(sum(fees, D(0)))
    labour = r4(sum(wages, D(0)))
    fabric = r4(p["fabric"]) if fabric_in else D(0)
    machine_minutes = r3(max(D(0), d(p["machineMinutes"])))
    machine = r4(machine_minutes / D(60) * d(p["machineRate"]))
    waste_base = r4(fabric + labour + machine)
    waste = D(0) if d(p["wastePct"]) <= 0 else r4(waste_base * d(p["wastePct"]) / D(100))
    other = r4(p["other"])
    total = r4(fabric + labour + machine + waste + other)

    sale = d(p["sale"])
    if revenue_is_sale:
        revenue = r4(sale * qty)
    else:
        revenue = r4(fees_total if fees_total > 0 else sale * qty)
    profit = r4(revenue - total)
    margin = margin_pct(profit, revenue, total, r4)

    unit_cost = r4(total / qty) if qty > 0 else D(0)
    unit_revenue = r4(revenue / qty) if qty > 0 else D(0)
    target = d(p["target"])
    if unit_cost <= 0:
        suggested = D(0)
    elif target <= 0:
        suggested = r4(unit_cost)
    elif target >= 100:
        suggested = D(0)
    else:
        suggested = r4(unit_cost / (D(1) - target / D(100)))

    return {
        "revenue": revenue,
        "fabric": fabric,
        "labour": labour,
        "machine": machine,
        "waste": waste,
        "other": other,
        "total": total,
        "profit": profit,
        "marginPct": margin,
        "unitCost": unit_cost,
        "unitRevenue": unit_revenue,
        "suggestedPrice": suggested,
        "totalMinutes": machine_minutes,
        "fabricInCost": fabric_in,
    }


# ------------------------------------------------------------- operation mode
def mode_ref(s):
    p = s["input"]
    qty = d(p["qty"])
    in_cost = p["mode"] == "OwnAccount"
    goods = d(p["customerGoods"]) if in_cost else D(0)
    materials = d(p["materials"])
    waste_exact = (goods + materials) * d(p["wastePct"]) / D(100)
    waste = r4(waste_exact)
    machine = d(p["depr"]) if p["owned"] else d(p["outsource"])
    exact = goods + materials + waste_exact + machine + d(p["labour"]) + d(p["expenses"])
    cost_per_unit = r4(exact)
    total = r4(exact * qty)
    revenue = r4(qty * d(p["price"]))
    profit = r4(revenue - total)
    excluded = D(0) if in_cost else d(p["customerGoods"])
    return {
        "costPerUnit": cost_per_unit,
        "totalCost": total,
        "revenue": revenue,
        "profit": profit,
        "marginPct": margin_pct(profit, revenue, total, r4),
        "customerGoodsPerUnit": goods,
        "excludedCustomerGoodsPerUnit": excluded,
        "excludedValue": r4(excluded * qty),
        "machinePerUnit": machine,
        "wastePerUnit": waste,
        "machineDifferencePerUnit": r4(d(p["outsource"]) - d(p["depr"])),
    }


# ------------------------------------------------- sublimation profitability
def sub_cost_total(p):
    """Same rules as check.py's sublimation reference, on the printed cost inputs."""
    metres = D(p["metres"]).quantize(D("0.001"), rounding=ROUND_HALF_UP)
    waste_metres = (metres * D(p["wastePct"]) / D(100)).quantize(D("0.001"), rounding=ROUND_HALF_UP)
    area = D(p["rollWidth"]) / D(100)
    if D(p["paperWidth"]) <= 0:
        paper = D(0)
    else:
        sheets = max(D(1), (D(p["rollWidth"]) / D(p["paperWidth"])).to_integral_value(rounding=ROUND_CEILING))
        paper = r4(sheets * (D(p["paperWidth"]) / D(100)) * D(p["paperPrice"]))
    ink = r4(area * D(p["inkMlPerSqm"]) / D(1000) * D(p["inkPerLitre"]))
    protective = r4(area * D(p["protectivePrice"]))
    fabric = r4(D(p["fabricPrice"]))
    machine = r4(D(p["deprPerMetre"]) if p["owned"] else D(p["outsourcePerMetre"]))
    per_metre_materials = paper + ink + protective + (fabric if not p["customerFabric"] else D(0))
    materials = r4(per_metre_materials * metres)
    labour = r4((D(p["labourPerMetre"]) + D(p["cuttingPerMetre"])) * metres)
    expenses = r4((D(p["elecPerMetre"]) + D(p["maintPerMetre"]) + D(p["rentPerMetre"]) + machine) * metres)
    waste = r4(per_metre_materials * waste_metres)
    return r4(materials + labour + expenses + waste)


def sub_profit_ref(s):
    p = s["input"]
    pieces = int(p["pieces"])
    mpp = r3(d(p["designLength"]) / D(100))
    total_metres = r3(mpp * pieces)
    cost_input = dict(p["cost"])
    cost_input["metres"] = total_metres
    cost_total = sub_cost_total(cost_input)

    setup = r4(p["setup"])
    total = r4(cost_total + setup)
    revenue = r4(d(p["sale"]) * pieces)
    profit = r4(revenue - total)
    variable_per_piece = r4(cost_total / pieces)
    cost_per_piece = r4(total / pieces)
    contribution = r4(d(p["sale"]) - variable_per_piece)
    if setup > 0:
        if contribution > 0:
            break_even = int((setup / contribution).to_integral_value(rounding=ROUND_CEILING))
            has_break_even = True
        else:
            break_even = -1
            has_break_even = False
    else:
        break_even = 0
        has_break_even = True
    return {
        "pieces": pieces,
        "metresPerPiece": mpp,
        "totalMetres": total_metres,
        "costPerPiece": cost_per_piece,
        "totalCost": total,
        "setup": setup,
        "revenue": revenue,
        "profit": profit,
        "marginPct": margin_pct(profit, revenue, total, r4),
        "variableCostPerPiece": variable_per_piece,
        "contributionPerPiece": contribution,
        "breakEvenPieces": break_even,
        "hasBreakEven": has_break_even,
        "minimumPricePerPiece": cost_per_piece,
    }


# -------------------------------------------------------------------- compare
def compare(name, engine, reference, out, tol=TOL):
    for field, expected in reference.items():
        if field == "lines":
            continue
        if field in ("hasPrice", "isLoss", "blanksInCost", "fabricInCost", "hasBreakEven", "pieces"):
            if field in engine and engine[field] != expected:
                out.append((name, field, str(engine[field]), str(expected), ""))
            continue
        if field not in engine:
            out.append((name, field, "missing", str(expected), ""))
            continue
        got = engine[field]
        if got is None or expected is None:
            if got != expected:
                out.append((name, field, str(got), str(expected), ""))
            continue
        delta = d(got) - d(expected)
        if abs(delta) > tol:
            out.append((name, field, str(got), str(expected), f"{delta:+.4f}"))


def compare_lines(name, engine_lines, ref_lines, out):
    got = [(l["kind"], l["totalUnits"], l["perPieceUnits"]) for l in engine_lines]
    want = list(ref_lines)
    if len(got) != len(want):
        out.append((name, "lines.count", str(len(got)), str(len(want)), ""))
        return
    for i, (g, w) in enumerate(zip(got, want)):
        if g[0] != w[0] or g[1] != w[1] or g[2] != w[2]:
            out.append((name, f"line[{i}].{w[0]}", str(g), str(w), ""))


def main():
    path = sys.argv[1] if len(sys.argv) > 1 else "/tmp/cost-bench.json"
    with open(path, encoding="utf-8") as fh:
        data = json.load(fh, parse_float=D)

    hard = data["hard"]
    problems = []
    checks = 0

    for key, scenario in hard.items():
        if not scenario.get("ok"):
            continue  # intended rejections are checked separately, by name
        if key.startswith("silkcalc"):
            ref = silk_calc_ref(scenario)
            checks += len(ref)
            compare(key, scenario, ref, problems)
        elif key.startswith("silkorder"):
            ref = silk_order_ref(scenario)
            checks += 15
            compare(key, scenario, ref, problems, UNIT_TOL)
            compare_lines(key, scenario["lines"], ref["lines"], problems)
        elif key.startswith("sew_"):
            ref = sewing_ref(scenario)
            checks += len(ref)
            compare(key, scenario, ref, problems)
        elif key.startswith("mode_"):
            ref = mode_ref(scenario)
            checks += len(ref)
            compare(key, scenario, ref, problems)
        elif key.startswith("subprofit"):
            ref = sub_profit_ref(scenario)
            checks += len(ref)
            compare(key, scenario, ref, problems)

    print(f"checks: {checks}   mismatches: {len(problems)}")
    if problems:
        print(f"{'scenario':26} {'field':26} {'engine':>16} {'reference':>16} {'delta':>12}")
        for name, field, got, expected, delta in problems:
            print(f"{name:26} {field:26} {got:>16} {expected:>16} {delta:>12}")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
