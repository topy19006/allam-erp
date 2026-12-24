namespace Allam.Separation.Core;

/// <summary>
/// ميزانية الذاكرة اتعدّت. استثناء واضح للمستخدم بدل ما النظام يرمي OutOfMemoryException
/// بعد ما الجهاز يعلّق، أو الأسوأ: العملية تتقتل من غير رسالة.
/// </summary>
public sealed class SeparationMemoryBudgetException : InvalidOperationException
{
    public SeparationMemoryBudgetException(string stage, long limitBytes, long usedBytes, long requestedBytes)
        : base(BuildMessage(stage, limitBytes, usedBytes, requestedBytes))
    {
        Stage = stage;
        LimitBytes = limitBytes;
        UsedBytes = usedBytes;
        RequestedBytes = requestedBytes;
    }

    /// <summary>المرحلة اللي كان المحرك فيها لما السقف اتعدّى (فصل، أرضية، تخويش…).</summary>
    public string Stage { get; }
    public long LimitBytes { get; }
    public long UsedBytes { get; }
    public long RequestedBytes { get; }

    private static string BuildMessage(string stage, long limitBytes, long usedBytes, long requestedBytes)
    {
        long needed = Math.Max(usedBytes + requestedBytes, requestedBytes);
        string advise = limitBytes > 0 && needed > limitBytes * 2
            ? "التصميم أكبر من الجهاز ده بكتير — صغّر التصميم أو اشتغل عليه على جهاز بذاكرة أكبر."
            : "صغّر مقاس التصميم، أو ارفع ميزانية الذاكرة لو الجهاز يستحمل.";
        return $"ميزانية الذاكرة اتعدّت في مرحلة «{stage}»: التصميم محتاج {Megabytes(needed)} ميجا " +
               $"والسقف {Megabytes(limitBytes)} ميجا (مستخدم {Megabytes(usedBytes)} + طالب {Megabytes(requestedBytes)}). {advise}";
    }

    private static string Megabytes(long bytes) => (bytes / (1024.0 * 1024.0)).ToString("0");
}

/// <summary>
/// عدّاد ذاكرة داخلي لمحرك الفصل. كل بافر كبير (الصورة، فهرس الألوان، ماسك قناة، شبكة تحويل
/// المسافة) بيتحجز قبل ما يتعمل، ولو مجموع المحجوز عدّى السقف المحرك بيوقف برسالة واضحة
/// قبل ما يلمس الذاكرة — فالنتيجة استثناء مفهوم، مش OOM من النظام.
///
/// السقف: <see cref="ForMegabytes"/> بالرقم الصريح، أو 0 = المتاح فعليًا على الجهاز من
/// <see cref="GC.GetGCMemoryInfo"/>.
/// </summary>
public sealed class MemoryBudget
{
    public const long Megabyte = 1024L * 1024L;

    /// <summary>
    /// معامل أمان على كل حجز: الماسكات المؤقتة بتتبدل فبتفضل في الذاكرة العملية لحد ما الـGC
    /// يجمعها، ومساحة عمل الـGC نفسها مابتنحسبش. القياس على المحرك ده (٤ / ٨ / ١٢ / ١٦ / ٢١
    /// مليون بكسل) طلع الذروة الحقيقية = ١.٤٣–١.٥٥ × المحجوز، فبنحجز ١.٥ من الأول.
    /// </summary>
    public const double HeadroomFactor = 1.5;

    private readonly long _limitBytes;
    private readonly long _baselineBytes;
    private long _usedBytes;
    private long _peakBytes;
    private long _measuredPeakBytes;

    private MemoryBudget(long limitBytes)
    {
        _limitBytes = limitBytes;
        // ذاكرة البرنامج قبل ما الفصل يبدأ — كل قياس بيتحسب فرق عنها، فحاجات البرنامج
        // التانية (الواجهة، قاعدة البيانات) ما بتتحسبش على التصميم.
        _baselineBytes = GC.GetTotalMemory(false);
    }

    /// <summary>ميزانية من رقم صريح بالميجا؛ 0 = المتاح على الجهاز.</summary>
    public static MemoryBudget ForMegabytes(int megabytes) =>
        new(megabytes > 0 ? megabytes * Megabyte : MachineAvailableBytes());

    /// <summary>المتاح فعليًا للعملية من <see cref="GC.GetGCMemoryInfo"/>. 0 = النظام مش بيقول.</summary>
    public static long MachineAvailableBytes()
    {
        long available = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return available > 0 ? available : 0;
    }

    /// <summary>السقف بالبايت. 0 = مفيش سقف معلن (النظام مش بيقول المتاح).</summary>
    public long LimitBytes => _limitBytes;
    public bool IsUnlimited => _limitBytes <= 0;
    public long UsedBytes => Interlocked.Read(ref _usedBytes);
    public long PeakBytes => Interlocked.Read(ref _peakBytes);

    /// <summary>أعلى ذاكرة مُدارة شافها الـGC من أول إنشاء الميزانية — للعرض والتشخيص بس،
    /// مش هي اللي بترمي الاستثناء (دي بتتحرك مع الجمع اللي لسه ما اتعملش).</summary>
    public long MeasuredPeakBytes => Interlocked.Read(ref _measuredPeakBytes);

    /// <summary>الذاكرة المُدارة الحالية زيادة على بداية الفصل.</summary>
    public long MeasuredBytes => Math.Max(0, GC.GetTotalMemory(false) - _baselineBytes);

    /// <summary>
    /// فحص فعلي بعد مرحلة كبيرة: لو الذاكرة الحقيقية عدّت السقف بنرمي برسالة واضحة.
    /// الجمع في .NET ما بيجمعش من نفسه إلا تحت ضغط، فالرقم الخام ممكن يبقى جمع ميت —
    /// عشان كده قبل ما نرمي بنعمل جمع كامل ونقيس تاني. لو لسه فوق السقف يبقى استهلاك حقيقي.
    /// </summary>
    /// <summary>
    /// بيقرا الذاكرة المُدارة ويحدّث القمة — **تشخيص بس، مش بيرمي**. الحجز (Reserve) هو اللي
    /// بيحكم، لأن قياس الـGC بيتحرك مع جمع الميت فالنتيجة كانت مش حتمية: نفس التصميم بنفس
    /// الميزانية يطلع مرة استثناء ومرة لأ.
    /// </summary>
    public void Check(string stage) => Sample();

    /// <summary>آخر مرحلة عدّت السقف (تشخيص — المحرك ما بيرميش استثناء ذاكرة).</summary>
    public string? OverBudgetStage { get; private set; }

    /// <summary>true لو أي مرحلة عدّت السقف. المحرك بيخفّض الجودة قبلها، وده للسجل بس.</summary>
    public bool OverBudget => OverBudgetStage is not null;

    /// <summary>
    /// يحجز مساحة لبافر هيتم عمله. **ما بيرميش**: لو السقف اتعدّى بيسجّل المرحلة ويكمّل —
    /// المحرك بيخفّض الجودة من نفسه قبل التخصيص (شوف Separate)، والمستخدم ما بيشوفش استثناء.
    /// </summary>
    public void Reserve(long bytes, string stage)
    {
        if (bytes <= 0) return;
        long used = Interlocked.Add(ref _usedBytes, Charge(bytes));
        UpdatePeak(used);
        if (!IsUnlimited && used > _limitBytes) OverBudgetStage ??= stage;
    }

    /// <summary>زي <see cref="Reserve"/> بس بترجع false بدل ما تحجز — للخطوات اللي ممكن تتخطى.</summary>
    public bool TryReserve(long bytes, string stage)
    {
        if (bytes <= 0) return true;
        long charged = Charge(bytes);
        long used = Interlocked.Add(ref _usedBytes, charged);
        if (!IsUnlimited && used > _limitBytes)
        {
            Interlocked.Add(ref _usedBytes, -charged);
            return false;
        }
        UpdatePeak(used);
        return true;
    }

    /// <summary>زي <see cref="Reserve"/> بس بترجع false بدل ما ترمي — للخطوات اللي ممكن تتخطى.</summary>
    public bool TryReserve(long bytes, string stage)
    {
        if (bytes <= 0) return true;
        long charged = Charge(bytes);
        long used = Interlocked.Add(ref _usedBytes, charged);
        if (!IsUnlimited && used > _limitBytes)
        {
            Interlocked.Add(ref _usedBytes, -charged);
            return false;
        }
        UpdatePeak(used);
        return true;
    }

    /// <summary>يفك حجز بافر خلص شغله (المؤقتات).</summary>
    public void Release(long bytes)
    {
        if (bytes <= 0) return;
        Interlocked.Add(ref _usedBytes, -Charge(bytes));
    }

    /// <summary>البايتات اللي بتتحجز فعليًا مقابل بافر بالحجم ده.</summary>
    public static long Charge(long bytes) => bytes + bytes / 2;

    /// <summary>حجز مؤقت بيرجع نفسه لما يتقفل — للمؤقتات في مرحلة واحدة.</summary>
    public IDisposable Scope(long bytes, string stage)
    {
        Reserve(bytes, stage);
        return new Reservation(this, bytes);
    }

    /// <summary>يقرأ الذاكرة المُدارة الحالية ويحدّث القمة (للتقرير). ما بيرميش.</summary>
    public void Sample()
    {
        long measured = MeasuredBytes;
        long peak = Interlocked.Read(ref _measuredPeakBytes);
        while (measured > peak)
        {
            long seen = Interlocked.CompareExchange(ref _measuredPeakBytes, measured, peak);
            if (seen == peak) break;
            peak = seen;
        }
    }

    private void UpdatePeak(long used)
    {
        long peak = Interlocked.Read(ref _peakBytes);
        while (used > peak)
        {
            long seen = Interlocked.CompareExchange(ref _peakBytes, used, peak);
            if (seen == peak) break;
            peak = seen;
        }
    }

    private sealed class Reservation : IDisposable
    {
        private MemoryBudget? _budget;
        private readonly long _bytes;

        public Reservation(MemoryBudget budget, long bytes)
        {
            _budget = budget;
            _bytes = bytes;
        }

        public void Dispose()
        {
            _budget?.Release(_bytes);
            _budget = null;
        }
    }
}

/// <summary>استهلاك الذاكرة الفعلي لجلسة فصل — بيتعرض في الواجهة وفي تقرير القياس.</summary>
public readonly record struct MemoryBudgetUsage(long LimitBytes, long PeakBytes, long MeasuredPeakBytes)
{
    public bool IsUnlimited => LimitBytes <= 0;
    public double PeakMegabytes => PeakBytes / (double)MemoryBudget.Megabyte;
    public double LimitMegabytes => LimitBytes / (double)MemoryBudget.Megabyte;
}
