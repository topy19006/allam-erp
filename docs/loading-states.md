---
title: حالة التحميل على الشاشات
---

# حالة التحميل: أول تحميل ≠ تحديث

**القاعدة:** رقم قديم على الشاشة من غير علامة = رقم غلط. ممنوع الشاشة تعرض أرقام من
التحميل اللي فات وكأنها أرقام دلوقتي، وممنوع كمان إنها تتغطى بالكامل كل ما حد يدوس «تحديث».

**وقاعدة تانية:** حالة التحديث معناها **فيه بيانات معروضة**. لو مفيش بيانات، دي **حالة خطأ
مش حالة تحديث** — ستارة «الأرقام دي من آخر تحديث» على شاشة فاضية كذب بيقول للمستخدم فيه أرقام
قديمة وهي مش موجودة.

## الحالتين

| الحالة | الخاصية | الشكل | بتمنع الاستخدام؟ |
|---|---|---|---|
| أول تحميل (مفيش أرقام على الشاشة لسه) | `ShowSkeleton` | هيكل رمادي (`controls:Skeleton`) بيغطي المحتوى | أيوه — مفيش حاجة تتعمل عليه |
| تحديث فوق بيانات موجودة | `ShowRefreshing` | ستارة خفيفة (`StaleVeilBrush`) + شريط صغير تحت «بيتحدّث… الأرقام دي من آخر تحديث» | **لأ** — `IsHitTestVisible="False"` |

الحالتين مش بيتداخلوا: `ShowSkeleton` بتظهر قبل أول تحميل بس، وبعد كده أي تحميل بيبقى
`ShowRefreshing`.

## إزاي بتتحسب

في الـViewModel:

```csharp
[ObservableProperty] private bool isLoading;

private bool _hasLoadedOnce;

public bool ShowSkeleton => IsLoading && !_hasLoadedOnce;
public bool ShowRefreshing => IsLoading && _hasLoadedOnce;

partial void OnIsLoadingChanged(bool value)
{
    OnPropertyChanged(nameof(ShowSkeleton));
    OnPropertyChanged(nameof(ShowRefreshing));
}

/// آخر التحميل الناجح — مش في finally.
private void MarkLoaded()
{
    if (_hasLoadedOnce) return;
    _hasLoadedOnce = true;
    OnPropertyChanged(nameof(ShowSkeleton));
    OnPropertyChanged(nameof(ShowRefreshing));
}
```

`_hasLoadedOnce` مش «فيه صفوف»: شاشة فاضية بعد أول تحميل (مفيش فواتير الشهر ده مثلًا)
خلصت تحميلها فعلًا، فتحديثها تحديث مش تحميل أول.

و`_hasLoadedOnce` بيتحوّل **عند النجاح بس** — بـ`MarkLoaded()` في آخر مسار التحميل الناجح
(أو في `MarkUpdated()` لشاشات التقارير). تحميل فشل مابيعلّمش «فيه بيانات»، فالشاشة بتفضل على
الهيكل الرمادي وترجع تحاول، ومابنعرضش عليها ستارة تحديث كدب.

## إزاي تتحط في شاشة

١) الـViewModel: الحاجات اللي فوق (أو ورّث من `ReportPageViewModel` لو الشاشة تقرير — هي فيها أصلًا).
٢) الـXAML: بدّل بلوك `IsLoading` ببلوكين:

```xml
<!-- أول تحميل -->
<Border Background="{DynamicResource BackgroundBrush}"
        Visibility="{Binding ShowSkeleton, Converter={StaticResource BoolToVis}}">
    <controls:Skeleton Rows="7" RowHeight="34" />
</Border>

<!-- تحديث -->
<Border Background="{DynamicResource StaleVeilBrush}" IsHitTestVisible="False"
        Visibility="{Binding ShowRefreshing, Converter={StaticResource BoolToVis}}">
    <Border Style="{StaticResource PillInfo}" Padding="12,6" HorizontalAlignment="Center"
            VerticalAlignment="Bottom" Margin="0,0,0,14">
        <StackPanel Orientation="Horizontal">
            <Ellipse Width="7" Height="7" VerticalAlignment="Center" Margin="0,0,8,0"
                     Fill="{DynamicResource PrimaryBrush}" />
            <TextBlock Text="بيتحدّث… الأرقام دي من آخر تحديث" Style="{StaticResource Caption}"
                       VerticalAlignment="Center" />
        </StackPanel>
    </Border>
</Border>
```

٣) لو الشاشة بتحمّل على أكتر من مرحلة (زي الرئيسية: النظرة العامة + خطة اليوم)، **المرحلتين
جوه نفس `IsLoading`** — وإلا الشاشة بتفضل نصها فاضي من غير أي علامة.

## الوضع الحالي

- **٣٢ شاشة** (كل اللي كان عندها هيكل رمادي) اتحوّلت للحالتين — مفيش ولا شاشة لسه مربوطة
  بـ`IsLoading` على الهيكل الرمادي. شاشات التقارير كلها بتمشي من `ReportPageViewModel`.
- **١٣٨ شاشة** مالهاش أي حالة تحميل خالص: بتفضل فاضية/أصفار لحد ما الداتا توصل. دي مش عيب
  زي «شاشة بتتقفل»، بس لسه شغل مطلوب على دفعات.
- استثناء مقصود: `AuditLogViewModel` بيفتح الهيكل على أول تحميل بس (`LoadAsyncCore(showSkeleton)`)،
  وفلترة/بحث مابيشغّلوش حالة تحميل خالص — عشان الكتابة في مربع البحث ماتعملش وميض مع كل حرف.
