using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// بوابة سجل التدقيق: أي مفتاح تدقيق مكتوب في الكود لازم يكون إما ليه اختبار بيتأكد من الصف
/// نفسه، أو سطر استثناء مكتوب له سبب في `audit-key-exceptions.txt`.
/// كده محدش يقدر يزوّد عملية حساسة جديدة من غير ما حد يشوفها، والفرق بين المتغطي والباقي
/// يبقى رقم ظاهر ومحسوب مش إحساس.
/// </summary>
public sealed class AuditKeyGateTests
{
    // الأنماط مبنية بالتقطيع عشان الحارس ما يعدّش الأسطر بتاعته هو.
    private static readonly Regex SourceKeyPattern =
        new("\"([a-z][A-Za-z0-9._]*\\.[A-Za-z0-9._]+)\"", RegexOptions.Compiled);

    private static readonly Regex CoveredByComparison =
        new("Action" + "\\s*==" + "\\s*\"([^\"]+)\"", RegexOptions.Compiled);

    private static readonly Regex CoveredByAssertion =
        new("Action" + "[^;\\n]{0,30}Should\\(\\)\\.Be\\(\"([^\"]+)\"\\)", RegexOptions.Compiled);

    private const string GateFileName = "AuditKeyGateTests.cs";

    [Fact]
    public void Every_audit_key_in_the_code_is_tested_or_excepted_with_a_reason()
    {
        var sourceKeys = SourceKeys();
        sourceKeys.Should().NotBeEmpty("لازم نلاقي مفاتيح تدقيق في الكود — مسار الريبو صح؟");

        var covered = CoveredKeys();
        var excepted = Exceptions().Keys.ToHashSet();

        var unaccounted = sourceKeys
            .Where(key => !covered.Contains(key) && !excepted.Contains(key))
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToList();

        unaccounted.Should().BeEmpty(
            "كل مفتاح تدقيق لازم يكون ليه اختبار بيقرا صف AuditLogs، أو سطر استثناء بسبب في " +
            "tests/AllamErp.Application.Tests/audit-key-exceptions.txt. المفاتيح دي مش متغطية ومش مستثناة: "
            + string.Join(", ", unaccounted));
    }

    [Fact]
    public void Every_exception_line_has_a_reason_and_points_at_a_real_key()
    {
        var sourceKeys = SourceKeys();
        var exceptions = Exceptions();

        exceptions.Should().NotBeEmpty("ملف الاستثناءات لازم يكون موجود ومقروء");

        var withoutReason = exceptions.Where(pair => pair.Value.Trim().Length < 8)
            .Select(pair => pair.Key).OrderBy(key => key, StringComparer.Ordinal).ToList();
        withoutReason.Should().BeEmpty("كل سطر استثناء لازم يكون مكتوب له سبب مفهوم: "
            + string.Join(", ", withoutReason));

        var unknown = exceptions.Keys.Where(key => !sourceKeys.Contains(key))
            .OrderBy(key => key, StringComparer.Ordinal).ToList();
        unknown.Should().BeEmpty("استثناء لمفتاح مش موجود في الكود = سطر قديم لازم يتشال: "
            + string.Join(", ", unknown));
    }

    [Fact]
    public void An_excepted_key_that_now_has_a_test_must_be_removed_from_the_exception_file()
    {
        var covered = CoveredKeys();
        var excepted = Exceptions().Keys;

        var stale = excepted.Where(covered.Contains)
            .OrderBy(key => key, StringComparer.Ordinal).ToList();

        stale.Should().BeEmpty("المفاتيح دي بقى ليها اختبار — اشيل سطورها من ملف الاستثناءات: "
            + string.Join(", ", stale));
    }

    private static HashSet<string> SourceKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in EnumerateSourceFiles())
        {
            foreach (var line in File.ReadLines(file))
            {
                if (!line.Contains("WriteAsync(")) continue;
                foreach (Match match in SourceKeyPattern.Matches(line))
                    keys.Add(match.Groups[1].Value);
            }
        }
        return keys;
    }

    private static HashSet<string> CoveredKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var testsRoot = Path.Combine(FindRepositoryRoot(), "tests");
        foreach (var file in Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (string.Equals(Path.GetFileName(file), GateFileName, StringComparison.Ordinal)) continue;
            var text = File.ReadAllText(file);
            foreach (Match match in CoveredByComparison.Matches(text)) keys.Add(match.Groups[1].Value);
            foreach (Match match in CoveredByAssertion.Matches(text)) keys.Add(match.Groups[1].Value);
        }
        return keys;
    }

    private static Dictionary<string, string> Exceptions()
    {
        var path = Path.Combine(FindRepositoryRoot(), "tests", "AllamErp.Application.Tests",
            "audit-key-exceptions.txt");
        File.Exists(path).Should().BeTrue($"ملف الاستثناءات لازم يكون موجود: {path}");

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
            var parts = line.Split('|', 2);
            var key = parts[0].Trim();
            if (key.Length == 0) continue;
            result[key] = parts.Length > 1 ? parts[1].Trim() : string.Empty;
        }
        return result;
    }

    private static IEnumerable<string> EnumerateSourceFiles()
    {
        var srcRoot = Path.Combine(FindRepositoryRoot(), "src");
        return Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Application")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
