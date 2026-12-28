# مفاتيح الثيم — DESIGN V3 (v4 المعتمد)

> مرجع الأرقام: `docs/DESIGN-V3.md`. الملف ده هو قايمة المفاتيح اللي الشاشات بتستخدمها.

**قاعدة:** ممنوع لون أو مقاس مكتوب بالإيد في أي View. كل حاجة من `Tokens.xaml` / `TokensDark.xaml`.
الوضع الغامق بنفس المفاتيح بالظبط — التبديل بيستبدل الملف كله، فمفتاح ناقص = شاشة بتقع في الوضع الغامق.

الملفات:
- `Theme/Tokens.xaml` — الوضع الفاتح
- `Theme/TokensDark.xaml` — الوضع الغامق (نفس المفاتيح)
- `Theme/Controls.xaml` — ستايلات الكونترولات (زر/حقل/جدول/سايدبار)
- `Theme/Typography.xaml` — ستايلات النصوص المسمّاة
- `Theme/Motion.xaml` / `MotionOff.xaml` — مدد الحركة
- `Theme/ThemeManager.cs` — الاختيار المحفوظ (يتبع النظام افتراضيًا) و`ThemeService` بيبدّل

## الألوان

| المفتاح | فاتح | غامق |
| --- | --- | --- |
| `AppBackgroundColor` | #EFEAE2 | #0D1117 |
| `AppBackgroundEndColor` | #E5E9F0 | #0C1218 |
| `AppBackgroundMidColor` | #EBEBEE | #0A0E14 |
| `BorderSofterColor` | #DDE1E7 | #363F4B |
| `BorderStrongColor` | #CBD2DC | #44505F |
| `BorderSubtleColor` | #E3E6EB | #2A323C |
| `ChartGridColor` | #F1F4F8 | #1F2731 |
| `ChartLine2Color` | #0E9F6E | #3ED598 |
| `ChartLineColor` | #2F5BFF | #7C9BFF |
| `DangerColor` | #D9453D | #FF7A70 |
| `DangerRingColor` | #1CD9453D | #24FF7A70 |
| `DangerSoftColor` | #FBECEB | #2E1D1C |
| `DarkBackgroundColor` | #0B0F15 | #0D1117 |
| `DarkCardColor` | #101E30 | #152034 |
| `DarkCardEndColor` | #0A1524 | #0E1725 |
| `DarkCardGlowColor` | #552F5BFF | #557C9BFF |
| `DarkCardMidColor` | #101E30 | #152034 |
| `DarkCardStartColor` | #16283E | #1F2E45 |
| `FocusBorderColor` | #2F5BFF | #7C9BFF |
| `FocusRingColor` | #262F5BFF | #2E7C9BFF |
| `HeaderRowColor` | #F4F6F9 | #1C232D |
| `HeroGridColor` | #1E2B3D | #243040 |
| `HeroMutedColor` | #A9B6C7 | #9FB0C4 |
| `HeroTextColor` | #FFFFFF | #F3F7FC |
| `InfoColor` | #0E9F6E | #3ED598 |
| `InfoSoftColor` | #E8F5F0 | #172C26 |
| `Ink2Color` | #28323F | #C2CEDD |
| `Ink4Color` | #98A2B0 | #6A7686 |
| `InkColor` | #0B1220 | #EAF0F8 |
| `MintColor` | #0E9F6E | #3ED598 |
| `MutedColor` | #6C7686 | #8B98A8 |
| `NeutralSoftColor` | #EEF1F6 | #1B232E |
| `OverlayColor` | #66000000 | #99000000 |
| `PrimaryColor` | #2F5BFF | #7C9BFF |
| `PrimaryHoverColor` | #1B3FD8 | #3F62F5 |
| `PrimaryLightColor` | #4A76FF | #9DB4FF |
| `PrimarySoft2Color` | #F5F8FF | #1B2433 |
| `PrimarySoftColor` | #EBF0FF | #20293C |
| `PrintPaperColor` | #FFFFFF | #FFFFFF |
| `RowAlternateColor` | #FBFCFE | #151B23 |
| `RowHoverColor` | #F6F9FF | #1E2833 |
| `ShellBackgroundColor` | #F0EDE7 | #11161E |
| `ShellBackgroundEndColor` | #E9EDF3 | #0B0F15 |
| `SidebarActiveBorderColor` | #26FFFFFF | #1A7C9BFF |
| `SidebarActiveColor` | #1D2837 | #1B2438 |
| `SidebarBadgeColor` | #232E3D | #20262F |
| `SidebarColor` | #0E141F | #080B10 |
| `SidebarEndColor` | #0A101A | #05070B |
| `SidebarHoverColor` | #14FFFFFF | #12FFFFFF |
| `SidebarIconColor` | #8C9CAD | #93A2B4 |
| `SidebarStartColor` | #111A27 | #080B10 |
| `SidebarTextColor` | #9FAEBF | #93A2B4 |
| `SuccessColor` | #0E9F6E | #3ED598 |
| `SuccessSoftColor` | #E8F5F0 | #172C26 |
| `Surface2Color` | #F3F6F9 | #1B232E |
| `Surface3Color` | #EEF1F6 | #141A22 |
| `SurfaceColor` | #FFFFFF | #171D26 |
| `TableSelectedColor` | #F5F8FF | #1D2739 |
| `WarningColor` | #C07414 | #F5B94A |
| `WarningSoftColor` | #FAF1E3 | #2E2618 |

## أحبار الورق المطبوع (Print*)

الورقة اللي بتطلع من الطابعة مالهاش وضع غامق، فالمفاتيح دي **نفس القيمة في `Tokens.xaml` و`TokensDark.xaml`**.
أي شاشة أو مستند بيتطبع (كارت تشغيل، ورقة أمر، إيصال) بتاخد أحبارها من هنا مش من ألوان الثيم ومش بلون مكتوب بالإيد.

| المفتاح (لون) | المفتاح (فرشاة) | القيمة | الاستخدام |
| --- | --- | --- | --- |
| `PrintPaperColor` | `PrintPaperBrush` | #FFFFFF | الورقة نفسها |
| `PrintInkColor` | `PrintInkBrush` | #1F1B16 | النص الأساسي على الورق |
| `PrintInkMutedColor` | `PrintInkMutedBrush` | #6B6259 | التسميات والنص الثانوي |
| `PrintInkAccentColor` | `PrintInkAccentBrush` | #0B4A38 | أكسنت الطبعة (أخضر غامق) |
| `PrintInkLineColor` | `PrintInkLineBrush` | #E2DACC | خطوط وأُطر الورقة |
| `PrintInkSoftColor` | `PrintInkSoftBrush` | #FAF6EE | خلفية خفيفة على الورق |

## الفرش

| المفتاح | فاتح | غامق |
| --- | --- | --- |
| `BackgroundBrush` | gradient | gradient |
| `CardBrush` | brush:{StaticResource SurfaceColor} | brush:{StaticResource SurfaceColor} |
| `ChartGridBrush` | brush:{StaticResource ChartGridColor} | brush:{StaticResource ChartGridColor} |
| `ChartLine2Brush` | brush:{StaticResource ChartLine2Color} | brush:{StaticResource ChartLine2Color} |
| `ChartLineBrush` | brush:{StaticResource ChartLineColor} | brush:{StaticResource ChartLineColor} |
| `DangerBrush` | brush:{StaticResource DangerColor} | brush:{StaticResource DangerColor} |
| `DangerRingBrush` | brush:{StaticResource DangerRingColor} | brush:{StaticResource DangerRingColor} |
| `DangerSoftBrush` | brush:{StaticResource DangerSoftColor} | brush:{StaticResource DangerSoftColor} |
| `DarkBackgroundBrush` | brush:{StaticResource DarkBackgroundColor} | brush:{StaticResource DarkBackgroundColor} |
| `DarkCardBrush` | brush:{StaticResource DarkCardColor} | brush:{StaticResource DarkCardColor} |
| `DividerBrush` | brush:{StaticResource BorderSubtleColor} | brush:{StaticResource BorderSubtleColor} |
| `FocusBorderBrush` | brush:{StaticResource FocusBorderColor} | brush:{StaticResource FocusBorderColor} |
| `FocusRingBrush` | brush:{StaticResource FocusRingColor} | brush:{StaticResource FocusRingColor} |
| `HeaderRowBrush` | brush:{StaticResource HeaderRowColor} | brush:{StaticResource HeaderRowColor} |
| `HeroCardBrush` | gradient | gradient |
| `HeroGlowBrush` | gradient | gradient |
| `HeroGridBrush` | brush:{StaticResource HeroGridColor} | brush:{StaticResource HeroGridColor} |
| `HeroMutedBrush` | brush:{StaticResource HeroMutedColor} | brush:{StaticResource HeroMutedColor} |
| `HeroTextBrush` | brush:{StaticResource HeroTextColor} | brush:{StaticResource HeroTextColor} |
| `InfoBrush` | brush:{StaticResource InfoColor} | brush:{StaticResource InfoColor} |
| `InfoSoftBrush` | brush:{StaticResource InfoSoftColor} | brush:{StaticResource InfoSoftColor} |
| `Ink2Brush` | brush:{StaticResource Ink2Color} | brush:{StaticResource Ink2Color} |
| `Ink4Brush` | brush:{StaticResource Ink4Color} | brush:{StaticResource Ink4Color} |
| `InkBrush` | brush:{StaticResource InkColor} | brush:{StaticResource InkColor} |
| `MintBrush` | brush:{StaticResource MintColor} | brush:{StaticResource MintColor} |
| `MutedBrush` | brush:{StaticResource MutedColor} | brush:{StaticResource MutedColor} |
| `NeutralSoftBrush` | brush:{StaticResource NeutralSoftColor} | brush:{StaticResource NeutralSoftColor} |
| `OverlayBrush` | brush:{StaticResource OverlayColor} | brush:{StaticResource OverlayColor} |
| `PrimaryBrush` | brush:{StaticResource PrimaryColor} | brush:{StaticResource PrimaryColor} |
| `PrimaryGradientBrush` | gradient | gradient |
| `PrimaryHoverBrush` | brush:{StaticResource PrimaryHoverColor} | brush:{StaticResource PrimaryHoverColor} |
| `PrimarySoft2Brush` | brush:{StaticResource PrimarySoft2Color} | brush:{StaticResource PrimarySoft2Color} |
| `PrimarySoftBrush` | brush:{StaticResource PrimarySoftColor} | brush:{StaticResource PrimarySoftColor} |
| `PrintPaperBrush` | brush:{StaticResource PrintPaperColor} | brush:{StaticResource PrintPaperColor} |
| `RowAlternateBrush` | brush:{StaticResource RowAlternateColor} | brush:{StaticResource RowAlternateColor} |
| `RowHoverBrush` | brush:{StaticResource RowHoverColor} | brush:{StaticResource RowHoverColor} |
| `SecondaryInkBrush` | brush:{StaticResource MutedColor} | brush:{StaticResource MutedColor} |
| `SectionAccent0Brush` | brush:{StaticResource SectionAccent0} | brush:{StaticResource SectionAccent0} |
| `SectionAccent10Brush` | brush:{StaticResource SectionAccent10} | brush:{StaticResource SectionAccent10} |
| `SectionAccent1Brush` | brush:{StaticResource SectionAccent1} | brush:{StaticResource SectionAccent1} |
| `SectionAccent2Brush` | brush:{StaticResource SectionAccent2} | brush:{StaticResource SectionAccent2} |
| `SectionAccent3Brush` | brush:{StaticResource SectionAccent3} | brush:{StaticResource SectionAccent3} |
| `SectionAccent4Brush` | brush:{StaticResource SectionAccent4} | brush:{StaticResource SectionAccent4} |
| `SectionAccent5Brush` | brush:{StaticResource SectionAccent5} | brush:{StaticResource SectionAccent5} |
| `SectionAccent6Brush` | brush:{StaticResource SectionAccent6} | brush:{StaticResource SectionAccent6} |
| `SectionAccent7Brush` | brush:{StaticResource SectionAccent7} | brush:{StaticResource SectionAccent7} |
| `SectionAccent8Brush` | brush:{StaticResource SectionAccent8} | brush:{StaticResource SectionAccent8} |
| `SectionAccent9Brush` | brush:{StaticResource SectionAccent9} | brush:{StaticResource SectionAccent9} |
| `ShellBackgroundBrush` | gradient | gradient |
| `SidebarActiveBarBrush` | brush:{StaticResource PrimaryColor} | brush:{StaticResource PrimaryColor} |
| `SidebarActiveBorderBrush` | brush:{StaticResource SidebarActiveBorderColor} | brush:{StaticResource SidebarActiveBorderColor} |
| `SidebarActiveBrush` | brush:{StaticResource SidebarActiveColor} | brush:{StaticResource SidebarActiveColor} |
| `SidebarBadgeBrush` | brush:{StaticResource SidebarBadgeColor} | brush:{StaticResource SidebarBadgeColor} |
| `SidebarBrush` | brush:{StaticResource SidebarColor} | brush:{StaticResource SidebarColor} |
| `SidebarGradientBrush` | gradient | gradient |
| `SidebarHoverBrush` | brush:{StaticResource SidebarHoverColor} | brush:{StaticResource SidebarHoverColor} |
| `SidebarIconBrush` | brush:{StaticResource SidebarIconColor} | brush:{StaticResource SidebarIconColor} |
| `SidebarTextBrush` | brush:{StaticResource SidebarTextColor} | brush:{StaticResource SidebarTextColor} |
| `SuccessBrush` | brush:{StaticResource SuccessColor} | brush:{StaticResource SuccessColor} |
| `SuccessSoftBrush` | brush:{StaticResource SuccessSoftColor} | brush:{StaticResource SuccessSoftColor} |
| `Surface2Brush` | brush:{StaticResource Surface2Color} | brush:{StaticResource Surface2Color} |
| `Surface3Brush` | brush:{StaticResource Surface3Color} | brush:{StaticResource Surface3Color} |
| `SurfaceBrush` | brush:{StaticResource SurfaceColor} | brush:{StaticResource SurfaceColor} |
| `TableSelectedBrush` | brush:{StaticResource TableSelectedColor} | brush:{StaticResource TableSelectedColor} |
| `TransparentBrush` | brush:Transparent | brush:Transparent |
| `WarningBrush` | brush:{StaticResource WarningColor} | brush:{StaticResource WarningColor} |
| `WarningSoftBrush` | brush:{StaticResource WarningSoftColor} | brush:{StaticResource WarningSoftColor} |
| `WhiteBrush` | brush:#FFFFFF | brush:#FFFFFF |

## الخطوط

| المفتاح | فاتح | غامق |
| --- | --- | --- |
| `AppFont` | /AllamErp;component/Assets/Fonts/#Alexandria | /AllamErp;component/Assets/Fonts/#Alexandria |
| `IconFont` | Segoe MDL2 Assets | Segoe MDL2 Assets |
| `NumFont` | /AllamErp;component/Assets/Fonts/#Inter | /AllamErp;component/Assets/Fonts/#Inter |

## سلّم الخطوط

| المفتاح | فاتح | غامق |
| --- | --- | --- |
| `AvatarSize` | 36 | 36 |
| `BodySize` | 12.5 | 12.5 |
| `CaptionSize` | 10.5 | 10.5 |
| `CardNumberSize` | 15 | 15 |
| `CardTitleSize` | 13 | 13 |
| `ColumnHeaderSize` | 11 | 11 |
| `FontBase` | 12.5 | 12.5 |
| `FontBody` | 12.5 | 12.5 |
| `FontDisplay` | 44 | 44 |
| `FontH1` | 30 | 30 |
| `FontH2` | 22 | 22 |
| `FontInvoiceTotal` | 36 | 36 |
| `FontKpi` | 34 | 34 |
| `FontLabel` | 11 | 11 |
| `FontLg` | 14 | 14 |
| `FontMd` | 12.5 | 12.5 |
| `FontMicro` | 10 | 10 |
| `FontNavGroup` | 9.5 | 9.5 |
| `FontNavItem` | 13 | 13 |
| `FontPageTitle` | 34 | 34 |
| `FontSection` | 15 | 15 |
| `FontSmall` | 11 | 11 |
| `FontXl` | 24 | 24 |
| `FontXs` | 10.5 | 10.5 |
| `IconBoxSize` | 36 | 36 |
| `IconSize` | 16 | 16 |
| `LineHeightBody` | 21 | 21 |
| `LineHeightCaption` | 15 | 15 |
| `LineHeightCardTitle` | 20 | 20 |
| `LineHeightDisplay` | 44 | 44 |
| `LineHeightHeading` | 40 | 40 |
| `LineHeightKpi` | 34 | 34 |
| `LineHeightLabel` | 16 | 16 |
| `LineHeightNavGroup` | 14 | 14 |
| `ScreenTitleSize` | 34 | 34 |

## المسافات

| المفتاح | فاتح | غامق |
| --- | --- | --- |
| `CardBodyPadding` | 12,20,20,20 | 12,20,20,20 |
| `CardGap` | 0,0,16,0 | 0,0,16,0 |
| `CardHeaderPadding` | 16,20,0,0 | 16,20,0,0 |
| `CardPadding` | 20 | 20 |
| `FieldPadding` | 12,0 | 12,0 |
| `HeroCardPadding` | 22 | 22 |
| `PagePadding` | 24 | 24 |
| `Space10` | 10 | 10 |
| `Space12` | 12 | 12 |
| `Space14` | 14 | 14 |
| `Space16` | 16 | 16 |
| `Space20` | 20 | 20 |
| `Space22` | 22 | 22 |
| `Space24` | 24 | 24 |
| `Space32` | 32 | 32 |
| `Space4` | 4 | 4 |
| `Space8` | 8 | 8 |
| `StackGap` | 0,0,0,16 | 0,0,0,16 |
| `ToolbarPadding` | 14,0 | 14,0 |

## أنصاف الأقطار

| المفتاح | فاتح | غامق |
| --- | --- | --- |
| `CardRadius` | 18 | 18 |
| `ControlRadius` | 11 | 11 |
| `InnerRadius` | 12 | 12 |
| `MarkRadius` | 10 | 10 |
| `PillRadius` | 999 | 999 |
| `SmallRadius` | 9 | 9 |
| `ToolbarRadius` | 16 | 16 |
| `WindowRadius` | 16 | 16 |

## المقاسات

| المفتاح | فاتح | غامق |
| --- | --- | --- |
| `AlertBarHeight` | 56 | 56 |
| `AvatarSizeSmall` | 30 | 30 |
| `AvatarSizeTiny` | 26 | 26 |
| `BorderBrushSoft` | brush:{StaticResource BorderSubtleColor} | brush:{StaticResource BorderSubtleColor} |
| `BorderBrushSofter` | brush:{StaticResource BorderSofterColor} | brush:{StaticResource BorderSofterColor} |
| `BorderBrushStrong` | brush:{StaticResource BorderStrongColor} | brush:{StaticResource BorderStrongColor} |
| `ButtonHeight` | 40 | 40 |
| `ButtonHeightSmall` | 30 | 30 |
| `CardShadow` | shadow:{StaticResource InkColor}, 0.13, 24, 6 | shadow:#000000, 0.75, 30, 16 |
| `CardShadowFar` | shadow:{StaticResource InkColor}, 0.24, 64, 32 | shadow:#000000, 0.85, 70, 36 |
| `CardShadowHover` | shadow:{StaticResource InkColor}, 0.18, 30, 10 | shadow:#000000, 0.80, 36, 20 |
| `CardShadowNear` | shadow:{StaticResource InkColor}, 0.05, 2, 1 | shadow:#000000, 0.45, 2, 1 |
| `ChartHeight` | 150 | 150 |
| `ChromeHeight` | 36 | 36 |
| `ControlHeight` | 42 | 42 |
| `HeaderHeight` | 64 | 64 |
| `HeroCardShadow` | shadow:{StaticResource InkColor}, 0.50, 40, 18 | shadow:#000000, 0.90, 60, 24 |
| `IconSizeField` | 15 | 15 |
| `IconSizeNav` | 18 | 18 |
| `KpiRowHeight` | 168 | 168 |
| `NavItemHeight` | 40 | 40 |
| `NavRailHeight` | 18 | 18 |
| `NavRailWidth` | 3 | 3 |
| `PopoverShadow` | shadow:{StaticResource InkColor}, 0.22, 40, 14 | shadow:#000000, 0.85, 44, 18 |
| `PrimaryButtonShadow` | shadow:{StaticResource PrimaryHoverColor}, 0.35, 16, 6 | shadow:#7C9BFF, 0.55, 20, 6 |
| `RaisedShadow` | shadow:{StaticResource InkColor}, 0.26, 28, 12 | shadow:#000000, 0.85, 44, 20 |
| `RowHeight` | 44 | 44 |
| `SearchBoxHeight` | 36 | 36 |
| `SearchBoxWidth` | 252 | 252 |
| `SectionAccent0` | #2F5BFF | #7C9BFF |
| `SectionAccent1` | #4A76FF | #8FA8FF |
| `SectionAccent10` | #0B1220 | #C2CEDD |
| `SectionAccent2` | #1B3FD8 | #5A7CFF |
| `SectionAccent3` | #0E9F6E | #3ED598 |
| `SectionAccent4` | #12A594 | #2ED3BC |
| `SectionAccent5` | #6E56CF | #9E8BFF |
| `SectionAccent6` | #C07414 | #F5B94A |
| `SectionAccent7` | #D9453D | #FF7A70 |
| `SectionAccent8` | #2C7BE5 | #6FA8FF |
| `SectionAccent9` | #7A5AF8 | #A88BFF |
| `SidebarPanelWidth` | 372 | 372 |
| `SidebarWidth` | 248 | 248 |
| `SparkHeight` | 52 | 52 |
| `SparkWidth` | 64 | 64 |
| `TableHeaderHeight` | 36 | 36 |
| `ToolbarHeight` | 64 | 64 |


## ستايلات النصوص (Typography.xaml)

| الستايل | الحجم/الوزن | الاستخدام |
| --- | --- | --- |
| `PageTitle` | 34/800 Alexandria | عنوان الشاشة («أهلاً محمد»، «فاتورة بيع جديدة») |
| `Display` | 44/700 Inter جدولي | رقم البطل في الكارت الداكن |
| `InvoiceTotal` | 36/700 Inter جدولي | إجمالي الفاتورة |
| `KpiNumber` | 34/700 Inter جدولي | رقم كارت KPI |
| `KpiLabel` | 11/500 | تسمية كارت KPI |
| `Meta` | 15/600 Inter جدولي | أرقام الميتا جوه الكارت |
| `Label` | 11/600 | تسمية حقل/عمود |
| `CardTitle` | 13/600 | عنوان كارت |
| `CardDescription` | 10.5/400 | وصف تحت عنوان الكارت |
| `Body` | 12.5/400 | نص عادي |
| `Caption` | 10.5/400 | سطر ثانوي |
| `Hint` | 10/400 خافت | تلميح |
| `ChipText` | 10/600 | نص pill/شيب |
| `TableCell` / `TableCellStrong` | 12.5/400 · 12.5/600 | خلايا الجداول |
| `MoneyText` | 12.5/500 Inter جدولي | مبلغ/تاريخ في جدول |
| `NumericCell` / `ColumnHeader` / `SectionTitle` / `ScreenTitle` / `PillText` | (من Controls.xaml) | القديمة، محدّثة على السلّم الجديد |
| `NavGroupTitle` / `NavItemText` | 9.5/600 · 13/400 | السايدبار |
| `HeroValue` | 44/700 أبيض | رقم فوق الكارت الداكن |

## ملاحظات تنفيذ

1. **الأرقام:** `NumFont` = Inter. أي TextBlock رقمي لازم `Typography.NumeralAlignment="Tabular"` (كل الستايلات الجاهزة فيها ده).
2. **تباعد الحروف (letter-spacing) مش موجود في WPF** — التباعد السالب في المواصفات اتحوّل لتقليل الحجم بدرجة واحدة في الأرقام الكبيرة. مفيش بديل مباشر.
3. **الظلال:** WPF مالوش box-shadow متعدد الطبقات. المتاح: `CardShadowNear` + `CardShadow` + `CardShadowFar` (ثلاث طبقات) + `PopoverShadow` + `PrimaryButtonShadow` + `HeroCardShadow` + `CardShadowHover` + `RaisedShadow`. الستايل `Card` بيستخدم `CardShadow` لوحده؛ اللي عايز عمق أكتر بيركّب `CardShadowNear` على Border جوه.
4. **الظل الداخلي (inset)** مش مدعوم في WPF — الحقل بياخد حد 1px + هالة تركيز بدل inset shadow.
5. **التبديل:** `ThemeManager.Initialize()` عند البدء، `ThemeManager.SetDark(bool)` / `SetPreference(...)` بيحفظوا الاختيار في `%LocalAppData%\AllamERP\theme.json`. `ThemeService.Apply(bool)` القديمة لسه شغالة وبتوجّه للمدير.
6. **خلفية النافذة** بقت تدرّج: `BackgroundBrush` (فاتح) و`SidebarGradientBrush` للسايدبار، و`HeroCardBrush` + `HeroGlowBrush` للكارت الداكن.
7. **معاينة الطباعة** بتفضل بيضا في الوضعين: استخدم `PrintPaperBrush` مش `CardBrush`.
