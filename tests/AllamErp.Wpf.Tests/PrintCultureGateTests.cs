using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة: كل رقم بيتطبع على ورق لازم يتنسّق بكالتشر ثابت (InvariantCulture).
///
/// السبب: الكالتشر الافتراضي في التطبيق <c>ar-EG</c>، و<c>ToString("N2")</c> من غير كالتشر
/// بيطلع **أرقام هندية** (١٢٣). فوقتها ورقة فيها الكمية لاتينية والسعر هندي — أو أسوأ،
/// عرض سعر إنجليزي بأرقام هندية — بتوصل للعميل كده. الغلطة دي بترجع أول ما حد يضيف قالب
/// طباعة جديد، فمكانش ينفع تتصلح مرة وخلاص.
/// </summary>
public sealed class PrintCultureGateTests
{
    /// <summary>رقم منسّق: N2 · 0.### · #,##0 · F1 …</summary>
    private static readonly Regex NumericFormat = new(@"\.ToString\(\s*""(N\d|0\.|#|F\d)", RegexOptions.Compiled);

    [Fact]
    public void Every_printed_number_uses_a_fixed_culture()
    {
        var offenders = new List<string>();

        foreach (var file in Directory.EnumerateFiles(ReportingRoot(), "*.cs", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var trimmed = line.TrimStart();
                if (trimmed.StartsWith("//", StringComparison.Ordinal)) continue; // تعليق مش كود
                if (!NumericFormat.IsMatch(line)) continue;
                if (line.Contains("InvariantCulture", StringComparison.Ordinal)) continue;
                if (line.Contains(", culture)", StringComparison.Ordinal)) continue;
                if (line.Contains(", Culture)", StringComparison.Ordinal)) continue;

                // CurrentCulture مش كالتشر ثابت — التطبيق بيشتغل ar-EG، فده نفس العيب.
                offenders.Add($"{Path.GetFileName(file)}:{i + 1}  {trimmed}");
            }
        }

        offenders.Should().BeEmpty(
            "كل رقم مطبوع لازم يمر على InvariantCulture — من غيرها بيطلع بأرقام هندية جوه ورقة لاتينية:\n"
            + string.Join("\n", offenders));
    }

    private static string ReportingRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "AllamErp.Infrastructure", "Reporting");
            if (Directory.Exists(candidate)) return candidate;
        }

        throw new DirectoryNotFoundException("src/AllamErp.Infrastructure/Reporting");
    }
}
