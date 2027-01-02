using Allam.Separation.Core;

namespace Allam.Separation.Separation;

/// <summary>
/// دمج لوحتين في لوحة واحدة (البرنامج المرجعي: mergeMethod = "max").
///
/// الدمج بيحصل على الكوفرج نفسه: كل بكسل بياخد أقصى تغطية من اللوحتين. الدالة دي **مابتلمسش**
/// اللوحتين الأصليتين — بترجّع لوحة جديدة بقناع جديد، عشان التراجع (Undo) في الشاشة يرجّع
/// الأصل بحرفه بدل ما يرجّع الشارة بس. ده كان عيب حقيقي: الدمج القديم كان بيعدّل قناع اللوحة
/// الأولى في مكانه، فالتراجع بيرجّع البلاطة والشارة والفيلم لسه مدموج.
/// </summary>
public static class LayerMerger
{
    /// <summary>
    /// دمج <paramref name="second"/> في <paramref name="first"/>: الاسم والحبر والزاوية من الأولى،
    /// والتغطية أقصى الاثنين. اللوحتان الأصليتان بيفضلوا زي ما هما.
    /// </summary>
    public static SeparationChannel Merge(SeparationChannel first, SeparationChannel second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        var secondMask = second.Coverage.Width == first.Coverage.Width &&
                         second.Coverage.Height == first.Coverage.Height
            ? second.Coverage
            : second.Coverage.Resize(first.Coverage.Width, first.Coverage.Height);

        var merged = new Mask(first.Coverage.Width, first.Coverage.Height);
        var a = first.Coverage.Data;
        var b = secondMask.Data;
        var data = merged.Data;
        for (var i = 0; i < data.Length; i++)
            data[i] = a[i] >= b[i] ? a[i] : b[i];

        return new SeparationChannel
        {
            Name = first.Name,
            InkColor = first.InkColor,
            Coverage = merged,
            Kind = first.Kind,
            PressOrder = first.PressOrder,
            AngleDegrees = first.AngleDegrees,
            Visible = first.Visible,
            // لوحة مسطّحة + لوحة فيها تدرّج = تدرّج: الشبكة بتتحسب على الكوفرج المدموج،
            // والقول إنها «سادة» بيسيب الدرجات من غير نقط وبيطلع فيلم ناقص.
            IsFlat = first.IsFlat && second.IsFlat,
        };
    }
}
