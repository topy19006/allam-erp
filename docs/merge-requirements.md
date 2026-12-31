# شروط الدمج في الريبو ده

ملاحظات من الواقع: اللي بيتحقق فعلًا في `topy19006/allam-erp`، وإزاي تعرف الشرط الناقص من غير ما تضيّع دورة CI.

## اللي مطلوب فعلًا

1. **مفيش مراجعة مطلوبة.** الـPR بيتدمج من غير approve (بيظهر «No reviews» وبيعدي).
2. **مفيش فحوصات إلزامية ثابتة.** PR بيعدّل ملفات docs بس دخل بصفر فحوصات (#686) واتدمج عادي.
3. **اللي بيمنع الدمج فعلًا:**
   - **تعارض مع main** — «This branch has conflicts that must be resolved».
   - **فشل فحص** — «Some checks were not successful».
   - **workflows مستنية موافقة** لما الـPR بيلمس ملفات `.github/workflows/` — «N workflows awaiting approval» + زر **Approve workflows to run**. لحد ما حد يدوسه، الفحص مش بيبدأ أصلًا.
4. **الدمج بـmerge commit**، مش squash ولا rebase.

## إزاي تعرف الشرط الناقص

- افتح صفحة الـPR وانزل لصندوق **Merge info** (تحت المحادثة، فوق زر الدمج مباشرة).
- الترتيب فيه: **Checks** → **Conflicts** → **Merge state**.
- لو ظهرت «Merging is blocked due to failing merge requirements»، **السبب هو السطر اللي فوقها مباشرة**.
- **«Loading Merge status»** أو **«Checking for the ability to merge automatically…»** معناها إن GitHub لسه بيحسب — **استنى ١٠–٢٠ ثانية واقرا تاني**. دي **مش** تعارض.

## main بيتحرك بسرعة

- الليلة كل دمج بيغيّر main، فـ**«Update branch»** بيظهر بعد كل دمج تقريبًا — ده طبيعي، ومش شرط تحدّث الفرع قبل الدمج.
- **فرع قديم + فشل تستات مش في ملفاته = جرّب «Update branch» الأول** قبل ما تدوّر في الكود: غالبًا الفشل من إن main اتغيّر تحته.

## نصيحة تشغيل

- **متفسّرش رد API فاضي على إنه «مفيش فحوصات»**. لما حصة `api.github.com` تخلص (403 / remaining 0)، الرد بيرجع فاضي — والحقيقة في صفحة الـPR نفسها.
