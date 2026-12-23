using AllamErp.Shared;

namespace AllamErp.Application.Services;

/// <summary>عملية اتحفظت ولسه في وقت التراجع عنها (بند ١٩٨).</summary>
public sealed record UndoEntry(string Title, DateTime At, Func<Task<Result>> Undo)
{
    public bool IsExpired(DateTime now, TimeSpan window) => now - At > window;
}

/// <summary>
/// تراجع عن آخر عملية حفظ/حذف في نفس الشاشة خلال ١٠ ثواني.
/// العملية بتسجل عنوانها وإجراء العكس، والزر «تراجع» بينفّذ العكس ويسجل في سجل النشاط.
/// </summary>
public sealed class UndoService
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    private readonly List<UndoEntry> _entries = new();
    private readonly object _gate = new();
    private readonly IClock _clock;

    public UndoService(IClock clock) => _clock = clock;

    public void Register(string title, Func<Task<Result>> undo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(undo);

        lock (_gate)
        {
            _entries.Insert(0, new UndoEntry(title, _clock.UtcNow, undo));
            if (_entries.Count > 20) _entries.RemoveRange(20, _entries.Count - 20);
        }
    }

    /// <summary>آخر عملية لسه في وقت التراجع — الواجهة بتظهر الزرار على أساسها.</summary>
    public UndoEntry? Peek()
    {
        lock (_gate)
        {
            Purge();
            return _entries.FirstOrDefault();
        }
    }

    public bool CanUndo => Peek() is not null;

    public string? Label => Peek()?.Title;

    public async Task<Result> UndoLastAsync(CancellationToken cancellationToken = default)
    {
        UndoEntry? entry;
        lock (_gate)
        {
            Purge();
            entry = _entries.FirstOrDefault();
            if (entry is null)
                return Result.Failure(new Error("undo.none", "مفيش عملية في وقت التراجع — المهلة ١٠ ثواني"));
            _entries.Remove(entry);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await entry.Undo();
    }

    private void Purge()
    {
        var now = _clock.UtcNow;
        _entries.RemoveAll(entry => entry.IsExpired(now, Window));
    }
}
