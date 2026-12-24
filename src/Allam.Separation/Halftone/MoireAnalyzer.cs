namespace Allam.Separation.Halftone;

public sealed record MoireWarning(string First, string Second, double FirstAngle, double SecondAngle)
{
    public double Difference => AngleAssigner.AngularDistance(FirstAngle, SecondAngle);
}

public static class MoireAnalyzer
{
    public const double MinSafeDifference = 30.0;

    public static List<MoireWarning> Check(IEnumerable<(string Name, double Angle)> angles)
    {
        var list = angles.ToList();
        var warnings = new List<MoireWarning>();
        for (int i = 0; i < list.Count; i++)
            for (int j = i + 1; j < list.Count; j++)
            {
                double diff = AngleAssigner.AngularDistance(list[i].Angle, list[j].Angle);
                if (diff < MinSafeDifference)
                    warnings.Add(new MoireWarning(list[i].Name, list[j].Name, list[i].Angle, list[j].Angle));
            }
        return warnings;
    }
}
