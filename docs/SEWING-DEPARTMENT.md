# قسم الخياطة (Sewing) — أمر القسم وتكلفته

القسم مستقل زي السلك سكرين: **الأمر بيتعمل من جوه القسم**، ومربوط بيه من لحظة الإنشاء.
شاشة «أوامر التشغيل» المركزية عرض ومتابعة بس — زرار الإنشاء اتشال منها.

## الملفات

| الملف | الدور |
|---|---|
| `src/AllamErp.Domain/Calculators/SewingCosting.cs` | محرك حساب الأمر: القماش في CMT مستبعد، الإيراد مصنعية المراحل، الهالك من نسبة المستخدم، الهامش على سعر البيع. |
| `src/AllamErp.Application/Services/SewingService.cs` | قائمة/فتح/حفظ أوامر القسم، وبيخزّن الحساب في بنود تكلفة الأمر + مكونات المصنعية والوقت. |
| `src/AllamErp.Wpf/ViewModels/SewingOrderFormViewModel.cs` | فورم الأمر (جديد/تعديل) — بينفّذ `IDepartmentOrderForm`. |
| `src/AllamErp.Wpf/Views/Screens/SewingOrderFormView.xaml` | الفورم كعنصر مستقل بيتستضاف في أي شاشة. |
| `src/AllamErp.Wpf/ViewModels/SewingViewModel.cs` + `Views/Screens/SewingView.xaml` | شاشة القسم: قائمة الأوامر + مؤشرات + فتح الأمر بتكلفته وربحه + ورقة المصنعية. |
| `src/AllamErp.Infrastructure/Reporting/SewingPrints.cs` | ورقة المصنعية A4 — أبيض وأسود بس، موفّرة للحبر. |

## العقد مع شاشة الأوامر الموحّدة

`src/AllamErp.Wpf/Navigation/IDepartmentOrderForm.cs`:

```csharp
public interface IDepartmentOrderForm
{
    string Department { get; }        // Departments.Sewing
    string DepartmentTitle { get; }   // «الخياطة»
    string FormTitle { get; }
    bool IsOpen { get; }
    Task OpenNewAsync();
    Task<bool> OpenExistingAsync(int orderId);
    void Close();
    Task<Result<int>> SaveAsync();
    event EventHandler<int>? Saved;
    event EventHandler? Closed;
}
```

- `SewingOrderFormViewModel` مسجّل في الـDI بالعقد كمان، فالشاشة الموحّدة بتاخد
  `IEnumerable<IDepartmentOrderForm>` وتلاقي كل أقسام النظام من غير ما تعرف أسماء الكلاسات.
- الشاشة الموحّدة بتستضيف `SewingOrderFormView` وتحطّ الـ`DataContext` = الفورم.
- **مفيش فورم تاني للخياطة**: أي قسم جديد بيعمل كلاس فورم بينفّذ نفس العقد.

## الافتراضيات اللي القسم بيفرضها

- **نوع التشغيل:** افتراضي «تصنيع للغير (CMT)» — من `OperationModes.DefaultFor(Departments.Sewing)`،
  وبيتغيّر على كل أمر لـ«لحسابي» أو «طباعة للغير».
- **القماش:** في CMT/الطباعة للغير **مستبعد من التكلفة** (بضاعة العميل) وبيفضل ظاهر كسطر بقيمة صفر،
  وفي «لحسابي» داخل في التكلفة والإيراد سعر البيع.
- **الماكنة:** مفتاح «ملكي (إهلاك)» / «تطبيع عند الغير»، الافتراضي ملكي.
- **الهالك:** حقل إدخال (٣٪ للعرض بس)، والحساب = النسبة × (القماش + الأجور + المكن).
- **المراحل:** قص · خياطة · تشطيب (وأي مرحلة نشطة في `ProductionStages`)، ولكل مرحلة
  **مصنعية قطعة** و**أجر قطعة** و**وقت قطعة**.
- **الفلوس:** `decimal` بمقياس ١/١٠٠٠٠ (`RoundingPolicy.Money`)، والتقريب مرة واحدة في السطر.
- **مفيش ثوابت في الكود:** أي سعر أو نسبة أو وقت جاي من الشاشة أو من بيانات المستخدم.

## اللي القسم بيعيد استخدامه (مش بيعيد بناءه)

- **أجور العمال بالمرحلة:** `EmployeeStageRate` + `StagePieceRate` (بسعر ساري بتاريخ) — شاشة
  «أسعار القطع». الفورم بيقترح أجر القطعة للمرحلة من متوسط المسجّل، والمستخدم بيغيّره.
- **وقت المرحلة المعياري:** `StageCapacity.StandardMinutesPerPiece`.
- **خصم الغياب:** `PayrollPolicy` بأساس ٢٦/٣٠/أيام الشهر/أيام العمل/بدون خصم، والإعداد
  `HR.AbsenceDeductionBasis`. **ملاحظة:** لو الإعداد فاضي، القيمة المرجّحة حاليًا
  «أيام الشهر» مش ٢٦ — القرار ده بتاع الرواتب، مش قسم الخياطة.
- **المراحل والتقدم:** `ProductionStage` + `OrderStageProgress` + `ProductionService` (السجل، الدفعات، التسليم).

## التخزين

| البيانات | المكان |
|---|---|
| نوع التشغيل · الماكنة · الهالك · سعر القطعة · التكلفة · الربح · الهامش | أعمدة `ProductionOrder` (من `OrderBase`) |
| بنود التكلفة (قماش · أجر كل مرحلة · مكن · هالك · مصاريف) | `OrderCostLine` بمفاتيح `SewingCostCategories` |
| مصنعية كل مرحلة ووقتها | `OrderComponent` بنوع `sewing_fee` / `sewing_time` (مش بنود تكلفة) |

المصنعية والوقت بيتخزّنوا في مكونات الأمر عشان **أي حساب تكلفة تاني في النظام ما يعدّهمش تكلفة**.

## الاختبارات

- `tests/AllamErp.Domain.Tests/SewingCostingTests.cs` — ١١ اختبار على المحرك (CMT، لحسابي، الهالك، التقريب، القسمة على صفر).
- `tests/AllamErp.Integration.Tests/SewingServiceTests.cs` — ٦ اختبارات على SQLite: إنشاء أمر CMT ببنوده،
  فتحه تاني بنفس الأرقام، «لحسابي» بالقماش، التعديل من غير تكرار البنود، والقائمة بالربح ونوع التشغيل.
