# تنصيب .NET 10 في الساندبوكس (لينكس) — وصفة مجرّبة

الهدف: تقدر تبني وتشغّل اختبارات طبقة الأعمال **قبل** ما تدفع أي تغيير، بدل ما تسيب
CI يكتشف الغلطة بعد دورة كاملة.

## ١) الرابط

سكربت التنصيب الرسمي:

```
https://dot.net/v1/dotnet-install.sh
```

بينزّل الـSDK من:

```
https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.405/dotnet-sdk-10.0.405-linux-x64.tar.gz
```

(المقاس 243,163,691 بايت — **الفك** هو الجزء البطيء، مش التنزيل.)

## ٢) الأمر

```bash
curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
bash /tmp/dotnet-install.sh --channel 10.0 --install-dir /workspace/dotnet --no-path
```

`--no-path` مقصود: مش بيلمس `PATH`، فبتنادي الـSDK بالمسار الكامل بعد كده.

## ٣) المسار

```
/workspace/dotnet
```

جوه `/workspace` (اللي بيفضل موجود بين الرنات)، **مش** `/tmp` — `/tmp` بيضيع.

## ٤) التغلّب على مهلة الرن (١٢٠ ثانية)

الفك لوحده بياخد أكتر من المهلة على القرص البطيء. الحل: شغّل التنصيب **مفصول** عن الـbash،
وارجع اسأل عليه في رنات بعدها.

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

**تحذير:** الرنتر بيقتل العمليات المفصولة أحياناً لما الـbash يرجع (رسالة
`detached child processes were terminated`). لو حصل، أعد نفس الأمر — التنصيب
**idempotent** ومابيكسرش حاجة.

بديل أسرع لو التنزيل مشكلة: نزّل الـtar في رن، وفكّه `tar -xzf` في رن تاني.

## ٥) التأكد

```bash
/workspace/dotnet/dotnet --version     # 10.0.405
```

## ٦) إيه اللي بيتبني على لينكس وإيه لأ

| المشروع | TargetFramework | لينكس |
|---|---|---|
| `AllamErp.Domain` · `Shared` · `Application` · `Infrastructure` | `net10.0` | ✅ |
| `AllamErp.Application.Tests` · `AllamErp.Integration.Tests` | `net10.0` | ✅ |
| `AllamErp.Wpf` | `net10.0-windows` | ✅ **بيترجم** بالفلاج `-p:EnableWindowsTargeting=true` |

### WPF بيترجم على لينكس — بس مش بيشتغل

```bash
/workspace/dotnet/dotnet build src/AllamErp.Wpf/AllamErp.Wpf.csproj -c Release -p:EnableWindowsTargeting=true
# Build succeeded · 0 Error(s)   (اتأكدت عملياً)
```

الفلاج بيفتح الباب للـSDK، **مش بينزّل ويندوز**. يعني:

- ✅ **أخطاء الترجمة بتتلقط محلياً** — قبل الدفع.
- ❌ **السلوك مش بيتأكد**: `AllamErp.Wpf.Tests` (`net10.0-windows`) بيرفض التشغيل:
  `Framework Microsoft.WindowsDesktop.App version 10.0.0 must be installed`.
- ✅ **تستات `net10.0` العادية** (`Application.Tests` · `Integration.Tests`) بتشتغل عادي.

**الصياغة الصح لما تسلّم:** «اتبنى ٠ errors، والتستات محتاجة ران» — مش «التستات عدّت» ولا «التستات مش بتشتغل».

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
