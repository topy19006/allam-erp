## فحص تكامل البيانات — generated — 30/12/2026 19:11

**0 فحص فيهم مشاكل** من 14 فحص · إجمالي 0 حالة · أثر مالي 0.00 ج.م

| # | الفحص | الخطورة | عدد الحالات | الأثر (ج.م) | إصلاح آلي | أمثلة |
|---|---|---|---|---|---|---|
| 1 | مبالغ بكسور قرش (`amount.fraction`) | warn | 0 | 0.00 | يدوي |  |
| 2 | فاتورة بمبلغ سالب (`amount.negativeInvoice`) | warn | 0 | 0.00 | يدوي |  |
| 3 | مستندات بلا طرف (`document.withoutParty`) | danger | 0 | 0.00 | يدوي |  |
| 4 | إجمالي الفاتورة ≠ مجموع سطورها (`invoice.headerVsLines`) | danger | 0 | 0.00 | يدوي |  |
| 5 | فاتورة من غير قيد محاسبي (`invoice.noEntry`) | danger | 0 | 0.00 | يدوي |  |
| 6 | صافي الفاتورة ≠ مجموع صافي السطور (`invoice.subtotalVsLines`) | warn | 0 | 0.00 | يدوي |  |
| 7 | إجمالي فاتورة مش مطابق لمكوّناته (`invoice.totalVsComponents`) | danger | 0 | 0.00 | آه |  |
| 8 | قيود بدون سطور (`journal.empty`) | danger | 0 | 0.00 | يدوي |  |
| 9 | قيود غير متوازنة (`journal.unbalanced`) | danger | 0 | 0.00 | يدوي |  |
| 10 | سطور بلا مستند (`line.orphan`) | danger | 0 | 0.00 | يدوي |  |
| 11 | مراجع مخازن مكسورة (`reference.missingWarehouse`) | danger | 0 | 0.00 | يدوي |  |
| 12 | رصيد المخزن ≠ مجموع حركاته (`stock.balanceVsMovements`) | danger | 0 | 0.00 | يدوي |  |
| 13 | حركة مخزون على صنف مش موجود (`stock.movementWithoutItem`) | danger | 0 | 0.00 | يدوي |  |
| 14 | أرصدة مخزون سالبة (`stock.negative`) | danger | 0 | 0.00 | يدوي |  |
