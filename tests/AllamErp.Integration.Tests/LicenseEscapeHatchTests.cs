using AllamErp.Infrastructure.Licensing;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الباب الخلفي للدعم (`ALLAM_LICENSE_NO_BLOCK`) لازم يكون في بناء التطوير بس.
/// في Release بيتشال من الكومبايل، فحد يعرف اسم المتغير مش بيفتح بيه البرنامج.
/// الاختبار ده بيتأكد حسب بناء التشغيل: على Release بيتأكد إن المتغير **متجاهل**،
/// وعلى Debug بيتأكد إن الباب لسه شغال للمطورين.
/// </summary>
public sealed class LicenseEscapeHatchTests
{
    private const string Variable = "ALLAM_LICENSE_NO_BLOCK";

    [Fact]
    public void The_support_escape_hatch_is_compiled_out_of_release_builds()
    {
#if DEBUG
        LicenseWriteGate.SupportEscapeHatchCompiledIn.Should().BeTrue("بناء التطوير بيسيب الباب للمطورين");
        var debugGate = new LicenseWriteGate();
        debugGate.Set("سبب");
        Environment.SetEnvironmentVariable(Variable, "1");
        try { debugGate.BlockReason.Should().BeNull("في Debug المتغير بيفتح البوابة"); }
        finally { Environment.SetEnvironmentVariable(Variable, null); }
#else
        LicenseWriteGate.SupportEscapeHatchCompiledIn.Should().BeFalse("بناء Release مالوش باب خلفي");

        var gate = new LicenseWriteGate();
        gate.Set("الترخيص منتهي");

        Environment.SetEnvironmentVariable(Variable, "1");
        try
        {
            gate.BlockReason.Should().NotBeNull(
                "في Release المتغير بيتجاهل تمامًا — قبل كده سطر واحد كان بيفتح البرنامج على أي عدد أجهزة");
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, null);
        }
#endif
    }
}
