# الوضع الفاتح أغمق ٦ درجات — بالِت V3.1 (معاينة ٢٩ ديسمبر ٢٠٢٦)

> ده ملف **معاينة**. القيم هنا هي اللي في `src/AllamErp.Wpf/Theme/Tokens.xaml` على الفرع
> `design/light-palette-v6` بس. `main` لسه على البالِت القديم لحد ما محمد يوافق.

## القاعدة

**الدرجة = وحدتين في L\* (CIE Lab).** ست درجات = **١٢ وحدة L\*** على الخلفية.

- الخلفية: `#EFEAE2` (L\* 92.9) → `#D3C9B8` (L\* 81.3).
- كل سطح وحد وحدود ونص وأكسنت اتحرّك معاها في نفس الاتجاه، بمقدار أقل كل ما قرب من الأبيض،
  عشان الهرمية تفضل: خلفية أغمق ← كارت أفتح ← حقل أفتح.
- اللي **مش** اتغيّر: السايدبار الغامق، الكارت البطل الغامق، وأحبار الورق المطبوع (`Print*`) —
  دول أصلاً غامقين والورقة اللي بتطلع من الطابعة مالهاش وضع فاتح.

## المفاتيح اللي اتغيّرت (41 مفتاح)

| المفتاح | قبل | بعد | ΔL\* |
| --- | --- | --- | --- |
| `AppBackgroundColor` | #EFEAE2 | #D3C9B8 | -11.5 |
| `ShellBackgroundColor` | #F0EDE7 | #D6CEC0 | -10.8 |
| `MutedColor` | #6C7686 | #625A4C | -10.7 |
| `PrimaryColor` | #2F5BFF | #2043CC | -10.7 |
| `ChartLineColor` | #2F5BFF | #2043CC | -10.7 |
| `FocusBorderColor` | #2F5BFF | #2043CC | -10.7 |
| `Ink4Color` | #98A2B0 | #8E8474 | -10.7 |
| `AppBackgroundMidColor` | #EBEBEE | #CFCEC9 | -10.4 |
| `ShellBackgroundEndColor` | #E9EDF3 | #CBD0D6 | -10.3 |
| `BorderStrongColor` | #CBD2DC | #BFB4A0 | -10.2 |
| `AppBackgroundEndColor` | #E5E9F0 | #C8CDD4 | -10.0 |
| `PrimaryHoverColor` | #1B3FD8 | #16309B | -9.8 |
| `PrimaryLightColor` | #4A76FF | #3A5AEB | -9.1 |
| `WarningColor` | #C07414 | #A6600C | -8.2 |
| `InfoColor` | #0E9F6E | #0A8A5E | -7.3 |
| `SuccessColor` | #0E9F6E | #0A8A5E | -7.3 |
| `ChartLine2Color` | #0E9F6E | #0A8A5E | -7.3 |
| `MintColor` | #0E9F6E | #0A8A5E | -7.3 |
| `DangerRingColor` | #1CD9453D | #1CC43C33 | -6.7 |
| `FocusRingColor` | #262F5BFF | #262043CC | -6.1 |
| `BorderSofterColor` | #DDE1E7 | #D9D0BF | -5.6 |
| `DangerColor` | #D9453D | #C43C33 | -5.2 |
| `ChartGridColor` | #F1F4F8 | #EDE5D7 | -4.9 |
| `DarkCardGlowColor` | #552F5BFF | #552043CC | -4.5 |
| `BorderSubtleColor` | #E3E6EB | #E1D9CA | -4.3 |
| `Surface3Color` | #EEF1F6 | #EDE7DA | -3.3 |
| `NeutralSoftColor` | #EEF1F6 | #EDE7DA | -3.3 |
| `InkColor` | #0B1220 | #1B1712 | +2.5 |
| `HeaderRowColor` | #F4F6F9 | #F4EFE4 | -2.3 |
| `Ink2Color` | #28323F | #332C23 | -1.9 |
| `TableSelectedColor` | #F5F8FF | #EFF3FD | -1.7 |
| `RowHoverColor` | #F6F9FF | #FAF4E8 | -1.5 |
| `Surface2Color` | #F3F6F9 | #F6F1E7 | -1.5 |
| `WarningSoftColor` | #FAF1E3 | #F7EDDC | -1.4 |
| `PrimarySoftColor` | #EBF0FF | #E7ECFC | -1.4 |
| `InfoSoftColor` | #E8F5F0 | #E3F2EA | -1.3 |
| `SuccessSoftColor` | #E8F5F0 | #E3F2EA | -1.3 |
| `DangerSoftColor` | #FBECEB | #F9E9E6 | -1.0 |
| `PrimarySoft2Color` | #F5F8FF | #F2F5FE | -1.0 |
| `SurfaceColor` | #FFFFFF | #FFFDF8 | -0.7 |
| `RowAlternateColor` | #FBFCFE | #FDFAF3 | -0.6 |

## ليه اتغيّر أكتر من الخلفية

- **الأسطح**: البالِت القديم كان رمل دافي (`#EFEAE2`) وفوقه أسطح رمادية مزرقة (`#F3F6F9`، `#EEF1F6`).
  الاتنين ماكانوش من عيلة واحدة. الجديد كل الأسطح دافية، فالخلفية والكارت والحقل بقوا سلسلة واحدة.
- **الحدود**: على خلفية أغمق، حد فاتح بيختفي. العمود الفقري للحدود (`BorderStrong`) نزل ١٠ وحدات L\*.
- **النص**: الحبر بقى دافي (`#1B1712`) بدل الأزرق الغامق، والـ`Muted` نزل من L\* 49.3 لـ38.6
  عشان يفضل مقروء على السطح الرملي الأغمق.
- **الأكسنت**: الكوبالت نزل من `#2F5BFF` لـ`#2043CC` — أعمق وأهدى، وتباينه على الخلفية الجديدة أحسن.
- **الدلالية**: الأخضر/الأصفر/الأحمر اتغمّقوا شوية عشان يفضلوا مقروءين على السطح الأغمق.

## التباين (WCAG)

| الزوج | قبل | بعد |
| --- | --- | --- |
| الحبر على الكارت | 18.72 | 17.54 |
| الحبر على الخلفية | 15.64 | 10.88 |
| `Muted` على الكارت | 4.59 | 6.69 |
| `Muted` على الخلفية | 3.83 | 4.15 |
| `Primary` على الكارت | 5.17 | 7.55 |
| `Primary` على الخلفية | 4.32 | 4.68 |
| أبيض على `Primary` | 5.17 | 7.67 |
| `Danger` على الكارت | 4.31 | 5.11 |
| `Warning` على الكارت | 3.65 | 4.80 |
| `Success` على الكارت | 3.39 | 4.29 |
| الكارت مقابل الخلفية (الهرمية) | 1.20 | 1.61 |

## اللقطات

`docs/preview/light-palette/before/` و `docs/preview/light-palette/after/` — ١٩٢٠×١٠٨٠،
من `key-shots` (نفس الأداة، نفس الـrunner، فرق الـtokens بس).
