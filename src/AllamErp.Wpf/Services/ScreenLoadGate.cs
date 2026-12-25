namespace AllamErp.Wpf.Services;

/// <summary>
/// طابور تحميل واحد على مستوى البرنامج: أي تغيير في اختيار بيفتح تحميل في الخلفية بيتحط
/// في الطابور بدل ما يشتغل في نفس لحظة تحميل تاني على نفس الـDbContext
/// («A second operation was started on this context instance»).
/// المفتاح هو الشاشة نفسها (this) — شاشة واحدة بتعمل تحميل واحد في المرة.
/// </summary>
public static class ScreenLoadGate
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>بيحوّل عملية تحميل متولّدة من تغيير اختيار لطابور — الفشل بيتسجل ومش بيرمي.</summary>
    public static async Task EnqueueAsync(object owner, Func<Task> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        await Gate.WaitAsync().ConfigureAwait(true);
        try
        {
            await load().ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            UiTask.Report(exception, owner.GetType().Name);
        }
        finally
        {
            Gate.Release();
        }
    }
}
