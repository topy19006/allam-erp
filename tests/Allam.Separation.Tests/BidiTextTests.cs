using AllamErp.Shared;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// اسم الحبر اللي بيتكتب على الفيلم لازم مايعتمدش على علامات اتجاه مخفية جوه النص.
/// الدالة نفسها في AllamErp.Shared — نسخة واحدة لكل المشروع.
/// </summary>
public sealed class BidiTextTests
{
    [Fact]
    public void علامات_الاتجاه_المخفية_بتتشال_والاسم_بيفضل_زي_ما_هو()
    {
        Assert.Equal("أحمر ٤", BidiText.Clean("\u200Fأحمر ٤\u200F"));
        Assert.Equal("أحمر ٤", BidiText.Clean("\u202Eأحمر ٤"));
        Assert.Equal("أحمر ٤", BidiText.Clean("\u2067أحمر ٤\u2069"));
        Assert.Equal("#F2C200", BidiText.Clean("#F2C200"));
        Assert.Equal("", BidiText.Clean(null));
    }
}
