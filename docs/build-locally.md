# بناء محلي على لينكس

## مرة واحدة: نزّل الـSDK

    curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
    bash /tmp/dotnet-install.sh --channel 10.0 --install-dir /tmp/dotnet --no-path

## WPF: الفلاج اللي بيخلي البناء يخلص

    /tmp/dotnet/dotnet build src/AllamErp.Wpf/AllamErp.Wpf.csproj -c Release \
      -p:EnableWindowsTargeting=true -p:BuildProjectReferences=false

`BuildProjectReferences=false` بيخلي WPF يبني نفسه بس، بدل ما يعيد بناء Application و Infrastructure
كل مرة — وهما أصلاً اتبنوا في بناء الأداة أو التستات.

**شرط الاستخدام:** الـdependencies مبنية خلاص — ابنِ `tools/Allam.DtfCycle` أو
`tests/AllamErp.Integration.Tests` الأول. من غير الشرط ده البناء بيفشل بملفات مش موجودة.

**ليه مكتوب هنا:** من غير الفلاج البناء بياخد أكتر من عشر دقايق على قرص بطيء، وبيتقفل قبل ما يطبع
النتيجة — فيتقرا كـ«WPF مش بيتبني على لينكس»، والناس تسيب التحقق البصري. بالفلاج: ٢٨ ثانية و٠ errors.

## اللي مش بيشتغل على لينكس

`tests/AllamErp.Wpf.Tests` بس — `net10.0-windows` ومحتاج ويندوز ديسكتوب رانتايم.
باقي مشاريع التست (`net10.0`) بتشتغل عادي، وشغّلها.
