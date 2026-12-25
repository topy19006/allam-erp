namespace Allam.Separation.Halftone;

/// <summary>
/// Safe screen angles: black 45, blue 75, pink 15, yellow 0, cream 30 (guide defaults), and
/// every other ink gets a free angle at least 30 degrees away from the ones already used.
/// </summary>
public static class AngleAssigner
{
    /// <summary>
    /// الزاوية القياسية للون: الأسود ٤٥ دايمًا، والألوان بتتوزّع على ١٥/٤٥/٧٥ بالتبادل
    /// بعيدًا عن الزوايا المستخدمة. دي الطريقة اللي بتشتغل بيها الورشة.
    /// </summary>
    public static double PresetForInk(string inkName, double luminance, IReadOnlyCollection<double> taken)
    {
        var name = inkName.ToLowerInvariant();
        bool isBlack = name.Contains("black") || name.Contains("charcoal") || luminance <= 0.12;
        if (isBlack) return HalftoneSettings.BlackAngle;

        foreach (var angle in HalftoneSettings.StandardAngles)
        {
            if (angle == HalftoneSettings.BlackAngle && taken.Contains(angle)) continue;
            if (taken.Any(t => AngularDistance(t, angle) < 1)) continue;
            return angle;
        }
        return ForInk(inkName, luminance, taken);
    }

    public static double ForInk(string inkName, double luminance, IReadOnlyCollection<double> taken)
    {
        var name = inkName.ToLowerInvariant();
        double? preferred = name switch
        {
            var n when n.Contains("black") || n.Contains("charcoal") => 45,
            var n when n.Contains("blue") || n.Contains("cyan") => 75,
            var n when n.Contains("pink") || n.Contains("magenta") || n.Contains("red") => 15,
            var n when n.Contains("yellow") => 0,
            var n when n.Contains("cream") => 30,
            _ => null,
        };

        // The guide's own defaults (yellow 0, pink 15, cream 30, black 45, blue 75) sit closer
        // than 30 degrees to each other; they win, and the moire warning reports the gap.
        if (preferred.HasValue)
            return preferred.Value;

        for (double a = 60; a < 180; a += 15)
        {
            if (!taken.Any(t => AngularDistance(t, a) < 30))
                return a;
        }

        // Everything is taken: pick the angle furthest from the closest used angle.
        double best = 0, bestGap = -1;
        for (double a = 0; a < 180; a += 5)
        {
            double gap = taken.Count == 0 ? 180 : taken.Min(t => AngularDistance(t, a));
            if (gap > bestGap) { bestGap = gap; best = a; }
        }
        return best;
    }

    /// <summary>
    /// طقم زوايا كامل لعدد شبلونات: الأسود ٤٥، وبعده أقرب الزوايا المضمونة (١٥/٧٥/٠/٣٠...)
    /// بشرط إن كل زاوية تبقى ٣٠° على الأقل بعيد عن اللي قبلها. لما عدد الألوان يزيد عن ٦
    /// (مستحيل فيزيائيًا: ١٨٠÷٦ = ٣٠) الزوايا بتتوزّع بالتساوي وأعلى فرق ممكن، والتحذير
    /// بيقول إن الفرق بقى أقل من ٣٠°.
    /// </summary>
    public static IReadOnlyList<double> SafeSet(int count, double blackAngle = HalftoneSettings.BlackAngle)
    {
        // السقف هو سقف المحرك نفسه (MaxChannels = ١٦)، مش ٨: كان بيسيب شبلونتين
        // من غير زاوية لو الطقم زاد عن ٨.
        count = Math.Clamp(count, 0, 16);
        var result = new List<double>(count);
        if (count == 0) return result;

        result.Add(((blackAngle % 180) + 180) % 180);

        double[] preferred = { 15, 75, 0, 30, 60, 105, 120, 150, 165 };
        foreach (var angle in preferred)
        {
            if (result.Count >= count) break;
            if (result.All(t => AngularDistance(t, angle) >= MinSafeGap)) result.Add(angle);
        }

        while (result.Count < count)
        {
            double best = 0, bestGap = -1;
            for (double a = 0; a < 180; a += 1)
            {
                double gap = result.Min(t => AngularDistance(t, a));
                if (gap > bestGap) { bestGap = gap; best = a; }
            }
            result.Add(best);
        }
        return result;
    }

    /// <summary>أصغر فرق بين أي زاويتين في الطقم — للتحذير من الموير.</summary>
    public static double MinimumGap(IEnumerable<double> angles)
    {
        var list = angles.ToList();
        if (list.Count < 2) return 180;
        double min = 180;
        for (int i = 0; i < list.Count; i++)
            for (int j = i + 1; j < list.Count; j++)
                min = Math.Min(min, AngularDistance(list[i], list[j]));
        return min;
    }

    /// <summary>Moves an angle to the nearest free angle at least 30 degrees away from every
    /// angle already used, so a manual carousel never prints two screens on close angles.</summary>
    public static double Spread(double preferred, IReadOnlyCollection<double> taken, double minGap = MinSafeGap)
    {
        if (taken.Count == 0 || taken.All(t => AngularDistance(t, preferred) >= minGap)) return preferred;

        for (int step = 1; step <= 12; step++)
        {
            foreach (var candidate in new[] { preferred + step * 15.0, preferred - step * 15.0 })
            {
                double a = ((candidate % 180) + 180) % 180;
                if (taken.All(t => AngularDistance(t, a) >= minGap)) return a;
            }
        }
        return preferred;
    }

    public const double MinSafeGap = 30.0;

    public static double AngularDistance(double a, double b)
    {
        double d = Math.Abs(a - b) % 180.0;
        return d > 90 ? 180 - d : d;
    }
}
