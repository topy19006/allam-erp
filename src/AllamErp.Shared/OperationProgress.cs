namespace AllamErp.Shared;

/// <summary>
/// تقدّم عملية طويلة (بند ٧٨): نسبة + رسالة + إمكانية إلغاء.
/// العمليات الطويلة (استيراد إكسل، تصدير كبير، نسخة احتياطية) بتقرير كل دفعة،
/// والمستخدم بيشوف الشريط ويقدر يلغي في أي لحظة.
/// </summary>
public sealed record OperationProgress(int Percent, string Message, int Done = 0, int Total = 0)
{
    public static OperationProgress Start(string message) => new(0, message);

    public static OperationProgress Of(int done, int total, string message)
    {
        var percent = total <= 0 ? 0 : (int)Math.Round(done * 100d / total);
        return new OperationProgress(Math.Clamp(percent, 0, 100), message, done, total);
    }

    public bool IsComplete => Percent >= 100;
}

/// <summary>تقرير تقدّم بسيط بيتنفذ على أي ثريد (مش محتاج SynchronizationContext).</summary>
public sealed class ProgressSink : IProgress<OperationProgress>
{
    private readonly Action<OperationProgress> _handler;

    public ProgressSink(Action<OperationProgress> handler) => _handler = handler;

    public OperationProgress Last { get; private set; } = OperationProgress.Start(string.Empty);

    public void Report(OperationProgress value)
    {
        Last = value;
        _handler(value);
    }
}
