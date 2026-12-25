#!/usr/bin/env python3
"""قياس فهارس مراجعة الموديل: بيبني قاعدة من الموديل، بيحشوها ببيانات، بيقيس نفس
استعلامات الخدمات بالفهرس وبدونه. التشغيل:
    dotnet run --project tools/Allam.Audit -- create /tmp/bench.db
    python3 tools/Allam.Audit/bench.py /tmp/bench.db
"""
import sqlite3, sys, time, random, statistics

DB = sys.argv[1] if len(sys.argv) > 1 else "/tmp/bench.db"

NEW_INDEXES = [
    ("IX_InvoiceLines_ItemId_InvoiceId", "InvoiceLines", ["ItemId", "InvoiceId"]),
    ("IX_PurchaseOrderLines_ItemId_PoId", "PurchaseOrderLines", ["ItemId", "PoId"]),
    ("IX_GoodsReceiptLines_ItemId_ReceiptId", "GoodsReceiptLines", ["ItemId", "ReceiptId"]),
    ("IX_QuoteLines_ItemId", "QuoteLines", ["ItemId"]),
    ("IX_CreditNoteLines_ItemId", "CreditNoteLines", ["ItemId"]),
    ("IX_MaterialIssueLines_ItemId", "MaterialIssueLines", ["ItemId"]),
    ("IX_OrderCostLines_ItemId", "OrderCostLines", ["ItemId"]),
    ("IX_SupplierBillLines_BillId", "SupplierBillLines", ["BillId"]),
    ("IX_SupplierBillLines_ItemId", "SupplierBillLines", ["ItemId"]),
    ("IX_OrderComponents_ProductionOrderId", "OrderComponents", ["ProductionOrderId"]),
    ("IX_SupplierBills_SupplierId_BillDate", "SupplierBills", ["SupplierId", "BillDate"]),
    ("IX_CreditNotes_CustomerId_IssueDate", "CreditNotes", ["CustomerId", "IssueDate"]),
    ("IX_CreditNotes_InvoiceId", "CreditNotes", ["InvoiceId"]),
    ("IX_Quotes_CustomerId_QuoteDate", "Quotes", ["CustomerId", "QuoteDate"]),
    ("IX_GoodsReceipts_SupplierId_ReceiptDate", "GoodsReceipts", ["SupplierId", "ReceiptDate"]),
    ("IX_GoodsReceipts_PoId", "GoodsReceipts", ["PoId"]),
    ("IX_PrintingJobs_CustomerId", "PrintingJobs", ["CustomerId"]),
    ("IX_PrintingJobs_ProductionOrderId", "PrintingJobs", ["ProductionOrderId"]),
    ("IX_MaterialIssues_ProductionOrderId", "MaterialIssues", ["ProductionOrderId"]),
    ("IX_MaterialIssues_WarehouseId", "MaterialIssues", ["WarehouseId"]),
    ("IX_DeliveryNotes_ProductionOrderId", "DeliveryNotes", ["ProductionOrderId"]),
    ("IX_SublimationOrders_CustomerId_OrderDate", "SublimationOrders", ["CustomerId", "OrderDate"]),
    ("IX_SublimationOrders_ProductionOrderId", "SublimationOrders", ["ProductionOrderId"]),
    ("IX_ProductionLogs_EmployeeId_WorkDate", "ProductionLogs", ["EmployeeId", "WorkDate"]),
    ("IX_Items_CategoryId", "Items", ["CategoryId"]),
]

VOLUMES = {
    "Customers": 5000, "Suppliers": 1000, "Items": 5000, "Warehouses": 12, "Employees": 200,
    "Invoices": 60000, "InvoiceLines": 200000,
    "PurchaseOrders": 8000, "PurchaseOrderLines": 60000,
    "GoodsReceipts": 6000, "GoodsReceiptLines": 30000,
    "Quotes": 10000, "QuoteLines": 30000,
    "CreditNotes": 3000, "CreditNoteLines": 9000,
    "SupplierBills": 8000, "SupplierBillLines": 40000,
    "ProductionOrders": 20000, "ProductionLogs": 80000, "OrderComponents": 40000,
    "PrintingJobs": 15000, "MaterialIssues": 10000, "MaterialIssueLines": 30000,
    "DeliveryNotes": 10000, "SublimationOrders": 5000, "OrderCostLines": 40000,
    "JournalEntries": 40000, "JournalLines": 120000, "StockMovements": 300000,
    "StockBalances": 20000,
}

NUMERIC = ("qty", "price", "cost", "amount", "total", "debit", "credit", "subtotal", "value",
           "rate", "salary", "wage", "paid", "due", "balance", "pct", "percent", "width",
           "height", "cm", "qtyremaining", "avgcost", "revenue", "profit")
OVERRIDES = {
    ("JournalLines", "Debit"): "100.0000",
    ("JournalLines", "Credit"): "0",
    ("Invoices", "Total"): "0", ("Invoices", "Subtotal"): "0",
    ("Invoices", "AdditionAmount"): "0", ("Invoices", "VatAmount"): "0",
    ("StockMovements", "Qty"): "1.000",
    ("CostLayers", "QtyRemaining"): "0",
}

def columns(con, table):
    return con.execute(f'PRAGMA table_info("{table}")').fetchall()

def unique_single(con, table):
    """أعمدة الفهرس الفريد المفرد + أول عمود في أي فهرس فريد مركّب (عشان القيد يتحقق)."""
    out = set()
    for _, name, uniq, *_ in con.execute(f'PRAGMA index_list("{table}")'):
        if not uniq:
            continue
        info = con.execute(f'PRAGMA index_info("{name}")').fetchall()
        if len(info) == 1:
            out.add(info[0][2])
        elif info:
            out.add(info[0][2])
    return out

def value(table, col, ctype, pk, uniq_cols, i):
    if (table, col) in OVERRIDES:
        return OVERRIDES[(table, col)]
    if col in uniq_cols:
        return i + 1 if "INT" in (ctype or "").upper() else f"{col[:8]}-{i}"
    t = (ctype or "").upper()
    if "INT" in t:
        # مفاتيح أجنبية بأرقام واقعية: الصنف ١..٥٠٠٠، العميل ١..٥٠٠٠ … عشان توزيع الفهرس يبقى حقيقي
        return random.randint(1, 5000) if col.endswith("Id") else 1
    if "REAL" in t or "FLOA" in t or "DOUB" in t:
        return 10.5
    if "BLOB" in t:
        return b""
    low = col.lower()
    if low.endswith("at") or "time" in low:
        return f"2026-{random.randint(1,12):02d}-{random.randint(1,28):02d} 10:00:00"
    if low.endswith("date") or low.endswith("day") or low in ("month", "year"):
        return f"2025-{random.randint(1,12):02d}-{random.randint(1,28):02d}"
    if any(k in low for k in NUMERIC):
        return "10.5000"
    return f"{col[:12]}-{i}"

def seed(con):
    random.seed(7)
    con.execute("PRAGMA foreign_keys=OFF")
    con.execute("PRAGMA journal_mode=WAL")
    for table, n in VOLUMES.items():
        cols = columns(con, table)
        if not cols:
            print(f"  ! {table} مش موجود")
            continue
        names = [c[1] for c in cols if not c[5]]
        uniq = unique_single(con, table)
        placeholders = ",".join("?" * len(names))
        quoted = ",".join(f'"{c}"' for c in names)
        rows = []
        for i in range(n):
            rows.append([value(table, c[1], c[2], c[5], uniq, i) for c in cols if not c[5]])
        con.executemany(f'INSERT INTO "{table}" ({quoted}) VALUES ({placeholders})', rows)
        con.commit()
    con.execute("ANALYZE")
    con.commit()

PROBES = [
    ("مبيعات صنف: مجموع كميات سطور الفواتير لصنف",
     'SELECT COUNT(*), SUM(CAST("Qty" AS REAL)) FROM "InvoiceLines" WHERE "ItemId" = 7'),
    ("حركة شراء صنف: سطور أوامر الشراء",
     'SELECT COUNT(*), SUM(CAST("Qty" AS REAL)) FROM "PurchaseOrderLines" WHERE "ItemId" = 7'),
    ("سطور فاتورة مورد (كشف حساب المورد)",
     'SELECT COUNT(*), SUM(CAST("Qty" AS REAL)) FROM "SupplierBillLines" WHERE "BillId" = 42'),
    ("فواتير مورد بالفترة",
     'SELECT COUNT(*) FROM "SupplierBills" WHERE "SupplierId" = 5 AND "BillDate" >= \'2026-01-01\''),
    ("سجلات الإنتاج لموظف (الأجر بالقطعة)",
     'SELECT COUNT(*) FROM "ProductionLogs" WHERE "EmployeeId" = 5 AND "WorkDate" >= \'2026-01-01\''),
    ("فحص الحذف النهائي للصنف (HardDeleteService)",
     'SELECT EXISTS(SELECT 1 FROM "InvoiceLines" WHERE "ItemId" = 7)'),
    ("سطور الاستلام لصنف (تكلفة آخر شراء)",
     'SELECT COUNT(*) FROM "GoodsReceiptLines" WHERE "ItemId" = 7'),
    ("أوامر الشغل لعميل (كشف العميل)",
     'SELECT COUNT(*) FROM "ProductionOrders" WHERE "CustomerId" = 5'),
]

def measure(con, sql, runs=7):
    times = []
    for _ in range(runs):
        t0 = time.perf_counter()
        con.execute(sql).fetchall()
        times.append((time.perf_counter() - t0) * 1000)
    return statistics.median(times)

def plan(con, sql):
    return " | ".join(r[3] for r in con.execute("EXPLAIN QUERY PLAN " + sql))

def drop_new(con):
    for name, _t, _c in NEW_INDEXES:
        con.execute(f'DROP INDEX IF EXISTS "{name}"')
    con.commit()

def create_new(con):
    for name, table, cols in NEW_INDEXES:
        con.execute(f'CREATE INDEX IF NOT EXISTS "{name}" ON "{table}" ({",".join(chr(34)+c+chr(34) for c in cols)})')
    con.commit()

def main():
    con = sqlite3.connect(DB)
    if "--no-seed" not in sys.argv:
        print("حشو البيانات…")
        seed(con)
    drop_new(con)
    con.execute("ANALYZE")
    before = [(p, measure(con, s), plan(con, s)) for p, s in PROBES]
    create_new(con)
    con.execute("ANALYZE")
    after = [(p, measure(con, s), plan(con, s)) for p, s in PROBES]
    print(f'\n{"الاستعلام":<52}{"قبل (ms)":>12}{"بعد (ms)":>12}{"التحسن":>12}')
    for (p, b, bp), (_p, a, ap) in zip(before, after):
        speed = f"{b / a:.1f}x" if a > 0 else "-"
        print(f"{p:<52}{b:>12.2f}{a:>12.2f}{speed:>12}")
    print("\nخطط التنفيذ:")
    for (p, _b, bp), (_p2, _a, ap) in zip(before, after):
        print(f"\n{p}\n  قبل : {bp}\n  بعد : {ap}")

if __name__ == "__main__":
    main()
