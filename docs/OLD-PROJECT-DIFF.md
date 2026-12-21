# فرق المشروع القديم (`topy19006/erp`) مقابل اللي بنيناه

المصدر: `https://github.com/topy19006/erp` (Electron + TypeScript + Drizzle + SQLite).
`src/main/db/schema.ts` فيه **١٢٧ جدول**. عندنا **٧١ جدول**.

الوحدات في القديم: `accounting · audit · auth · costing · customers · dashboard · dtf · expenses · hr · inventory · lc · license · network · production · productionFloor · profitability · reports · sales · scheduling · settings · sewing · silkscreen · updater · users · workCenters`.

## موجود عندنا (تغطية كاملة أو أعلى)

| المجال | القديم | عندنا |
| --- | --- | --- |
| المحاسبة | `acc_*` (١٥) | دفتر أستاذ + ميزان + قوائم + ضرائب + إقفال |
| المبيعات | `invoice`, `credit_note_*` | فواتير + عروض + إشعار دائن + مدفوعات |
| المخزون | `inv_*` (١٢) | أصناف + مخازن + أرصدة + حركات + جرد + WAC |
| الخياطة | `sewing_*` (٨) | أوامر إنتاج + مراحل + سجلات + أجور |
| السلك سكرين | `silk_*` (١٧) | أوامر طباعة + تكلفة + تسوية + KPIs (أقل تفصيلاً) |
| العملاء والموردون | `party_*` (٦) | عملاء + موردون + جهات اتصال |
| المستخدمون والصلاحيات | `users`, `roles` | مستخدمون + أدوار + صلاحيات + تدقيق |
| التقارير | `reports` | ٨ تقارير PDF + تقارير مالية |

## ناقص عندنا — مطلوب

1. **DTF كامل (١٦ جدول):** `dtf_printers` · `dtf_press_profiles` · `dtf_sheets` · `dtf_sheet_orders` · `dtf_sheet_logs` · `dtf_consumables` · `dtf_consumption_rates` · `dtf_calibration_logs` · `dtf_maintenance_logs` · `dtf_order_designs` · `dtf_order_garments` · `dtf_order_details` · `dtf_pricing_tiers` · `dtf_quotations` · `dtf_quotation_lines` · `dtf_customer_pricing_overrides`.
2. **LC / اعتمادات مستندية (١٧ جدول `lc_*`).**
3. **المصروفات:** `expense` · `expense_payments` · `exp_recurring_rules`.
4. **HR موسّع (٩ جداول):** سلف وأقساط · إجازات · عطلات · ورديات · أجهزة بصمة · مكافآت/جزاءات · مكافأة نهاية خدمة.
5. **محاسبة متقدمة:** أصول ثابتة · موازنات · شيكات · تسوية بنكية · مستحقات/مصروفات مقدمة · خصم وإضافة ضريبي (WHT).
6. **السلك سكرين التفصيلي:** جدول الخلطة (شبلونة+لون) · مصفوفة ألوان القماش · جدول السقوط للمقاسات · صرف/إرجاع خامات الطباعة · كرت تشغيل الورشة · سند تحصيل PDF · إيصال استحقاقات العامل A4 · تصدير Excel · تعديل/حذف سجل إنتاج مع تصحيح المراحل.
7. **الجدولة (`scheduling`)** — لو مطلوبة.

## مستثنى بقرار المستخدم — لا يُنفَّذ

مراكز العمل (`workCenters`) · عمليات الوصفة (`recipe`) · مصفوفة السعر ومستويات التسعير (`price*`) · الوحدات المتعددة (`unit`, `inv_item_units`) · أرض الورشة (`productionFloor`) · توقع الخامات.

## ملاحظة

`network` و`updater` في القديم خاصين بالـElectron (تحديث تلقائي وشبكة محلية) — عندنا الـWPF بيغطي التشغيل المحلي، والتحديث بيتعمل ببناء جديد.
