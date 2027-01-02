using System.IO.Compression;
using AllamErp.Infrastructure.Backup;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// أرشيف ملفات النسخة بيتفك جوه مجلد الملفات وبس. المسار اللي بيطلع لمجلد شقيق اسمه بيبدأ
/// بنفس اسم المجلد («AllamERP-escape») كان بيعدي من فحص البداية ويكتب بره المجلد.
/// </summary>
public sealed class WorkspaceAssetsRestoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"allam-assets-{Guid.NewGuid():N}");

    public WorkspaceAssetsRestoreTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static void WriteEntry(string zipPath, string entryName)
    {
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        var entry = archive.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open());
        writer.Write("x");
    }

    [Fact]
    public void Restore_refuses_an_entry_that_lands_in_a_sibling_folder()
    {
        var assetsRoot = Path.Combine(_root, "AllamERP");
        Directory.CreateDirectory(assetsRoot);
        var sibling = Path.GetFileName(assetsRoot) + "-escape";
        var zip = Path.Combine(_root, "assets-bad.zip");
        WriteEntry(zip, $"../{sibling}/pwned.txt");

        Action restore = () => WorkspaceAssets.Restore(zip, assetsRoot);

        restore.Should().Throw<InvalidOperationException>("المسار ده بيطلع بره مجلد الملفات");
        Directory.Exists(Path.Combine(_root, sibling))
            .Should().BeFalse("مفيش ملف المفروض يتكتب بره مجلد الملفات");
    }

    [Fact]
    public void Restore_writes_a_normal_entry_inside_the_root()
    {
        var assetsRoot = Path.Combine(_root, "AllamERP");
        Directory.CreateDirectory(assetsRoot);
        var zip = Path.Combine(_root, "assets-ok.zip");
        WriteEntry(zip, "designs/logo.png");

        WorkspaceAssets.Restore(zip, assetsRoot).Should().Be(1);
        File.Exists(Path.Combine(assetsRoot, "designs", "logo.png")).Should().BeTrue();
    }
}
