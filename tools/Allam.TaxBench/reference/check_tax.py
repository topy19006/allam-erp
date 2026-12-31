#!/usr/bin/env python3
"""Independent reference check for the ERP tax engine.

Recomputes every money figure from the scenario's own printed inputs with exact
decimal arithmetic, following the rules the system documents:

  invoice line  : gross = qty x price, net = gross - line discount,
                  invoice discount spread over the lines proportionally (floor to the
                  piaster, leftover piasters to the largest remainders),
                  VAT per line on the line net at the line rate (14% default),
                  exempt line = explicit 0%, null = the invoice default rate.
  VAT           : tax on the base, base extracted from an inclusive total.
  credit note   : refundable = invoice total - already credited, split keeps net+vat = amount.
  ETA document  : salesTotal = qty x unit price, netTotal = salesTotal - discount,
                  total = netTotal + its taxes, totalAmount = netAmount + taxTotals.

Exit code 1 when any money field differs by more than one piaster.

Usage: python3 check_tax.py /tmp/tax-bench.json
"""

import json
import sys
from decimal import Decimal as D, ROUND_HALF_UP, ROUND_FLOOR, getcontext

getcontext().prec = 40
TOL = D("0.011")


def d(v):
    return D(str(v))


def r(x, places):
    q = D(1).scaleb(-places)
    return D(x).quantize(q, rounding=ROUND_HALF_UP)


def r4(x):
    return r(x, 4)


def r3(x):
    return r(x, 3)


def r2(x):
    return r(x, 2)


def cash(x):
    return r(x, 2)


def allocate(discount, weights, weight_sum):
    """Same rule as InvoiceCalculator.Allocate: floor to the piaster, then one piaster
    each to the largest remainders (ties by line order), never above the line's own net."""
    shares = [D(0)] * len(weights)
    if discount <= 0 or weight_sum <= 0:
        return shares

    cents_per_unit = discount / weight_sum * D(100)
    remainders = []
    floor_sum = D(0)
    for i, w in enumerate(weights):
        exact = w * cents_per_unit
        floor_cents = exact.to_integral_value(rounding=ROUND_FLOOR)
        share = floor_cents * D("0.01")
        if share > w:
            share = w
        shares[i] = share
        floor_sum += share
        rem = int(exact - floor_cents)
        remainders.append(min(99, max(0, rem)))

    cents = int((discount - floor_sum) * D(100))
    order = sorted(range(len(weights)), key=lambda i: (-remainders[i], i))
    for i in order:
        if cents <= 0:
            break
        if shares[i] + D("0.01") > weights[i]:
            continue
        shares[i] += D("0.01")
        cents -= 1
    return shares


def invoice_ref(scenario):
    p = scenario["input"]
    default_rate = r2(p.get("defaultRate", 14))
    rows = []
    sum_net = D(0)
    for line in p["lines"]:
        qty = r3(line["qty"])
        price = r4(line["price"])
        line_discount = r4(line["lineDiscount"])
        gross = r4(qty * price)
        net_before = gross - line_discount
        sum_net += net_before
        rows.append({"no": line["no"], "qty": qty, "price": price, "gross": gross,
                     "netBefore": net_before, "rateInput": line["rate"]})

    kind = p["discountKind"]
    value = d(p["discount"])
    if kind == "Percent":
        invoice_discount = cash(sum_net * value / D(100))
    elif kind == "Amount":
        invoice_discount = cash(value)
    else:
        invoice_discount = D(0)

    shares = allocate(invoice_discount, [x["netBefore"] for x in rows], sum_net)

    subtotal = D(0)
    vat_total = D(0)
    lines = []
    for row, share in zip(rows, shares):
        net = cash(row["netBefore"] - share)
        rate = r2(row["rateInput"]) if row["rateInput"] is not None else default_rate
        vat = cash(net * (rate * D("0.01")))
        subtotal += net
        vat_total += vat
        lines.append({"no": row["no"], "qty": row["qty"], "price": row["price"],
                      "gross": row["gross"], "netBefore": row["netBefore"],
                      "share": share, "net": net, "rate": rate, "vat": vat, "total": net + vat})

    addition = cash(d(p["addition"]))
    addition_vat = cash(addition * (r2(p.get("additionRate", 14)) * D("0.01")))
    vat_total += addition_vat

    net_total = cash(subtotal)
    vat_final = cash(vat_total)
    return {
        "lineNetTotal": r4(sum_net),
        "invoiceDiscount": invoice_discount,
        "subtotal": net_total,
        "addition": addition,
        "additionVat": addition_vat,
        "taxBase": cash(net_total + addition),
        "vatAmount": vat_final,
        "total": cash(net_total + addition + vat_final),
        "lines": lines,
    }


def compare(name, engine, reference, out, skip=()):
    for field, expected in reference.items():
        if field in skip:
            continue
        if field not in engine:
            out.append((name, field, "missing", str(expected), ""))
            continue
        got = engine[field]
        delta = d(got) - d(expected)
        if abs(delta) > TOL:
            out.append((name, field, str(got), str(expected), f"{delta:+.4f}"))


def eta_ref(scenario):
    inv = invoice_ref(scenario)
    addition = inv["addition"]
    lines = []
    sales = D(0)
    discounts = D(0)
    net_sum = D(0)
    tax_sum = D(0)
    for line in inv["lines"]:
        gross = r(line["qty"] * line["price"], 5)
        net = r(line["net"], 5)
        discount = r(gross - net, 5)
        if discount < 0:
            gross = net
            discount = D(0)
        vat = r(line["vat"], 5)
        lines.append({"no": line["no"], "salesTotal": gross, "netTotal": net, "discount": discount,
                      "rate": r(line["rate"], 5), "tax": vat, "total": r(net + vat, 5)})
        sales += gross
        discounts += discount
        net_sum += net
        tax_sum += vat

    if addition > 0:
        addition = r(addition, 5)
        addition_vat = r(inv["additionVat"], 5)
        lines.append({"no": "addition", "salesTotal": addition, "netTotal": addition, "discount": D(0),
                      "rate": r(14, 5), "tax": addition_vat, "total": r(addition + addition_vat, 5)})
        sales += addition
        net_sum += addition
        tax_sum += addition_vat

    net_amount = r(net_sum, 5)
    tax_total = r(tax_sum, 5)
    return {
        "totalSalesAmount": r(sales, 5),
        "totalDiscountAmount": r(discounts, 5),
        "netAmount": net_amount,
        "totalAmount": r(net_amount + tax_total, 5),
        "taxTotal": tax_total,
        "lines": lines,
    }


def main():
    path = sys.argv[1] if len(sys.argv) > 1 else "/tmp/tax-bench.json"
    with open(path, encoding="utf-8") as fh:
        data = json.load(fh, parse_float=D)

    problems = []
    checks = 0
    groups = {"invoice": 0, "vat": 0, "credit": 0, "eta": 0}

    for key, scenario in data["invoice"].items():
        if not scenario.get("ok"):
            continue
        ref = invoice_ref(scenario)
        checks += 8
        groups["invoice"] += 8
        compare(key, scenario, ref, problems, skip=("lines",))
        engine_lines = scenario["lines"]
        if len(engine_lines) != len(ref["lines"]):
            problems.append((key, "lines.count", str(len(engine_lines)), str(len(ref["lines"])), ""))
        else:
            for got, want in zip(engine_lines, ref["lines"]):
                for field in ("gross", "netBefore", "share", "net", "vat", "total"):
                    checks += 1
                    groups["invoice"] += 1
                    if abs(d(got[field]) - want[field]) > TOL:
                        problems.append((f"{key}#{want['no']}", field, str(got[field]),
                                         str(want[field]), f"{d(got[field]) - want[field]:+.4f}"))

    for key, scenario in data["vat"].items():
        if not scenario.get("ok"):
            continue
        p = scenario["input"]
        total_in = cash(d(p["total"])) if "total" in p else None
        rate = d(p["rate"])
        if "base" in p:
            base = cash(d(p["base"]))
            vat = cash(base * rate / D(100))
            ref = {"base": base, "vat": vat, "total": cash(base + vat), "residual": D(0)}
        else:
            base = total_in if rate == 0 else cash(total_in / (D(1) + rate / D(100)))
            ref = {"base": base, "vat": cash(total_in - base), "total": total_in,
                   "residual": cash(total_in - base - cash(total_in - base))}
        checks += len(ref)
        groups["vat"] += len(ref)
        compare(key, scenario, ref, problems)

    for key, scenario in data["credit"].items():
        if not scenario.get("ok"):
            continue
        p = scenario["input"]
        if "amounts" in p:
            total = r4(p["invoiceTotal"])
            vat = d(p["invoiceVat"])
            amount = r4(p["amounts"][0])

            def split(a):
                v = r4(a * vat / total)
                v = min(max(v, D(0)), a)
                return r4(a - v), v

            net1, vat1 = split(amount)
            ref = {
                "remaining1": total,
                "firstNet": net1,
                "firstVat": vat1,
                "remaining2": r4(total - amount),
                "secondNet": net1,
                "secondVat": vat1,
                "remaining3": max(D(0), r4(total - amount * 2)),
            }
        elif "credited" in p:
            remaining = r4(p["invoiceTotal"]) - r4(p["credited"])
            ref = {"refundable": r4(remaining) if remaining > 0 else D(0)}
        else:
            amount = r4(p["amount"])
            invoice_total = d(p["invoiceTotal"])
            invoice_vat = d(p["invoiceVat"])
            if invoice_total <= 0 or invoice_vat <= 0:
                vat = D(0)
            else:
                vat = r4(amount * invoice_vat / invoice_total)
                vat = min(vat, amount)
                vat = max(vat, D(0))
            ref = {"net": r4(amount - vat), "vat": vat, "total": amount}
        checks += len(ref)
        groups["credit"] += len(ref)
        compare(key, scenario, ref, problems)

    for key, scenario in data["eta"].items():
        if not scenario.get("ok"):
            continue
        ref = eta_ref(scenario)
        checks += 6
        groups["eta"] += 6
        compare(key, scenario, ref, problems, skip=("lines", "taxTotals", "taxTotal"))
        if not scenario.get("documentOk"):
            problems.append((key, "documentOk", "false", "true", ""))
        tax_totals = scenario.get("taxTotals") or []
        got_tax = sum((d(t["amount"]) for t in tax_totals), D(0))
        checks += 1
        groups["eta"] += 1
        if abs(got_tax - ref["taxTotal"]) > TOL:
            problems.append((key, "taxTotals.sum", str(got_tax), str(ref["taxTotal"]),
                             f"{got_tax - ref['taxTotal']:+.4f}"))
        engine_lines = scenario.get("lines") or []
        if len(engine_lines) != len(ref["lines"]):
            problems.append((key, "lines.count", str(len(engine_lines)), str(len(ref["lines"])), ""))
        else:
            for got, want in zip(engine_lines, ref["lines"]):
                for field in ("salesTotal", "netTotal", "total"):
                    checks += 1
                    groups["eta"] += 1
                    if abs(d(got[field]) - want[field]) > TOL:
                        problems.append((f"{key}#{want['no']}", field, str(got[field]),
                                         str(want[field]), f"{d(got[field]) - want[field]:+.4f}"))
                checks += 1
                groups["eta"] += 1
                taxes = got.get("taxes") or []
                got_tax_line = sum((d(t["amount"]) for t in taxes), D(0))
                if abs(got_tax_line - want["tax"]) > TOL:
                    problems.append((f"{key}#{want['no']}", "tax", str(got_tax_line),
                                     str(want["tax"]), f"{got_tax_line - want['tax']:+.4f}"))

    print(f"checks: {checks}   mismatches: {len(problems)}")
    print("  " + "  ".join(f"{k}: {v}" for k, v in groups.items()))
    if problems:
        print(f"{'scenario':26} {'field':22} {'engine':>16} {'reference':>16} {'delta':>12}")
        for name, field, got, expected, delta in problems:
            print(f"{name:26} {field:22} {got:>16} {expected:>16} {delta:>12}")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
