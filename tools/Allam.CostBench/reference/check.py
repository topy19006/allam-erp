#!/usr/bin/env python3
"""Independent reference check for the ERP cost engine.

Reads the JSON that tools/Allam.CostBench prints (--json) and recomputes the money
figures with an independent implementation of the documented formulas
(docs/CostingFormulas.md + the engine's own rules), using exact decimal arithmetic.

Anything the engine reports that the reference does not reproduce is listed as a
mismatch with the delta in EGP. Exit code 1 when a money mismatch is found.

Usage:  python3 check.py /tmp/cost-bench.json [--tolerance 0.011]
"""

import json
import sys
from decimal import Decimal as D, ROUND_HALF_UP, getcontext

getcontext().prec = 40

TOL = D("0.011")  # one cent + a little, per field


def r2(x: D) -> D:
    return D(x).quantize(D("0.01"), rounding=ROUND_HALF_UP)


def r4(x: D) -> D:
    return D(x).quantize(D("0.0001"), rounding=ROUND_HALF_UP)


def d(v) -> D:
    return D(str(v))


# ---------------------------------------------------------------- DTF reference
def dtf_reference(s: dict) -> dict:
    """DTF order cost, per docs/CostingFormulas.md + DtfCosting's documented rules."""
    p = s["input"]
    transfers = D(p["transfers"])
    defect = D(p["defect"])
    gross = D(1) / (D(1) - defect / D(100))
    gross_len = D(p["netFilm"]) * gross
    gross_printed = D(p["printedArea"]) * gross
    gross_film_area = D(p["filmArea"]) * gross
    ink_loss = D(1) + D(p["inkLoss"]) / D(100)
    powder_loss = D(1) + D(p["powderLoss"]) / D(100)

    # Every money line is rounded once to 4 decimals (Money), 2 decimals only on screen.
    film = r4(gross_len * D(p["filmPrice"]))
    cmyk_ml = gross_printed * D(p["cmykMlPerM2"]) * ink_loss
    cmyk = r4(cmyk_ml * D(p["cmykPrice"]))
    coverage = D(p["whiteCoverage"]) / D(100) if p["white"] else D(0)
    white_ml = gross_printed * coverage * D(p["whiteMlPerM2"]) * ink_loss
    white = r4(white_ml * D(p["whitePrice"]))
    powder_g = (gross_film_area if p["powderOnFilmArea"] else gross_printed) * D(p["powderGPerM2"]) * powder_loss
    powder = r4(powder_g * D(p["powderPrice"]))
    blank = r4(D(p["blankUnit"]) * transfers) if p["blanksOurs"] else D(0)
    waste = r4((film + cmyk + white + powder) * D(p["wastePct"]) / D(100))

    hours = gross_film_area / D(p["speed"])
    electricity = r4(hours * (D(p["elecPerHour"]) + D(p["ovenPerHour"])))
    maintenance = r4(hours * D(p["maintPerHour"]))
    machine = r4(hours * (D(p["deprPerHour"]) if p["owned"] else D(p["outsourcePerHour"])))
    rent = r4(hours * D(p["rentPerHour"]))

    setup_minutes = D(p["sheets"]) * D(p["minPerSheet"])
    piece_minutes = transfers * D(p["minPerPiece"])
    press_cost = D(0)
    press_minutes = D(0)
    if p["pressing"]:
        gross_pieces = (transfers * gross).to_integral_value(rounding="ROUND_CEILING")
        press_minutes = gross_pieces * D(p["pressSeconds"]) / D(60)
        press_cost = r4(press_minutes / D(60) * D(p["pressPerHour"]))
        piece_minutes += press_minutes
    labour_fixed = r4(setup_minutes / D(60) * D(p["labourRate"]))
    labour_variable = r4(piece_minutes / D(60) * D(p["labourRate"]))
    labour = r4(setup_minutes / D(60) * D(p["labourRate"]) + piece_minutes / D(60) * D(p["labourRate"]))
    electricity = r4(electricity + press_cost)

    materials = film + cmyk + white + powder + blank
    expenses = electricity + maintenance + machine + rent
    total = r4(materials + labour + expenses + waste)
    revenue = r4(D(p["selling"]))
    profit = r4(revenue - total)

    # Intended rule (same as SilkOrderCosting/SilkScreenCosting): a job that costs money
    # and brings nothing is a 100% loss, not a 0% margin.
    if revenue > 0:
        margin = r2((revenue - total) / revenue * D(100))
    elif total > 0:
        margin = D("-100")
    else:
        margin = D(0)

    # Fixed = what does not grow with the number of pieces. In DTF everything is
    # proportional to film area/pieces except the per-sheet handling of the order.
    fixed = labour_fixed
    variable_per_transfer = r4((total - fixed) / transfers)
    price_per_transfer = r4(revenue / transfers) if transfers else D(0)
    contribution = price_per_transfer - variable_per_transfer
    if contribution > 0 and fixed > 0:
        break_even = (fixed / contribution).to_integral_value(rounding="ROUND_CEILING")
    elif fixed <= 0:
        break_even = 0
    else:
        break_even = None

    return {
        "materials": materials,
        "labour": labour,
        "expenses": expenses,
        "waste": waste,
        "total": total,
        "costPerTransfer": r4(total / transfers),
        "grossFilmLength": r4(gross_len),
        "revenue": revenue,
        "profit": profit,
        "marginPct": margin,
        "fixed": fixed,
        "variablePerTransfer": variable_per_transfer,
        "breakEvenQty": break_even,
        "_labourFixed": labour_fixed,
        "_labourVariable": labour_variable,
    }


# -------------------------------------------------------- Sublimation reference
def sub_reference(s: dict) -> dict:
    p = s["input"]
    metres = D(p["metres"]).quantize(D("0.001"), rounding=ROUND_HALF_UP)
    waste_metres = (metres * D(p["wastePct"]) / D(100)).quantize(D("0.001"), rounding=ROUND_HALF_UP)
    consumed = metres + waste_metres
    area = D(p["rollWidth"]) / D(100)

    if p["paperWidth"] <= 0:
        paper_per_metre = D(0)
    else:
        sheets = (D(p["rollWidth"]) / D(p["paperWidth"])).to_integral_value(rounding="ROUND_CEILING")
        sheets = max(D(1), sheets)
        paper_per_metre = r4(sheets * (D(p["paperWidth"]) / D(100)) * D(p["paperPrice"]))
    ink_per_metre = r4(area * D(p["inkMlPerSqm"]) / D(1000) * D(p["inkPerLitre"]))
    protective = r4(area * D(p["protectivePrice"]))
    fabric_in = not p["customerFabric"]
    fabric_per_metre = r4(D(p["fabricPrice"]))
    machine = r4(D(p["deprPerMetre"]) if p["owned"] else D(p["outsourcePerMetre"]))

    # Materials are consumed on the *delivered* metres; the extra metres are the waste
    # line. Charging materials on consumed metres *and* adding a waste line counts the
    # waste twice.
    materials = r4((paper_per_metre + ink_per_metre + protective + (fabric_per_metre if fabric_in else D(0))) * metres)
    labour = r4((D(p["labourPerMetre"]) + D(p["cuttingPerMetre"])) * metres)
    expenses = r4((D(p["elecPerMetre"]) + D(p["maintPerMetre"]) + D(p["rentPerMetre"]) + machine) * metres)
    waste = r4((paper_per_metre + ink_per_metre + protective + (fabric_per_metre if fabric_in else D(0))) * waste_metres)
    total = r4(materials + labour + expenses + waste)
    revenue = r4(D(p["salePerMetre"]) * metres)
    profit = r4(revenue - total)
    if revenue > 0:
        margin = r2(profit / revenue * D(100))
    elif total > 0:
        margin = D("-100")
    else:
        margin = D(0)
    fabric_cost = r4(fabric_per_metre * consumed) if fabric_in else D(0)
    # Delta is the fabric money that swings: the screen says "cost would drop by X" when the
    # fabric is ours and "cost would reach Y (difference X)" when it is the customer's.
    delta = r4(fabric_per_metre * consumed)
    return {
        "materials": materials,
        "labour": labour,
        "expenses": expenses,
        "waste": waste,
        "fabric": fabric_cost,
        "total": total,
        "costPerMetre": r4(total / metres),
        "revenue": revenue,
        "profit": profit,
        "marginPct": margin,
        "fabricOwnedDelta": delta,
    }


# ----------------------------------------------------------- ladder reference
def ladder_reference(s: dict) -> dict:
    cost = D(s["costPerUnit"])
    qty = D(s["quantity"])
    rows = []
    for row in s["rows"]:
        m = D(row["marginPct"])
        if row["theoretical"]:
            rows.append({"marginPct": m, "price": D(0), "profitPerUnit": D(0)})
            continue
        price = r4(cost / (D(1) - m / D(100)))
        rows.append({"marginPct": m, "price": price, "profitPerUnit": r4(price - cost)})
    return {"rows": rows}


# --------------------------------------------------------- printing reference
def print_reference(s: dict) -> dict:
    p = s["input"]
    ink_exact = D(0)
    for c in p["colors"]:
        if c.get("directGrams") is not None:
            g = D(c["directGrams"]) / D(1000)
        else:
            g = D(c["area"]) * D(c["coverage"]) / D(100) * D(c["gramsPerCm2"])
        ink_exact += g / D(1000) * D(c["inkPrice"])
    pieces = max(D(p["printed"]), D(p["required"]))
    fixed = r2(D(p["filmPerColor"]) * D(p["colorsCount"])) + r2(D(p["emulsionPerScreen"]) * D(p["screensCount"]))
    variable_exact = ink_exact + D(p["wage"]) + D(p["energy"]) + D(p["solvent"]) + D(p["other"])
    variable_total = r4(variable_exact * pieces)
    total = r4(fixed + variable_total + r4(D(p["wasteMaterials"])))
    good = max(D(0), D(p["printed"]) - D(p["defects"])) if p["printed"] > 0 else max(D(0), D(p["required"]) - D(p["defects"]))
    cost_good = r4(total / good) if good > 0 else D(0)
    contribution = r4(D(p["sale"]) - r4(variable_exact))
    break_even = (fixed / contribution).quantize(D("0.001"), rounding=ROUND_HALF_UP) if contribution > 0 else D(0)
    margin_piece = r4(D(p["sale"]) - cost_good)
    if D(p["sale"]) > 0:
        margin_pct = r2(margin_piece / D(p["sale"]) * D(100))
    elif total > 0:
        margin_pct = D("-100")  # cost with no revenue is a full loss, not a 0% margin
    else:
        margin_pct = D(0)
    return {
        "inkPerPiece": r4(ink_exact),
        "fixedSetup": fixed,
        "variablePerPiece": r4(variable_exact),
        "variableTotal": variable_total,
        "total": total,
        "goodQty": good,
        "costPerGoodPiece": cost_good,
        "breakEvenQty": break_even,
        "marginPerPiece": margin_piece,
        "marginPct": margin_pct,
    }


def compare(name, engine, reference, out):
    for field, expected in reference.items():
        if field.startswith("_"):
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
        if abs(delta) > TOL:
            out.append((name, field, str(got), str(expected), f"{delta:+.4f}"))


def main() -> int:
    path = sys.argv[1] if len(sys.argv) > 1 else "/tmp/cost-bench.json"
    with open(path, encoding="utf-8") as fh:
        data = json.load(fh)

    problems = []
    checks = 0

    for key, scenario in data["dtf"].items():
        if not scenario.get("ok"):
            continue
        ref = dtf_reference(scenario)
        checks += len([k for k in ref if not k.startswith("_")])
        compare(f"dtf.{key}", scenario, ref, problems)

    for key, scenario in data["sublimation"].items():
        if not scenario.get("ok") or "lines" not in scenario:
            continue
        ref = sub_reference(scenario)
        checks += len(ref)
        compare(f"sub.{key}", scenario, ref, problems)

    for key in ("ladder_base", "ladder_extra", "ladder_fine_step", "ladder_huge_cost"):
        scenario = data["printing"].get(key)
        if not scenario or not scenario.get("ok"):
            continue
        ref = ladder_reference(scenario)
        checks += len(ref["rows"])
        for got_row, ref_row in zip(scenario["rows"], ref["rows"]):
            for field in ("price", "profitPerUnit"):
                checks += 1
                delta = d(got_row[field]) - ref_row[field]
                if abs(delta) > TOL:
                    problems.append((f"{key}@{ref_row['marginPct']}%", field,
                                     str(got_row[field]), str(ref_row[field]), f"{delta:+.4f}"))

    for key, scenario in data["printing"].items():
        if not key.startswith("printing_") or not scenario.get("ok"):
            continue
        ref = print_reference(scenario)
        checks += len(ref)
        compare(f"print.{key}", scenario, ref, problems)

    print(f"checks: {checks}   mismatches: {len(problems)}")
    if problems:
        print(f"{'scenario':28} {'field':22} {'engine':>14} {'reference':>14} {'delta':>10}")
        for name, field, got, expected, delta in problems:
            print(f"{name:28} {field:22} {got:>14} {expected:>14} {delta:>10}")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
