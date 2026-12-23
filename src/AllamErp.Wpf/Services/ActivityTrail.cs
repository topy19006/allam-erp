using System.Collections.Concurrent;
using AllamErp.Application.Abstractions;

namespace AllamErp.Wpf.Services;

/// <summary>
/// آخر خطوات المستخدم (بند ١٧٣): حلقة صغيرة في الذاكرة بتتكتب مع كل تنقل وكل حفظ،
/// وملف «في مشكلة» بياخد آخر ٢٠ خطوة عشان الدعم يعرف إيه اللي حصل قبل المشكلة.
/// </summary>
public sealed class ActivityTrail : IActivityTrail
{
    private const int Capacity = 50;
    private readonly ConcurrentQueue<string> _steps = new();

    public void Record(string step)
    {
        if (string.IsNullOrWhiteSpace(step)) return;
        _steps.Enqueue($"{DateTime.Now:HH:mm:ss} · {step}");
        while (_steps.Count > Capacity) _steps.TryDequeue(out _);
    }

    public IReadOnlyList<string> Recent(int count = 20) => _steps.Reverse().Take(count).Reverse().ToList();

    public void Clear()
    {
        while (_steps.TryDequeue(out _)) { }
    }
}
