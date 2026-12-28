# دليل التصميم v2 — للأساس المشترك وكل الشاشات

مرجع واحد لأي حد بيعدّل شاشة على فرع `ui/design-v2-foundation`.
**ممنوع تخترع حاجة مش في الملف ده.** لو محتاج عنصر جديد، اطلبه من مالك الأساس.

---

## ١. القاعدة الحاكمة

1. **الحركة بتشرح، مش بتستعرض.** مفيش دوران، مفيش `TranslateZ`، مفيش `Matrix3DProjection`، مفيش حركة أفقية (RTL).
2. **مفيش حركة على الأرقام ولا على صفوف الجداول.** الأرقام ثابتة وبتتغير في مكانها.
3. كل مدة تحت ٣٢٠ms، والأرقام بتتقرأ من `MotionEngine` أو من توكنز `Motion.xaml` — **ممنوع رقم مكتوب بالنص في XAML**.
4. **الهوية ثابتة:** فحمي على اليمين (السايدبار) + رملي (الخلفية) + أخضر أكسنت. ممنوع تغيير أي توكن لون أو خط.
5. الشاشة بتتبني من الأصول اللي تحت، مش من `Border` و`TextBlock` مكتوبين بالإيد.

---

## ٢. الأصول الجاهزة — استخدمها ومتكررهاش

### الحركة (Motion.xaml)
| المفتاح | إمتى |
|---|---|
| `DurFast` 120 · `DurBase` 180 · `DurSlow` 220 | هوفر، ظهور خفيف، أي تغيير صغير |
| `DurNav` 320 · `DurNavExit` 140 · `DurNavEnter` 240 · `DurNavOverlap` 80 | انتقال الشاشة (الشل بيتصرف، الشاشات مش بتلمسه) |
| `DurExpand` 180 | فتح/قفل القسم في القائمة |
| `DurCard` 300 | دخول الكروت |
| `EaseOut` / `EaseInOut` | منحنى الحركة الوحيد المسموح |
| `MotionCard` | كارت بيتحرك (تلاشي + ٨px + رفع ٢px عند الهوفر) |
| `MotionRow` | صف جدول (لون الهوفر بس، ١٠٠ms) |
| `MotionSubmenu` | بلوك أبناء القسم في السايدبار |
| `MotionPill` / `MotionPulse` | شارة حالة / جرس التنبيهات |

### النصوص والكروت (Controls.xaml)
| المفتاح | إمتى |
|---|---|
| `ScreenTitle` | عنوان الشاشة (مرة واحدة في أول الشاشة) |
| `SectionTitle` | عنوان بلوك/كارت جوه الشاشة |
| `CardTitle` | عنوان كارت صغير |
| `Body` · `Secondary` · `Caption` | نص عادي · نص مساعد · تعليق صغير |
| `NumberInCard` / `CardNumber` | أرقام الكروت (LTR جوه سياق RTL) |
| `NumericCell` | **أي رقم في جدول** — LTR + أرقام ثابتة العرض |
| `ColumnHeader` | عنوان عمود لو مش بتستخدم `DataGrid` |
| `Card` | الحاوية الأساسية لأي بلوك |
| `PillSuccess/PillDanger/PillWarning/PillInfo/PillNeutral` + `PillText` | شارات الحالة |

### الأزرار والحقول
| المفتاح | إمتى |
|---|---|
| `PrimaryButton` | الفعل الأساسي في الشاشة (واحد بس) |
| `SecondaryButton` | أفعال مساعدة |
| `GhostButton` | أزرار خفيفة (فلاتر سريعة) |
| `DangerButton` | حذف/إلغاء |
| `IconButton` | زر أيقونة في الهيدر أو شريط الأدوات |
| `AppTextBox` · `NumericCellEditor` · `SearchBox` · `AppPasswordBox` | الحقول |
| `AppComboBox` · `AppComboItem` | القوائم |
| `AppDatePicker` · `AppDatePickerText` | التاريخ |
| `FieldLabel` · `FieldHint` · `FieldError` | ليبل/تلميح/خطأ حقل |
| `NavButton` · `NavMoreButton` | **للسايدبار بس** — مش للشاشات |
| `CheckBox` (implicit) | أي خانة اختيار — ١٨px، mint عند التحديد. **متكتبش قالب** |
| `TabControl` / `TabItem` (implicit) | أي تبويبات — خط سفلي أخضر ٢px. **متكتبش قالب**، ومتحوّلش تبويبات لبلوكات متراكبة |
| `AutoCell` + `controls:NumericColumns.Enabled` | جداول `AutoGenerateColumns="True"` — الأرقام LTR تلقائي |

### السايدبار (في `ShellWindow.xaml`، مش للشاشات)
`SidebarListItem` صف القسم ٣٦px · أبناء ٢٨px · شريط mint ٣px على الحافة اليمنى · قسم واحد مفتوح · أول ٥ شاشات + سطر «كل شاشات القسم».

---

## ٣. قالب الشاشة الموحّد

كل شاشة = `UserControl` فيها `StackPanel Margin="{StaticResource StackGap}"`، وبالترتيب ده:

```xml
<UserControl FlowDirection="RightToLeft" FontFamily="{StaticResource AppFont}">
  <StackPanel Margin="{StaticResource StackGap}">

    <!-- ١) الهيدر: العنوان يمين، الأدوات شمال، سطر واحد -->
    <Grid Margin="0,0,0,12">
      <Grid.ColumnDefinitions>
        <ColumnDefinition Width="*" />
        <ColumnDefinition Width="Auto" />
      </Grid.ColumnDefinitions>
      <StackPanel Grid.Column="0" Orientation="Horizontal">
        <TextBlock Text="عنوان الشاشة" Style="{StaticResource ScreenTitle}" VerticalAlignment="Center" />
        <TextBlock Text="سطر توضيحي قصير" Style="{StaticResource Caption}" Margin="14,0,0,0" VerticalAlignment="Center" />
      </StackPanel>
      <StackPanel Grid.Column="1" Orientation="Horizontal">
        <Button Content="تحديث" Style="{StaticResource SecondaryButton}" Command="{Binding RefreshCommand}" />
      </StackPanel>
    </Grid>

    <!-- ٢) الكروت: ٤ كحد أقصى، MotionCard، تتابع ٤٠ms -->
    <UniformGrid Columns="4" Margin="0,0,0,12">
      <Border Style="{StaticResource MotionCard}" Margin="0,0,8,0" Padding="14,12">
        <StackPanel>
          <TextBlock Text="عدد الأصناف" Style="{StaticResource Caption}" />
          <TextBlock Text="{Binding ItemCountLabel}" Style="{StaticResource NumberInCard}" FontSize="22" Margin="0,5,0,0" />
        </StackPanel>
      </Border>
      <!-- … نفس الشكل -->
    </UniformGrid>

    <!-- ٣) بلوك الجدول: عنوان + شيب + جدول + فوتر ثابت -->
    <Border Style="{StaticResource Card}" Padding="0">
      <Grid>
        <Grid.RowDefinitions>
          <RowDefinition Height="Auto" />
          <RowDefinition Height="Auto" />
          <RowDefinition Height="Auto" />
        </Grid.RowDefinitions>

        <Grid Grid.Row="0" Margin="18,14,18,10">
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width="*" />
            <ColumnDefinition Width="Auto" />
          </Grid.ColumnDefinitions>
          <StackPanel Grid.Column="0">
            <TextBlock Text="أرصدة الأصناف" Style="{StaticResource SectionTitle}" />
            <TextBlock Text="سطر توضيحي" Style="{StaticResource Caption}" Margin="0,3,0,0" />
          </StackPanel>
          <Border Grid.Column="1" CornerRadius="999" Padding="10,3" VerticalAlignment="Center"
                  Background="{DynamicResource PrimarySoftBrush}">
            <TextBlock Text="{Binding ItemCountLabel, StringFormat=أصناف: {0}}" FontSize="{StaticResource FontXs}"
                       FontWeight="SemiBold" Foreground="{DynamicResource PrimaryBrush}" FlowDirection="LeftToRight" />
          </Border>
        </Grid>

        <DataGrid Grid.Row="1" ItemsSource="{Binding Rows}" Margin="8,0,8,0" MaxHeight="430"
                  VerticalScrollBarVisibility="Auto">
          <DataGrid.Columns>
            <DataGridTextColumn Header="الصنف" Binding="{Binding Name}" Width="2*" />
            <DataGridTextColumn Header="القيمة" Binding="{Binding Value}" Width="1*"
                                ElementStyle="{StaticResource NumericCell}"
                                EditingElementStyle="{StaticResource NumericCellEditor}" />
          </DataGrid.Columns>
        </DataGrid>

        <!-- ٤) الفوتر: ثابت تحت الجدول، مش بيسكرول مع الصفوف -->
        <Border Grid.Row="2" Background="{DynamicResource Surface2Brush}" Padding="18,10"
                BorderBrush="{DynamicResource BorderBrushSofter}" BorderThickness="0,1,0,0">
          <StackPanel Orientation="Horizontal">
            <TextBlock Text="الإجمالي" Style="{StaticResource Caption}" VerticalAlignment="Center" />
            <TextBlock Text="{Binding TotalValue}" Margin="8,0,0,0" FontWeight="Bold"
                       Foreground="{DynamicResource PrimaryBrush}" FlowDirection="LeftToRight" VerticalAlignment="Center" />
          </StackPanel>
        </Border>
      </Grid>
    </Border>

    <!-- ٥) الحالة الفاضية -->
    <ui:EmptyState Title="مفيش بيانات" Hint="جرّب تغيّر الفلتر أو ابدأ بإضافة سجل جديد." />
  </StackPanel>
</UserControl>
```

### قواعد الجدول (مهمة)
- **متكتبش `RowHeight`** — الافتراضي ٤٤px من ستايل `DataGrid` العام.
- **هوفر الصف** = لون + شريط mint ٣px على اليمين، جاي من ستايل `DataGridRow` العام. متضيفش ترigger للصفوف في الشاشة.
- **أي عمود رقمي** لازم `ElementStyle="{StaticResource NumericCell}"` (+ `EditingElementStyle="{StaticResource NumericCellEditor}"` لو قابل للتعديل). الأرقام LTR جوه خلية RTL.
- **مفيش دخول متحرك للصفوف** ولا أنيميشن على القيم.
- الجدول اللي تحته فوتر: حط `MaxHeight` على الجدول عشان الفوتر يفضل ثابت وميسكرولش معاه.

---

## ٤. ممنوع تمامًا

- تلمس `MotionEngine.cs` أو `Motion.xaml` أو `MotionOff.xaml` أو `ThemeService.cs`.
- تضيف `Storyboard` أو `DoubleAnimation` أو `EventTrigger` جديد في شاشة.
- تكتب رقم مدة أو منحنى حركة في XAML.
- تعمل `RenderTransform` أو `TransformGroup` أو `RotateTransform` في XAML على عنصر بيتحرك (بيتجمّد ومش بيتحرك).
- تغيّر أي توكن لون/خط في `Tokens.xaml` / `TokensDark.xaml`، أو تضيف توكن جديد.
- تغيّر أي منطق أو حساب أو اسم خاصية أو binding. **تصميم ومقاسات بس.**
- تحط حركة على الأرقام أو على صفوف الجداول.
- تستخدم `Popup` أو `Overlay` للقوائم الفرعية.
- تغيّر `NavButton` / `SidebarListItem` — دول بتوع السايدبار.
- تعمل `release` أو تدفع على `main`.
- تضيف `BooleanToVisibilityConverter` بمفتاح `BoolToVis` **جوه قالب** — المفتاح موجود في `App.xaml`؛ استخدمه من غير تعريف محلي، ولو الـtemplate مش لاقيه استخدم `DynamicResource` بدل `StaticResource`.

---

## ٥. أمثلة مرجعية

| الملف | بيورّي إيه |
|---|---|
| `Views/Screens/StockView.xaml` | الشاشة النموذج: هيدر + ٤ كروت + بلوك جدول بشيب وفوتر ثابت + جدول حركات + حالة فاضية |
| `Views/ShellWindow.xaml` | السايدبار ٢٤٠/٧٨، الأسيكورديون، طبقة `ScreenGhost` فوق `ScreenHost` |
| `Theme/Controls.xaml` | كل ستايل جاهز — ده المرجع لأي عنصر |
| `Theme/MotionEngine.cs` | أرقام الحركة و`Transition` (اقرا بس، متعدلش) |

---

## ٦. التحقق قبل ما تقول خلصت

1. `dotnet build src/AllamErp.Wpf/AllamErp.Wpf.csproj -c Release` — صفر أخطاء.
2. لقطة من التشغيل الحقيقي لشاشتك (`tools/AllamErp.UiSnapshot`):
   `AllamErp.UiSnapshot.exe --screen <Key> --width 1920 --height 1080 --out shot.png`
3. شوف اللقطة بنفسك: صف ٤٤px، أرقام LTR، فوتر ثابت، مفيش كارت شفاف، مفيش نص مقصوص.
4. `--motion-check` لازم يفضل PASS على الشل بعد شغلك:
   `AllamErp.UiSnapshot.exe --screen Dashboard --motion-check --out base.png`
