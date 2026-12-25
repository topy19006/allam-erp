# عقد الأقسام المشترك (ERP contract)

الملف ده هو السطح الوحيد اللي كل أقسام المصنع بتبني عليه. أي وكيل بيشتغل على قسم
**بيستخدم الأسماء دي زي ما هي** — مفيش قسم بيعرّف نسخته الخاصة.

الكود: `src/AllamErp.Domain/Entities/Operations.cs` · `CustomerCustody.cs` ·
`src/AllamErp.Application/Abstractions/IDepartmentProfitService.cs`

## ١) نوع التشغيل — `OperationMode`

| القيمة | المعنى | المواد في التكلفة | البضاعة | الإيراد |
|---|---|---|---|---|
| `OwnAccount` (0) | لحسابي | ✅ | ملكنا | سعر البيع |
| `PrintForOthers` (1) | طباعة للغير | ❌ | ملك العميل | الأجرة |
| `CmtForOthers` (2) | تصنيع للغير (CMT) | ❌ | قماش العميل | الأجرة |

- الأسئلة بتتسأل من `OperationModes.MaterialsInCost` · `GoodsOwnedByUs` · `RevenueIsSalePrice` — مش `if` مكتوبة في الشاشة.
- الافتراضي: `OperationModes.DefaultFor(department)` — الخياطة `CmtForOthers`، وأقسام الطباعة `PrintForOthers`. الاختيار على كل أمر.
- `OperationModes.TitleAr(mode)` للعرض.

## ٢) الأقسام — `Departments`

`Sewing` = `"sewing"` · `Silk` = `"silk"` · `Dtf` = `"dtf"` · `Sub` = `"sub"` · `General` = `"general"`

- `Departments.ProfitCenters` = الأربعة اللي بتتقفل على نفسها في تقرير الأرباح.
- `Departments.OfWarehouseKind(kind)` = القسم اللي المخزن بيتبعه (**القاعدة الوحيدة**؛ `InventoryQueryService.DepartmentOf` بيفوّض لها).
- `Departments.TitleAr` / `WarehouseTitleAr` للعرض.

## ٣) أنواع المخازن — `WarehouseKinds`

`Warehouse.Kind` نص. الأنواع: `garment` · `printing` · `finished` · `scrap` · **`dtf`** · **`sub`**.
`WarehouseKinds.DepartmentKinds` = اللي بتعمل مخزن قسم جوه المركزي (`garment`, `printing`, `dtf`, `sub`).

الشجرة: المركزي ← سلك سكرين · DTF · سبلميشن · خياطة. مجموع الفروع = المركزي في الأصناف والقيمة.

## ٤) الأمر — `OrderBase` / `IOperationOrder`

```csharp
public abstract class OrderBase : IOperationOrder
{
    public string Department { get; set; }          // القسم اللي الأمر اتولد جواه — مش nullable
    public OperationMode Mode { get; set; }        // افتراضي PrintForOthers، والخياطة CmtForOthers
    public bool MachineOwned { get; set; }         // افتراضي true = إهلاك ملك، false = تطبيع عند الغير
    public decimal WastePercent { get; set; }      // إدخال المستخدم، صفر لحد ما يكتبه
}
```

- **الأمر بيتعمل من جوه القسم**: الدخول من القسم → شاشة أوامره → «أمر جديد». القسم بيتحدد من مكان الإنشاء، مش من قائمة منسدلة بعدين.
- **شاشة «كل الأوامر» عرض ومتابعة بس** — فلترة وتقارير، **من غير زرار إنشاء**.
- الأمر اللي بيعدي على أكتر من قسم: القسم التاني بيبقى **مرحلة/بند جوه نفس الأمر**، مش أمر جديد.
- `ProductionOrder` و`PrintingJob` بيورّثوا `OrderBase`. أي أمر جديد (DTF · سبلميشن) **لازم يورّث `OrderBase`** كذلك.
- `OrderDefaults.WastePercentForDisplay` = ٣ — **قيمة عرض أولية في الشاشة بس**، مش ثابت حساب.
- مفيش نسبة هالك أو سعر مكن ثابت في الكود: الحساب بيمشي على اللي في الحقل.

## ٥) أمانة قماش العملاء — `CustomerCustody`

`CustomerId` · `WarehouseId` · `FabricDesc` · `RollWidthCm` · `MetresIn` · `MetresOut` · `Balance` (محسوب = داخل − مصروف).

- **باين في المخزن، وبيتجرد لوحده، ومش في قيمة المخزن.**
- الجدول: `CustomerCustodies` (على `IAppDbContext`).

## ٦) أرباح الأقسام — `IDepartmentProfitService`

```csharp
Task<Result<IReadOnlyList<DepartmentProfitLine>>> GetProfitAsync(
    DateOnly fromDate, DateOnly toDate,
    CostAllocationBasis basis = CostAllocationBasis.Revenue,
    CancellationToken cancellationToken = default);
```

`DepartmentProfitLine`: إيراد · مواد · عمالة · مصاريف · ربح مباشر · تكلفة موزّعة · ربح بعد التوزيع · هامش · نسبة المساهمة.

- التكلفة المشتركة (إيجار · كهرباء · إدارة) تتوزّع بقاعدة ظاهرة على الشاشة: `Revenue` أو `OperatingHours`.
- **الربح المباشر** (قبل التوزيع) و**الربح بعد التوزيع** الاتنين ظاهرين.
- التحويل الداخلي بين الأقسام: إيراد للقسم اللي سلّم وتكلفة للقسم اللي استلم — عشان الأرباح متتضاعفش.

## ٧) عمالة الأقسام — `IDepartmentLabourProvider`

تقرير أرباح الأقسام بياخد خانة **العمالة** من هنا، مفيش رقم عمالة تاني في النظام:

```csharp
Task<Result<IReadOnlyList<DepartmentLabourLine>>> GetLabourAsync(
    DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken = default);
```

- `DepartmentLabourLine`: مفتاح القسم · الاسم العربي · أجور · إضافي · تأمينات · **إجمالي العمالة** ·
  ساعات الإنتاج · تكلفة الساعة · عدد العمال.
- `Department` مفتاح العقد (`Departments.Sewing` … `Departments.General`)، والتحويل من أي نص
  بيكتبه المستخدم («خياطة» · «سلك سكرين» · «طباعة» · «سبلميشن» · «DTF») بيتم في
  `Departments.KeyFor` — أي نص مش معروف بيرجع `General`، فمفيش سطر عمالة بيضيع.
- التنفيذ الموجود: `LabourCostService` (Application) — بيلمّ شهور الفترة من نفس حساب شاشة
  تكلفة العمالة (`MonthlyAsync`)، فالشاشة والتقرير بيعرضوا نفس الرقم.
- عدد العمال في الفترة = **أكبر** رقم في الشهور، مش مجموعها.
- `IDepartmentProfitService` بيحط `TotalLabour` في `DepartmentProfitLine.Labour`، و**مفيش** قسم
  بيعمل نسخة تانية من `IDepartmentProfitService` أو من حساب العمالة.
