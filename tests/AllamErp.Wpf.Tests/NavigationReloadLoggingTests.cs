using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// إعادة تحميل الشاشة من الكاش لما تفشل، الشاشة بتفضل بالبيانات القديمة — ده تصميم مقبول.
/// غير المقبول إن الخطأ يختفي: الكود كان <c>catch (Exception) { }</c> وتعليقه بيقول
/// «الخطأ بيتسجل في الشل» ومفيش أي تسجيل، والسطر كان مسجّل في
/// <c>scripts/empty-catch-baseline.txt</c> — يعني خط أساس بيثبّت العيب بدل ما يقفله.
/// الاختبار ده بيمنع رجوعه بأي من الطريقين: لا الكاتش يفضل ساكت، ولا السطر يرجع للبيسلاين.
/// </summary>
public sealed class NavigationReloadLoggingTests
{
    [Theory]
    [InlineData("ReloadCachedAsync", "Navigation.reload_cache_failed")]
    [InlineData("LogScreenOpen", "Navigation.screen_open_audit_failed")]
    public void Silent_swallow_is_logged_not_swallowed(string method, string eventKey)
    {
        var source = File.ReadAllText(SourcePath("src", "AllamErp.Wpf", "Navigation", "NavigationService.cs"));

        var catchBlock = CatchBlockOf(source, method);

        catchBlock.Should().Contain("catch (Exception ex)",
            "الكاتش لازم يمسك الاستثناء في متغير عشان يتسجل");
        catchBlock.Should().Contain(eventKey,
            "الخطأ لازم يتسجل بمفتاح ثابت يتلاقى بيه في السجل");
        catchBlock.Should().Contain("Serilog.Log",
            "التسجيل ده هو اللي بيخلي التعليق «بيتسجل» صح بدل ما يكون طمأنة كدابة");
    }

    [Theory]
    [InlineData("ReloadCachedAsync")]
    [InlineData("LogScreenOpen")]
    public void Fixed_swallows_stay_out_of_the_empty_catch_baseline(string method)
    {
        var baseline = File.ReadAllLines(SourcePath("scripts", "empty-catch-baseline.txt"));

        baseline.Should().NotContain(line => line.Contains(method),
            "الكاتش بقى بيسجل، فمفيش سبب يفضل في بيسلاين البلع الصامت: " + method);
    }

    [Fact]
    public void Screen_open_audit_failure_is_not_discarded()
    {
        var source = File.ReadAllText(SourcePath("src", "AllamErp.Wpf", "Navigation", "NavigationService.cs"));

        // _ = task.Exception كان بيمرّر الاستثناء ويرميه في نفس السطر
        source.Should().NotContain("_ = task.Exception;",
            "قراءة الاستثناء عشان يتعلّم «متراقب» ورميه = نفس البلع الصامت في سطر تاني");
    }

    /// <summary>بيدوّر على الميثود بالاسم ويرجّع أول بلوك <c>catch</c> جواه.</summary>
    private static string CatchBlockOf(string source, string method)
    {
        var start = source.IndexOf(method, StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1, "الميثود " + method + " لازم تكون موجودة");

        var catchAt = source.IndexOf("catch (Exception", start, StringComparison.Ordinal);
        catchAt.Should().BeGreaterThan(-1, "الميثود " + method + " لازم تمسك الاستثناء");

        // ناخد لحد finally أو قفل الميثود — كفاية للحكم على البلوك
        var rest = source.Substring(catchAt);
        var end = rest.IndexOf("finally", StringComparison.Ordinal);
        return end > 0 ? rest.Substring(0, end) : rest.Substring(0, Math.Min(rest.Length, 800));
    }

    private static string SourcePath(params string[] parts) =>
        Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Wpf")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
