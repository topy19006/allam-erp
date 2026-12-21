# الجلسة الجاية — من أين نكمل

## شغّال ومؤكد

- `main` أخضر: البناء + ٨٣ اختبار (ci run 50752313102).
- `Theme/Tokens.xaml` (ألوان وأحجام مقيسة من v2)، `Theme/Controls.xaml`، `Theme/Motion.xaml`.
- الداشبورد v2 (٤ كروت KPI + sparkline، شارت area بخط منحنى وتدرّج وtooltip، جدول أوامر ٦ أعمدة بعمود أمر وصف إجمالي، حالة فاضية، skeleton).
- الشل RTL: قائمة يمين ٧ عناصر بأيقونات، عنصر نشط بخلفية وشريط ٣px، كارت «قاعدة البيانات متصلة»، هيدر فيه بحث و«+ جديد» والمستخدم.
- الحركة: انتقال الشاشات، hover على القائمة/الكروت/الصفوف، pill scale، stagger، تصغير القائمة، توست.
- أداة الرندر: تعمل، تنتج ٢٨٨٠×١٨٠٠ بالظبط عبر `HwndSource` بعيد بمقاس 1440×900 (assert على الأبعاد).

## واقف — العيبان المتبقيان في الرندر

1. **الـlayout معكوس** في الصورة الناتجة (القائمة على الشمال، البحث على اليمين) لأن الرسم اليدوي بياخد mirror الـRTL من غير تعويض مسار الشاشة.
2. **جسم الشاشة فاضي**: بعد نقل المحتوى من النافذة إلى `HwndSource`، الـ`ContentControl` مابيعرضش الـ`DashboardView`. لازم نتأكد إن `CurrentView` مش null (سطر اللوج `current view:` اتضاف) وإن الـ`Loaded` بيوصل للـ`DashboardView`.

## الطريقة المطلوبة (خطة أ) — PrintWindow

`PrintWindow` مع `PW_RENDERFULLCONTENT` بيرسم النافذة بمسار WPF الحقيقي، فالـRTL والـmirror والأنيميشن كلهم صح، والمحتوى بيتصوّر كامل حتى لو النافذة بره الشاشة.

1. `window.Width=1440; window.Height=900; window.Left=-2000; window.Top=-2000;`
2. `window.Show()` ثم انتظار `Loaded` + `Task.Delay(800)` للأنيميشن.
3. `PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT)` عبر GDI (`GetWindowDC`/`CreateCompatibleDC`/`CreateCompatibleBitmap`/`GetDIBits`) — من غير أي NuGet جديد — ثم `BitmapSource.Create` + `PngBitmapEncoder`.
4. تحقق: `1440×900` **و** نسبة البكسلات غير الخلفية > ٥٪ وإلا استثناء «blank render».
5. لو طلعت سودا: خطة ب = `CopyFromScreen` على 1024×768 ومقارنة مع v2 مصغّرة لنفس المقاس.

## بعد الرندر

- مقارنة جنب لجنب (v2 يمين، شاشتنا شمال) + خطوط حمرا على كل فرق، تتكرر لحد ما تبقى فاضية.
- فيديو ~١٠ ثواني من الـ40 فريم (`frames/`) بـffmpeg.
- الوضع الليلي (v2-05) كمفتاح في نفس الـtheme (`TokensDark.xaml` + تبديل الـmerged dictionary).
- باقي الشاشات بعد موافقة محمد على الداشبورد.

## قرارات اتاخدت

- المقاس المعتمد: 1440×900 منطقي (٢٨٨٠×١٨٠٠ عند 2x).
- القيم كلها من `docs/DESIGN-v2.md` المقيسة بالبكسل؛ ممنوع قيم مباشرة في XAML الشاشات.
- أداة اللقطات `WinExe`، فلازم `Start-Process -Wait` في الـworkflow.
