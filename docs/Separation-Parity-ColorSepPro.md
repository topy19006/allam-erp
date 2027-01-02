# جرد قسم فصل الألوان مقابل Color Sep Pro 1.0.6 — ٦٠ بند

**الفرع:** `fix/separation-merge-truth` (على `main` = `121e82e`)
**آخر تحديث:** ٢ يناير ٢٠٢٧ — بعد إصلاح الدمج/اللون/الطباعة لكل بلاطة/التأكيدات.
**المرجع:** `color-sep-pro-inventory-clean.md` (جرد الستين بند الأصلي + المواصفة التفصيلية).
**التحقق:** كل بند هنا بدليله من الكود على `main`؛ اللي لسه ماتحققش مكتوب صريح.

## الأرقام: الاختبارات

| القياس | النتيجة |
|---|---|
| `tests/Allam.Separation.Tests` قبل الفرع | ١٥٠ تست · ١٥٠ ناجح |
| بعد الفرع (٦ اختبارات دمج جديدة) | **١٥٦ تست · ١٥٦ ناجح** (٤١ ثانية، .NET 10.0.405) |
| كومبايل الـWPF | **٠ أخطاء** بـ`-p:EnableWindowsTargeting=true` على لينكس |
| اختبارات ذهبية | `tools/Allam.Separation.Golden`: ١٢ تصميم × **٤ عمليات** = ١١٣ فيلم ببصمة hash — **مش جوه الـ١٥٦**. ⚠️ البصمة لازم تتولّد على ويندوز (فروق منصة في فك JPEG والأرقام العائمة) |
| أوامر فحص | `trap · color · underbase · halftone · fragment · layers · pantone · measure · speed · update · size · svg` |

## الجدول

| # | البند | الحالة | الدليل / الفرق |
|---|---|---|---|
| 1 | شاشة دخول بكود OTP | ⚠️ مختلف بقرار محمد | الترخيص بكود محلي، مش OTP — قرار متسجل |
| 2 | ملفات أخيرة | ✅ | `SeparationSettings.RecentFiles` + قائمة «ملفات أخيرة» في شريط القوائم (٨ ملفات) |
| 3 | اختيار العملية بكروت + بيانات الملف | ✅ | `Processes` ٤ عمليات في `UniformGrid Columns=2` + `FileInfoLine` |
| 4 | مساحة Spot | ✅ | كانفس + رافعة ٢٢٤ + شريط أفلام + فوتر |
| 5 | مساحة CMYK | ⚠️ انحراف معتمد | GCR بدون ICC (قرار محمد: مفيش بروفايل غير مرخّص) |
| 6 | مساحة Monotone | ✅ | `ProcessSeparator.Monotone` |
| 7 | مساحة Vector | ✅ | `SvgVectorReader` + `VectorPreflight` + `SvgRasterizer` + سلايدر تنظيف |
| 8 | شريط الكانفس: زوم + خلفية + مساطر | ✅ | `ZoomOptions` · `Backgrounds` · `ShowRulers` · `ImageSizeModes` |
| 9 | View Spot / View Ink | ✅ | `ViewInk` + `ToggleViewInkCommand` + `MaskPath` |
| 10 | Proof على لون القميص | ✅ | `ProofImagePath` + `ToggleProofCommand` + `ShowProof` |
| 11 | شريط أفلام أفقي | ✅ | `ListBox` أفقي (`StackPanel Orientation=Horizontal` + سكرول أفقي) |
| 12 | زر طباعة لكل بلاطة | 🔧 **اتصلح** | الزر على البلاطة كان بينادي طباعة الكل؛ بقى `PrintTileCommand` بيطبع فيلم البلاطة نفسها |
| 13 | شارة الدمج `(+N)` وفك الدمج | 🔧 **اتصلح** | كان: الدمج بيعدّل الكوفرج في الذاكرة والفيلم مايتعادش رسمه. بقى: `LayerMerger` + إعادة رسم فيلم + تراجع حقيقي |
| 14 | كليك يمين: Print / PDF / TIFF | ✅ | `ContextMenu` على الكانفس فيه الأربعة |
| 15 | فوتر Cancel/Apply/Generate | ✅ | `_applied` snapshot + `RevertCommand` + `ApplyCommand` |
| 16 | لوحة الألوان (٣ تابات + ٢٦px + Add New) | ✅ | `PaletteTabs` سبوت/مخصص/قياسي، سويتش ٢٦×٢٦، `BeginAddColor` |
| 17 | Gray Layer | ✅ | `IncludeGray` → `Spot.IncludeGray` |
| 18 | Black Layer + حد + قوة | ✅ | `BlackLayer` · `BlackThreshold` · `BlackStrength` |
| 19 | Solid Underbase | ✅ | `SolidUnderbase` → `Underbase.Solid` |
| 20 | Angle + LPI في الرافعة | ✅ | `ChannelAngle` (زاوية القناة المختارة) + `Lpi` + `AnglePresetOptions` |
| 21 | Choke (pt) | ✅ | `ChokeMm` + `ChokePt` (مم ونقط في نفس المكان) |
| 22 | الورق A4/A3/A3+/Custom + وحدة | ✅ | `Papers` + `IsCustomPaper` + `Units` (مم/سم/بوصة) |
| 23 | علامة التسجيل في الرافعة | ✅ | زر `MarkerLabel` بيفتح حوار العلامات |
| 24 | حوار العلامات: مكتبة + رفع + معاينة | ✅ | `RegistrationMarkersWindow` + `MarkerLibrary` |
| 25 | CMY Only + Max Ink | ✅ | `CmyOnly` + `MaxInk` → `Cmyk.CmyOnly` / `MaxTotalInkPercent` |
| 26 | Monotone حبر واحد | ✅ | قناة واحدة |
| 27 | موجب/سالب للمونوتون | ✅ | `ProcessSeparator` ٦٠٩–٦٤٠: بيطلّع الاتنين مع بعض |
| 28 | Cleanup slider للفيكتور | ✅ | `CleanupTolerance` → `VectorCleanup.Merge` |
| 29 | Settings لإعدادات الفصل | ✅ | `SeparationPreferencesWindow` |
| 30 | Preferences: وحدة + حجم UI | ✅ | `Units` + `UiFontSize` |
| 31 | حوار طباعة الفيلم | ✅ | `FilmPrintWindow` (طابور ويندوز) |
| 32 | لون مخصص | ✅ | `BeginAddColor` / `SaveColorCommand` |
| 33 | مقاس الصورة Fit/Default/Native/Center | ✅ | `ImageSizeModes` + `SetImageSizeCommand` |
| 34 | About + تحديث إجباري | ✅ | `AboutSeparationWindow` + `SeparationUpdate` |
| 35 | مودال تقدّم + إلغاء | ✅ | `IsBusy` + `ProgressText` + `CancelGenerateCommand` (`CancellationTokenSource`) |
| 36 | تأكيدات مدمّرة + توستات | 🔧 **اتصلح** | «امسح الملفات الأخيرة» كان بيمسح ويحفظ فورًا من غير تأكيد، و«إرجاع الافتراضي» من غير تأكيد، وقائمة الحديثة مكانت بتتجدّد بعد الحفظ |
| 37 | شريط قوائم + اختصارات | ✅ | ملف/عرض/أدوات/مساعدة + `Ctrl+Z/G/P/E` |
| 38 | شاشة استرداد | ✅ | `SeparationRecovery` + `SeparationRecoveryViewModel` |
| 39 | محرك Spot | ✅ | `SpotSeparator.Separate` |
| 40 | دمج الطبقات (محرك) | 🔧 **اتصلح** | كان في الـViewModel بس ومابيلمسش الفيلم؛ بقى `Allam.Separation.LayerMerger` بـ٦ اختبارات |
| 41 | تبديل لون طبقة | 🔧 **اتصلح** | كان بيغيّر الاسم على القناة والفيلم بيشيل الاسم القديم؛ بقى بيعيد رسم الفيلم |
| 42 | توليد بروف من الطبقات | ✅ | `ProofImagePath` بيتولد بعد الفصل |
| 43 | محرك CMYK | ⚠️ انحراف معتمد | GCR بدون ICC |
| 44 | محرك Monotone | ✅ | — |
| 45 | محرك Vector | ✅ | رسم على شبكة الفيلم + preflight + تنظيف |
| 46 | مكتبة العلامات | ✅ | `MarkerLibrary` (٦ علامات + `none`) |
| 47 | تصدير PDF/TIFF | ✅ | `ExportForPrintCommand` PDF/PNG/TIFF + `FilmPdfWriter` / `FilmTiffWriter` |
| 48 | طباعة الأفلام | ✅ | `FilmPrintWindow` + `FilmPrintService` |
| 49 | صور مصغّرة/ملفات حديثة | ⚠️ جزئي | الملفات الحديثة ✅؛ الصور المصغّرة محتاج أتحقق |
| 50 | ترخيص/تجربة/بوابات خطة | ⚠️ مختلف بقرار محمد | ترخيص بكود؛ بوابات الخطة مش مطلوبة |
| 51 | إلغاء معالجة جارية | ✅ | `_cts` + `ThrowIfCancellationRequested` بين الألواح وجوه الكتابة |
| 52 | مخطط الإعدادات بنفس المفاتيح | ✅ | `SeparationSettings`: LPI ٤٥ · ورق `a4` · مخصص 329×483 · وحدة `mm` · علامة 0.25″ · إزاحة 0.25″ |
| 53 | تعارض الافتراضي (a4/a3plus) | ✅ مطابق للثابت | `PrintSize = "a4"` — قيمة واحدة، والقرار لسه في «محتاج تأكيد» |
| 54 | دقة الفيلم 720 | ✅ مطابق | `Dpi = 720` في الإعدادات والشاشة (اللي في الجرد القديم ٦٠٠ بقى قديم) |
| 55 | منع الألواح الفاضية | ✅ أفضل منهم | أي حبر < ٠٫٥٪ بيتشال + سطر في اللوج |
| 56 | العلامات وقت المعالجة | ✅ | `FilmRows`/`FilmLayout` بترسم العلامات جوه التوليد |
| 57 | اسم الطبقة + كود الحبر على الفيلم | ✅ | `FilmRenderer.DrawLabel` + `FilmTextRenderer` |
| 58 | ست مواضع علامات | ✅ | `FilmLayout` ٣ فوق و٣ تحت على المحور |
| 59 | قلب الفيلم للتعريض | ✅ | `Film.MirrorForExposure = true` |
| 60 | Undo | 🔧 **اتصلح للدمج/اللون** | `PushUndo` بيمسك الحالة؛ الدمج بقى بيرجّع اللوحتين الأصليتين بقناعهما |

## الفروق المؤكدة اللي لسه مفتوحة (مرتبة بالأثر)

1. **بند ١٢ — طباعة لكل بلاطة.** البرنامج المرجعي بيسمح للفني يطبع لوح واحد أو مجموعة مختارة من غير ما يسيب المساحة. عندنا «طباعة الأفلام» بتطبع الكل. **أثر:** فيلم زيادة على ورق/ريك كل مرة.
2. **بند ٣٦ — تأكيدات مدمّرة.** محتاج تحقق: حذف لون/مسح أفلام/إرجاع إعدادات.
3. **بند ٤٩ — صور مصغّرة للملفات الحديثة.**
4. **تغطية الـgolden للمحركات الأربعة** — لسه محتاج أتأكد إن الـ١٢ تصميم بيغطوا CMYK ومونوتون وفيكتور مش السبوت بس.

## مسارات لسه مش مغطاة باختبار

- الشاشة نفسها (الـViewModel): اختيار الطباعة، المسح، التفضيلات — ليها كومبايل بس مفيش تست.
- استيراد PSD/PDF بملفات محمد الحقيقية.
- الشوك والزوايا لكل قناة على حدة جوه الـgolden.

## محتاج تأكيد من محمد

1. **مقاس الورق الافتراضي:** إحنا على `a4` (زي ثابت البرنامج). الجرد بيقول حالتهم العملية `a3plus`. أي واحد؟
2. **الشوك:** إحنا بالمليمتر + خانة بالنقط. البرنامج بيشتغل بـ`Choke (pt)` بس. نسيب الاتنين؟
3. **طباعة لكل بلاطة:** تتضاف كزر على البلاطة (زي المرجع) ولا «اطبع المختار» في الحوار يكفي؟
