using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// شاشة فصل التصميمات — اللي بيتلمس بإيد الفني: الدمج، التراجع، واختيار اللي هيتطبع.
///
/// المحرك متغطي في `Allam.Separation.Tests`، والاختبارات دي على **الربط** بين المحرك والشاشة:
/// الفيلم اللي بيتكتب على القرص بعد الدمج، والحالة اللي بيرجّعها التراجع، والألواح اللي
/// بتوصل لحوار الطباعة.
/// </summary>
public sealed class SeparationWorkspaceTests
{
    /// <summary>بلاطة بقناع مستطيل حبر — من غير أي ملف تصميم حقيقي.</summary>
    private static SeparationTile Tile(string name, string hex, int width, int height,
        int x0, int x1, string? filmPath = null)
    {
        var data = new byte[width * height];
        for (var y = 0; y < height; y++)
        for (var x = x0; x < x1; x++)
            data[y * width + x] = 255;
        var channel = new SeparationChannel
        {
            Name = name,
            InkColor = Rgb.FromHex(hex),
            Coverage = new Mask(width, height, data),
            IsFlat = true,
        };
        var path = filmPath ?? Path.Combine(Path.GetTempPath(), $"sep-test-{Guid.NewGuid():N}-{name}.png");
        return new SeparationTile(channel, path);
    }

    private static SeparationWorkspaceViewModel Screen()
    {
        var viewModel = new SeparationWorkspaceViewModel
        {
            // مقاس صغير عشان إعادة الرسم في الاختبار تبقى أجزاء من الثانية مش دقايق.
            PrintWidthMm = 20,
            Dpi = 100,
        };
        return viewModel;
    }

    [Fact]
    public void MergeNext_WritesANewFilmForTheMergedPlate()
    {
        var viewModel = Screen();
        var first = Tile("أحمر", "#C8102E", 60, 40, 2, 20);
        var second = Tile("أزرق", "#0033A0", 60, 40, 40, 58);
        viewModel.Channels.Add(first);
        viewModel.Channels.Add(second);
        viewModel.SelectedTile = first;

        viewModel.MergeNextCommand.Execute(null);

        viewModel.Channels.Should().HaveCount(1);
        var merged = viewModel.Channels[0];
        merged.MergedCount.Should().Be(1);
        merged.FilmPath.Should().NotBe(first.FilmPath, "الفيلم لازم يتعاد رسمه للوحة المدموجة");
        File.Exists(merged.FilmPath).Should().BeTrue();
        new FileInfo(merged.FilmPath).Length.Should().BeGreaterThan(0);
        // اللوحة المدموجة فيها حبر اللوحتين: أقصى تغطية على مستوى البكسل.
        merged.Channel.Coverage[5, 5].Should().Be(255);
        merged.Channel.Coverage[45, 5].Should().Be(255);
    }

    [Fact]
    public void MergeNext_ThenUndo_RestoresBothPlatesAndTheirOwnFilms()
    {
        var viewModel = Screen();
        var first = Tile("أحمر", "#C8102E", 60, 40, 2, 20);
        var second = Tile("أزرق", "#0033A0", 60, 40, 40, 58);
        var firstCoverage = (byte[])first.Channel.Coverage.Data.Clone();
        viewModel.Channels.Add(first);
        viewModel.Channels.Add(second);
        viewModel.SelectedTile = first;

        viewModel.MergeNextCommand.Execute(null);
        viewModel.CanUndo.Should().BeTrue();
        viewModel.UndoCommand.Execute(null);

        viewModel.Channels.Should().HaveCount(2);
        viewModel.Channels[0].Should().BeSameAs(first);
        viewModel.Channels[1].Should().BeSameAs(second);
        // القناع الأصلي مااتلمسش — ده اللي كان بيخلي «تراجع» بيرجّع الشكل بس.
        first.Channel.Coverage.Data.Should().Equal(firstCoverage);
        first.MergedCount.Should().Be(0);
        viewModel.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ApplySwatch_RewritesTheFilmWithTheNewInk()
    {
        var viewModel = Screen();
        var tile = Tile("أحمر", "#C8102E", 60, 40, 2, 20);
        viewModel.Channels.Add(tile);
        viewModel.SelectedTile = tile;
        var swatch = SeparationPaletteItem.FromStandard().First(s => s.Hex != "#C8102E");

        viewModel.SelectedSwatch = swatch;
        viewModel.ApplySwatchCommand.Execute(null);

        var recolored = viewModel.Channels[0];
        recolored.Name.Should().Be(swatch.Name);
        recolored.FilmPath.Should().NotBe(tile.FilmPath, "اسم الحبر على الفيلم لازم يتغيّر مع اللون");
        File.Exists(recolored.FilmPath).Should().BeTrue();
    }

    [Fact]
    public void PrintQueue_ForOnePlate_ContainsOnlyThatPlate()
    {
        var first = Tile("أحمر", "#C8102E", 10, 10, 0, 5);
        var second = Tile("أزرق", "#0033A0", 10, 10, 5, 10);

        var queue = SeparationWorkspaceViewModel.PrintQueue(new[] { first });

        queue.Should().HaveCount(1);
        queue[0].Name.Should().Be("أحمر");
        queue[0].FilmPath.Should().Be(first.FilmPath);
        SeparationWorkspaceViewModel.PrintQueue(new[] { first, second }).Should().HaveCount(2);
        SeparationWorkspaceViewModel.PrintQueue(Array.Empty<SeparationTile>()).Should().BeEmpty();
    }

    [Fact]
    public void ReloadSettings_WithClearedRecents_EmptiesTheMenuRightAway()
    {
        var viewModel = Screen();
        var design = Path.GetTempFileName();
        try
        {
            viewModel.ReloadSettings(new SeparationSettings { RecentFiles = new List<string> { design } });
            viewModel.RecentFiles.Select(r => r.Path).Should().Contain(design);

            viewModel.ReloadSettings(new SeparationSettings { RecentFiles = new List<string>() });

            viewModel.RecentFiles.Should().BeEmpty("مسح الملفات الأخيرة من التفضيلات لازم يبان من غير إعادة تشغيل");
            viewModel.HasRecentFiles.Should().BeFalse();
        }
        finally
        {
            if (File.Exists(design)) File.Delete(design);
        }
    }

    /// <summary>
    /// الدمج بعد تغيير الورق: الفيلم الجديد لازم يطلع على الورق المختار **دلوقتي**، مش ورق
    /// آخر توليد. المقاس بيتقرا من ملف الـPNG نفسه (IHDR) مش من الإعدادات.
    /// </summary>
    [Fact]
    public void MergeNext_RendersTheFilmOnThePaperChosenAfterGeneration()
    {
        var viewModel = Screen();
        var first = Tile("أحمر", "#C8102E", 60, 40, 2, 20);
        var second = Tile("أزرق", "#0033A0", 60, 40, 40, 58);
        viewModel.Channels.Add(first);
        viewModel.Channels.Add(second);
        viewModel.SelectedTile = first;

        // الفني غيّر الورق بعد التوليد، وبعدين دمج.
        viewModel.PaperLabel = "A3";

        viewModel.MergeNextCommand.Execute(null);

        var (width, height) = PngSize(viewModel.Channels[0].FilmPath);
        Assert.Equal((int)Math.Round(297 / 25.4 * 100), width);
        Assert.Equal((int)Math.Round(420 / 25.4 * 100), height);
    }

    /// <summary>مقاس الـPNG من الـIHDR — من غير أي مكتبة رسم.</summary>
    private static (int Width, int Height) PngSize(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        var height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        return (width, height);
    }
}
