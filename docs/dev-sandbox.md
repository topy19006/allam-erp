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
| `AllamErp.Wpf` | `net10.0-windows` | ❌ (WPF محتاج ويندوز) |

يعني منطق الأعمال كله بيتحقق منه محلياً؛ أي تغيير في `AllamErp.Wpf` بيتحقق منه CI على ويندوز.

## ٧) الوصفة السريعة

```bash
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

# كومبايل سريع (~٢٥ ثانية بعد أول restore)
/workspace/dotnet/dotnet build src/AllamErp.Application/AllamErp.Application.csproj -c Release --no-restore

# اختبارات مستهدفة (بعد ما المشروع يبقى مبني)
/workspace/dotnet/dotnet test tests/AllamErp.Application.Tests/AllamErp.Application.Tests.csproj \
  -c Release --no-build --filter "FullyQualifiedName~CustomerCustodyTests"
```

`--no-restore` و`--no-build` مش تجميل: `restore` و`build` من الصفر على القرص ده بيعدّوا المهلة.

## ٨) مطبّات

- **القرص بطيء.** `du -sh /workspace/dotnet` لوحده عدّى ٣٠ ثانية، و`git status` على مستودع
  فيه لقطات بيقع في المهلة. قسّم الشغل على رنات، وامنع `git add` على مسارات محددة بدل `-A`.
- **`restore` محتاج شبكة.** أول build بيعمل restore من NuGet — لو الشبكة قطعت، أعد.
- **مفيش `pip`/`node` في صندوق الأدوات** — سكربتات بايثون/نود تشتغل في صندوق الـworkspace.
- **الاختبارات بتقيس سلوك مش نص.** لما تغيّر رسالة أو حالة، اختبر الدالة نفسها مش الـstring في الشاشة.
