using AllamErp.Infrastructure.Drafts;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// مسودة مش مقروءة مالهاش تسيب أثر: قبل كده `GetAsync` كانت بترجّع `null` في صمت،
/// والمستخدم يشوف «مفيش مسودة» ويبدأ الشغل من الأول من غير ما يعرف إن مسودته لسه على القرص.
/// </summary>
public sealed class DraftReadFailureTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-draft-{Guid.NewGuid():N}");

    public DraftReadFailureTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>لوجر بيلقط اللي بيتكتب — عشان الاختبار يتأكد إن الفشل اتسجل مش عدّى ساكت.</summary>
    private sealed class CapturingLogger : ILogger<FileDraftStore>
    {
        public List<(LogLevel Level, string Message, Exception? Error)> Entries { get; } = new();

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => new NoopScope();

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));

        private sealed class NoopScope : IDisposable
        {
            public void Dispose() { }
        }
    }

    [Fact]
    public async Task مسودة_تالفة_بترجّع_null_وبتتسجل_بالاستثناء_وبالملف_اللي_فضّال_مكانه()
    {
        var logger = new CapturingLogger();
        var store = new FileDraftStore(_folder, logger);

        // مسودة سليمة الأول عشان الملف يتعمل باسمه الصح، وبعدين نفس الملف يتكتب بصيغة مكسورة
        // (زي كتابة اتقطعت أو قرص باظ).
        await store.SaveAsync(new AllamErp.Application.Abstractions.DocumentDraft(
            "invoice-77", "Invoice", "فاتورة", "{}", DateTime.UtcNow));
        var path = Directory.GetFiles(_folder, "*.draft.json").Single();
        await File.WriteAllTextAsync(path, "{ \"Key\": \"invoice-77\", \"Payload\": ");

        var draft = await store.GetAsync("invoice-77");

        draft.Should().BeNull("مفيش مسودة سليمة ترجع");

        var entry = logger.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning).Subject;
        entry.Message.Should().Contain("invoice-77", "السجل لازم يقول أي مسودة");
        entry.Error.Should().NotBeNull("الاستثناء نفسه بيتسجل، مش رسالة عامة");

        File.Exists(path).Should().BeTrue("الملف التالف مابيتحذفش — ممكن يتصلح أو يتقرا يدوي");
    }

    [Fact]
    public async Task مسودة_سليمة_بتترجع_من_غير_ما_يتسجل_أي_تحذير()
    {
        var logger = new CapturingLogger();
        var store = new FileDraftStore(_folder, logger);

        await store.SaveAsync(new AllamErp.Application.Abstractions.DocumentDraft(
            "invoice-88", "Invoice", "فاتورة", "{}", DateTime.UtcNow));

        var draft = await store.GetAsync("invoice-88");

        draft.Should().NotBeNull();
        draft!.Key.Should().Be("invoice-88");
        logger.Entries.Should().BeEmpty();
    }
}
