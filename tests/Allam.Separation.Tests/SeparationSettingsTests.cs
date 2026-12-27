using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// إعدادات القسم: الافتراضي a4، والشاشة بتفتح على آخر مقاس استخدمه الفني،
/// وأي قيمة غلط في الملف بتتقصّ بدل ما تكسر الشاشة.
/// </summary>
public sealed class SeparationSettingsTests
{
    [Fact]
    public void الافتراضي_a4_وآخر_مقاس_بيتحفظ()
    {
        var settings = new SeparationSettings().Clamped();
        Assert.Equal("a4", settings.PrintSize);
        Assert.Equal("", settings.LastPaper);

        settings.LastPaper = "a3plus";
        var path = Path.Combine(Path.GetTempPath(), $"sep-settings-{Guid.NewGuid():N}.json");
        settings.Save(path);
        var loaded = SeparationSettings.Load(path);
        File.Delete(path);

        Assert.Equal("a3plus", loaded.LastPaper);
        Assert.Equal("a4", loaded.PrintSize);
    }

    [Fact]
    public void آخر_مقاس_غلط_بيترجع_للافتراضي_مش_بيكسر()
    {
        var settings = new SeparationSettings { LastPaper = "b5", PrintSize = "b5" }.Clamped();
        Assert.Equal("", settings.LastPaper);
        Assert.Equal("a4", settings.PrintSize);
    }
}
