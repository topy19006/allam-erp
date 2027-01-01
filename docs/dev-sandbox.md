# بيئة تشغيل الوكلاء (لينكس) — من غير تجربة وإعادة محاولة

الملف ده مكتوب من تجربة فعلية على `main` يوم ٢٠٢٧-٠١-٠١. الهدف: أي وكيل جديد يوصل لبناء
وتشغيل تستات في **٣ دقايق** بدل ما يضيّع نص ساعة في المحاولات.

## ١) .NET SDK ١٠ — نزّله في `/tmp` مش في `/workspace`

```bash
curl -sL -o /tmp/dotnet-sdk.tar.gz \
  https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.405/dotnet-sdk-10.0.405-linux-x64.tar.gz
mkdir -p /tmp/dotnet && tar xzf /tmp/dotnet-sdk.tar.gz -C /tmp/dotnet
```

**ليه `/tmp`:** فك الأرشيف في `/workspace` أخد **أكتر من ٣ دقايق** (القرص الشبكي بطيء في الملفات
الصغيرة)، ونفس الفك في `/tmp` أخد **٤ ثواني**. متضيّعش الوقت ده تاني.

> **تحذير:** `/tmp` ممكن يتمسح بين الرنات. **الـSDK بس هو اللي يتنزّل في `/tmp`** — أي حاجة
> عايزها تفضل (باتشات، ملاحظات، ملفات تشخيص) اكتبها في `/workspace` أو ابعتها في رسالة.
> متبنيش على إن `/tmp/erp` موجود في الرن اللي بعده.

## ٢) الريبو

```bash
git clone --depth 1 --single-branch https://github.com/topy19006/allam-erp.git /tmp/erp
```

الريبو **public**، فالقراءة مش محتاجة توكن. لو عندك نسخة قديمة في `/workspace`:
`git clone --shared /workspace/allam-erp /tmp/erp && cd /tmp/erp && git checkout origin/main`.
**الشغل في `/tmp/erp`** لنفس سبب السرعة (المستودع ٢٦٠٠+ ملف).

## ٣) متغيّرات البيئة (قبل أي `dotnet`)

```bash
export PATH=/tmp/dotnet:$PATH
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

**مهم:** `tests/AllamErp.Wpf.Tests` و`src/AllamErp.Wpf` **بيتبنوا على لينكس** — بس لازم الفلاج ده:

```bash
dotnet build src/AllamErp.Wpf/AllamErp.Wpf.csproj -c Release -p:EnableWindowsTargeting=true
```

ده بيحمّل `Microsoft.WindowsDesktop.App.Ref` من NuGet وبيتحقق من أي تعديل **C# أو XAML** قبل ما
تبعته. قبل الفلاج ده كان كل وكيل بيقول «الـWPF مش بيتبني على لينكس» ويبعت تعديلات غير متحقَّقة.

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

`git apply --check` بيثبت إن **السياق مطابق**، **مش إن الفرع مش بيشيل شغل حد تاني.**

### الفرق بين `..` و`...` — ده مش تفصيلة

```bash
git diff origin/main <branch>          # نقطتين — بيضلّل
```

النقطتين بيقارنوا **آخر نسختين**. أي ملف `main` عدّله بعد ما الفرع اتفرّع بيظهر كأنه **«محذوف»** — مع إن git وقت الدمج بياخد نسخة `main` لو الفرع مالمسش الملف. **فأرقام زي «٥٠٠ سطر محذوف» في فرع قديم مش دليل على رجوع شغل.**

```bash
# الملفات اللي الفرع عدّلها فعلًا (من merge-base)
git diff --name-only origin/main...<branch>

# اللي main عدّله بعد التفرّع
git diff --name-only $(git merge-base origin/main <branch>) origin/main
```

**الخطر في التقاطع بس:** ملف الفرع عدّله **بنسخة كاملة قديمة**، و`main` عدّله بعده. الملف اللي الفرع مالمسوش **مش خطر**، حتى لو الفرع متأخر ٤٠ كوميت.

### الفحص الحاسم: دمج تجريبي

```bash
git checkout -B trial origin/main
git merge --no-commit --no-ff <branch>
git diff --stat          # ده اللي هيدخل فعلًا، مش تخمين
git merge --abort
```

### السبب الجذري

مش «الفرع قديم» — **«نسخة كاملة من ملف قديم عدّلته»**. لو باتشك بيعيد كتابة ملف كامل من نسخة محفوظة، هتمسح كل اللي `main` ضافه فيه من ساعتها. العَرَض الأول بيبان كخطأ ترجمة واحد (`CS0115` = override من غير أب) فتحسبه مشكلة صغيرة، وهو بيكشف إن الفرع شايل نسخة قديمة من ملف عدّله هو.

**القاعدة العملية:** `git show origin/main:path` قبل أي تعديل، و`git diff --name-only main...branch` قبل أي تقرير.

### مثال حقيقي (١ يناير ٢٠٢٧)

فرع `topy19006-patch-22` كان بيعدّل `InsightTableViewModel.cs`، والنسخة اللي رفعها كانت من أساس قديم مش فيه `PeriodSubtitle` اللي `main` ضافه في `8c49bce8` — فطلع **`CS0115` في `ReportManagementViewModel`**. وفي نفس الوقت `git diff main..branch` قال «٢٧ ملف، ٥١٠ سطر محذوف»، **وده كان مبالغة**: ملف زي `NumberDirectionTests.cs` كان `main` ضافه بعد التفرّع والفرع مالمسوش، فالدمج كان هياخده من `main`. **الملف الوحيد اللي كان فيه خطر حقيقي هو `InsightTableViewModel.cs`.** الفرع اتقفل واتمسح، والباتش المفيد اتعمل من جديد على `main` — **مش لأن الدمج كان هيمسح ٥٠٠ سطر، لأن ملف واحد كان هيضيع.**
