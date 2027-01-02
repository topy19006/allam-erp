# بيئة تشغيل الوكلاء (لينكس) — من غير تجربة وإعادة محاولة

الملف ده مكتوب من تجربة فعلية على `main` يوم ٢٠٢٧-٠١-٠١. الهدف: أي وكيل جديد يوصل لبناء
وتشغيل تستات في **٣ دقايق** بدل ما يضيّع نص ساعة في المحاولات.

## ١) .NET SDK ١٠ — مسارين، واختار على حسب اللي محتاجه

### أ) الأسرع — لو مش محتاج الـSDK يفضل بعد الرن

```bash
curl -sL -o /tmp/dotnet-sdk.tar.gz \
  https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.405/dotnet-sdk-10.0.405-linux-x64.tar.gz
mkdir -p /tmp/dotnet && tar xzf /tmp/dotnet-sdk.tar.gz -C /tmp/dotnet
```

**ليه `/tmp`:** فك الأرشيف في `/workspace` أخد **أكتر من ٣ دقايق** (القرص الشبكي بطيء في الملفات
الصغيرة)، ونفس الفك في `/tmp` أخد **٤ ثواني**. متضيّعش الوقت ده تاني.

### ب) الباقي بين الرنات — سكربت التنصيب الرسمي في `/workspace`

الملف بينزل من `https://dot.net/v1/dotnet-install.sh`، وهو بينزّل نفس الـSDK من:

```
https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.405/dotnet-sdk-10.0.405-linux-x64.tar.gz
```

(المقاس 243,163,691 بايت — **الفك** هو الجزء البطيء، مش التنزيل.)

```bash
curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
bash /tmp/dotnet-install.sh --channel 10.0 --install-dir /workspace/dotnet --no-path
```

`--no-path` مقصود: مش بيلمس `PATH`، فبتنادي الـSDK بالمسار الكامل بعد كده.

**التنصيب ده بيتجاوز مهلة الرن (١٢٠ ثانية)** على القرص البطيء. شغّله **مفصول** عن الـbash،
وارجع اسأل عليه في رنات بعدها:

```bash
(setsid nohup bash -c 'bash /tmp/dotnet-install.sh --channel 10.0 --install-dir /workspace/dotnet --no-path' \
  > /tmp/dotnet-install.log 2>&1 &)
```

بعد كده في كل رن:

```bash
tail -2 /tmp/dotnet-install.log
ls /workspace/dotnet/dotnet
```

الوقت الحقيقي الكلي: **٢–٣ دقايق** موزّعين على رنات.

> **تحذير:** الرنتر بيقتل العمليات المفصولة أحيانًا لما الـbash يرجع (رسالة
> `detached child processes were terminated`). لو حصل، أعد نفس الأمر — التنصيب
> **idempotent** ومابيكسرش حاجة.
>
> بديل أسرع لو التنزيل مشكلة: نزّل الـtar في رن، وفكّه `tar -xzf` في رن تاني.

> **تحذير `/tmp`:** `/tmp` ممكن يتمسح بين الرنات. **الـSDK بس هو اللي يتنزّل في `/tmp`** — أي حاجة
> عايزها تفضل (باتشات، ملاحظات، ملفات تشخيص) اكتبها في `/workspace` أو ابعتها في رسالة.
> متبنيش على إن `/tmp/erp` موجود في الرن اللي بعده.

**التأكد:**

```bash
/workspace/dotnet/dotnet --version     # 10.0.405
```

## ٢) الريبو

```bash
git clone --depth 1 --single-branch https://github.com/topy19006/allam-erp.git /tmp/erp
```

الريبو **public**، فالقراءة مش محتاجة توكن. لو عندك نسخة قديمة في `/workspace`:
`git clone --shared /workspace/allam-erp /tmp/erp && cd /tmp/erp && git checkout origin/main`.
**الشغل في `/tmp/erp`** لنفس سبب السرعة (المستودع ٢٦٠٠+ ملف).

- **`git fetch origin` الكامل بيتجاوز المهلة** على المستودع ده. اللي ينجح: `git fetch origin <sha> --depth=1`.
- **`git status` على مستودع فيه لقطات بيقع في المهلة.** امنع `git add` على مسارات محددة بدل `-A`.

## ٣) متغيّرات البيئة (قبل أي `dotnet`)

```bash
export PATH=/tmp/dotnet:$PATH          # أو /workspace/dotnet حسب المسار اللي اخترته
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
export DOTNET_CLI_HOME=/tmp/dnhome NUGET_PACKAGES=/tmp/nuget
```

## ٤) البناء والاختبار

```bash
# المكتبات (سريع)
dotnet build src/AllamErp.Application/AllamErp.Application.csproj -c Release

# الاختبارات — الفلتر بيوفر دقايق
dotnet test tests/AllamErp.Integration.Tests/AllamErp.Integration.Tests.csproj \
  -c Release --filter 'FullyQualifiedName~Attendance|FullyQualifiedName~Payroll'
```

`--no-restore` و`--no-build` مش تجميل: `restore` و`build` من الصفر على القرص ده بيعدّوا المهلة.

**مهم:** `tests/AllamErp.Wpf.Tests` و`src/AllamErp.Wpf` **بيتبنوا على لينكس** — بس لازم الفلاج ده:

```bash
dotnet build src/AllamErp.Wpf/AllamErp.Wpf.csproj -c Release -p:EnableWindowsTargeting=true
```

ده بيحمّل `Microsoft.WindowsDesktop.App.Ref` من NuGet وبيتحقق من أي تعديل **C# أو XAML** قبل ما
تبعته. قبل الفلاج ده كان كل وكيل بيقول «الـWPF مش بيتبني على لينكس» ويبعت تعديلات غير متحقَّقة.

### إيه اللي بيتبني على لينكس وإيه لأ

| المشروع | TargetFramework | لينكس |
|---|---|---|
| `AllamErp.Domain` · `Shared` · `Application` · `Infrastructure` | `net10.0` | ✅ |
| `AllamErp.Application.Tests` · `AllamErp.Integration.Tests` | `net10.0` | ✅ |
| `AllamErp.Wpf` | `net10.0-windows` | ✅ **بيترجم** بالفلاج `-p:EnableWindowsTargeting=true` |

**WPF بيترجم على لينكس — بس مش بيشتغل.** الفلاج بيفتح الباب للـSDK، **مش بينزّل ويندوز**:

- ✅ **أخطاء الترجمة بتتلقط محلياً** — قبل الدفع.
- ❌ **السلوك مش بيتأكد**: `AllamErp.Wpf.Tests` (`net10.0-windows`) بيرفض التشغيل:
  `Framework Microsoft.WindowsDesktop.App version 10.0.0 must be installed`.
- ✅ **تستات `net10.0` العادية** (`Application.Tests` · `Integration.Tests`) بتشتغل عادي.

**الصياغة الصح لما تسلّم:** «اتبنى ٠ errors، والتستات محتاجة ران» — مش «التستات عدّت» ولا «التستات مش بتشتغل».

**البناء الطويل (أول WPF build ≈ ٦٥–١١٠ ثانية):** شغّله مفصول وارجع اقرا اللوج،
`(setsid nohup bash -c '... build ... > /tmp/wpfbuild.log 2>&1; echo DONE_$? >> /tmp/wpfbuild.log' &)`
وبعدها `tail -3 /tmp/wpfbuild.log` — أول سطر بعد «Time Elapsed» بيقول النتيجة.

## ٥) أدوات القياس (موجودة في الريبو)

```bash
# قياس محرك الموارد البشرية: ٢٠٠ أو ٥٠٠٠ موظف، وبيتحقق من الأرقام مقابل SQL مستقل
dotnet run --project tools/Allam.HrBench -c Release -- small /tmp/out.json /tmp/hr.db
```

**تحذير مقياس التخزين:** كل عمود `decimal` في SQLite متخزن **×١٠٬٠٠٠** (شوف
`ModelConventions.SqliteScale`). أي أداة بتكتب في القاعدة بـSQL خام **لازم تضرب في ١٠٬٠٠٠**،
وإلا ٦٠٠٠ جنيه بتتقرا ٠٫٦ جنيه، والتأمينات بتتقلب على الحد الأدنى، **وكل المسير بيطلع صافي صفر**.
`SqlSeeder` في `Allam.HrBench` بقى بيعمل كده (باتش ٠١)، وأي أداة جديدة تاخد نفس القاعدة.

## ٦) الدفع والـPR

مفيش توكن GitHub في البيئة دي (لا `gh auth` ولا `.git-credentials`). **الوكيل بيكتب باتش**:

```bash
git add -N <الملف الجديد>          # لازم للـdiff بيبان
git diff -- <ملفات> > /tmp/fix.patch
```

والـmain agent بيوصّله لوكيل عنده التوكن. **كل باتش صغير ومبني على `origin/main` الحالي.**

## ٧) قبل أي PR — الفحص الحاسم مش الـcheck

### الفرق بين `..` و`...` — ده مش تفصيلة

- **`git diff main..branch` (نقطتين) بيضلّل:** بيقارن آخر نسختين، فأي ملف `main` عدّله بعد ما الفرع اتفرّع بيظهر كأنه **حذف**، مع إن `git` وقت الدمج بياخد نسخة `main` لو الفرع مالمسش الملف. الرقم اللي بيطلع من هنا **مش** دليل على رجوع شغل.
- **الصح: `git diff --name-only main...branch`** (تلات نقط من `merge-base`) = الملفات اللي الفرع عدّلها **فعلًا**. التعارض بيحصل في التقاطع بس بينها وبين اللي `main` عدّله بعد التفرّع.
- **الفحص الحاسم: دمج تجريبي** — `git merge --no-commit --no-ff` وبص على الناتج، وبعده `git merge --abort`.
- **السبب الجذري اللي بيكسر البناء: «نسخة كاملة من ملف قديم عدّلته»** — مش «الفرع قديم». لو باتشك بيعيد كتابة ملف كامل من نسخة محفوظة، هتمسح كل اللي `main` ضافه فيه من ساعتها، والباقي هيطلع خطأ ترجمة زي `CS0115` (override من غير أب).

**مثال حقيقي (حصل فعلًا):** فرع كان بيعدّل `InsightTableViewModel.cs`، والنسخة اللي رفعها كانت من أساس قديم مش فيه `PeriodSubtitle` اللي `main` ضافه في `8c49bce8` — فطلع `CS0115` في `ReportManagementViewModel`. وفي نفس الوقت `git diff main..branch` قال «٢٧ ملف، ٥١٠ سطر محذوف»، وده كان **مبالغة**: ملف زي `NumberDirectionTests.cs` كان `main` ضافه بعد التفرّع والفرع مالمسوش، فالدمج كان هياخده من `main`.

**القاعدة:** `git show origin/main:path` قبل أي تعديل، و`git diff --name-only main...branch` قبل أي تقرير.

**وملف موجود على `main` بمحتوى مختلف مش «تعارض» — ده محتوى بيضيع.** أي PR بيستبدل ملف موجود لازم يتقارن باللي على `main` سطر بسطر قبل الدمج.

### `apply --check` مش بناء

- **`git apply --check` بيجاوب على سؤال واحد: الباتش بيلزق؟** — والبناء بيجاوب على: **بيشتغل؟** والاتنين مش نفس السؤال.
- **حالة حقيقية:** باتشين (`fix-db-attempts-counter` و`fix-license-serial`) كانوا `apply --check` نضيفين، **وفشلوا في البناء بـ`error CS0234: The type or namespace name 'Swallow' does not exist`** — لأنهم بينادوا كلاس بيضيفه باتش تالت. الاتنين بيتطبقوا ومايترجموش.
- **القاعدة:** باتش بيعتمد على كود مش على `main` = باتش مش موجود. **لو باتشك بينادي حاجة، يا إما ضمّها، يا إما أثبت إنها على `main` — مش بس إن الباتش بيلزق.**
- **و`0 Error(s)` مش تحقق برضه:** الترجمة بتقول إن الكود بيتبني، مش إن السلوك صح. أي حكم على سلوك أو شكل محتاج ران.

## ٨) مطبّات

- **القرص بطيء.** `du -sh /workspace/dotnet` لوحده عدّى ٣٠ ثانية. قسّم الشغل على رنات.
- **`restore` محتاج شبكة.** أول build بيعمل restore من NuGet — لو الشبكة قطعت، أعد.
- **مفيش `pip`/`node` في صندوق الأدوات** — سكربتات بايثون/نود تشتغل في صندوق الـworkspace.
- **الاختبارات بتقيس سلوك مش نص.** لما تغيّر رسالة أو حالة، اختبر الدالة نفسها مش الـstring في الشاشة.
