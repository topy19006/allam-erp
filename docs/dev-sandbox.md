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

## ٧) قبل أي PR — المقارنة مش الـcheck

`git apply --check` بيثبت إن **السياق مطابق**، **مش إن الباتش مش بيشيل شغل حد تاني.**
باتش بيلزق على أي شجرة فيها سطور مطابقة، حتى لو جواه حذف ٥٠٠ سطر من شغل اتعمل بعد ما الفرع اتفرّع.

**قبل فتح أي PR:**

```bash
gh api repos/<owner>/<repo>/compare/main...<branch> \
  --jq '.files[] | "\(.filename) +\(.additions)/-\(.deletions)"'
```

- **بص على `additions`/`deletions` لكل ملف**، مش على عدد الملفات بس.
- **حذف مش متوقع = الفرع قديم، مش الباتش ذكي.** لو ملف اتشال منه ١٠٠ سطر وإنت مش قاصد، الفرع مبني على أساس أقدم من `main` وهي هيرجّعه لورا عند الدمج.
- **الأخطر: الفروع الجاهزة مش ملفات الـpatch.** ملف الـpatch بيتعمل من `git diff` على أساس معروف ومحدود. الفرع الجاهز ممكن يكون متأخر ٤٠+ كوميت ومحدش واخد باله — والعَرَض الأول بيبان كخطأ بناء واحد (`CS0115` مثلًا) فتحسبه مشكلة صغيرة وهو مش كده.
- **مثال حقيقي (١ يناير ٢٠٢٧):** فرع `topy19006-patch-22` كان ٢٧ ملف مقابل `main` فيه **٥١٠ سطر محذوف** (`NumberDirectionTests` −110، `tools/AllamErp.UiSnapshot/Program.cs` −180، `ReportIdleStockViewModel` −22، `SalesAnalysisViewModel` −10، `QtyFormat` في `ReportWasteViewModel`). أول علامة كانت `CS0115` واحدة. اتقفل الفرع واتمسح، والباتش المفيد اتعمل من جديد على `main`.
