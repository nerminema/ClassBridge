namespace ClassBridge.Client.Contracts;

// One slice of the overall performance bar, for example "Quizzes 82%".
public sealed class PerformancePart
{
    public string Name { get; set; } = string.Empty;
    public decimal Percent { get; set; }
    public string Detail { get; set; } = string.Empty;
}

// Overall performance in percent, with the slices it is made of. Percent is
// null when nothing has been marked or recorded yet.
public sealed class PerformanceSummary
{
    public decimal? Percent { get; set; }
    public List<PerformancePart> Parts { get; set; } = [];

    // The same figure from what was due before this month; null when there
    // is nothing to compare with.
    public decimal? PreviousPercent { get; set; }
}

public static class PerformanceRating
{
    public const string Excellent = "Excellent";
    public const string VeryGood = "Very good";
    public const string Good = "Good";
    public const string Fair = "Fair";
    public const string NeedsAttention = "Needs attention";

    // 85-100 excellent, 75-84 very good, 65-74 good, 55-64 fair (yellow),
    // 54 and below needs attention (red).
    public static string Label(decimal percent) => percent switch
    {
        >= 85m => Excellent,
        >= 75m => VeryGood,
        >= 65m => Good,
        >= 55m => Fair,
        _ => NeedsAttention
    };

    public static string Tone(decimal percent) => percent switch
    {
        >= 65m => "green",
        >= 55m => "yellow",
        _ => "red"
    };
}

// Overall performance: the average of the parts that have something in them.
// Missed work counts as 0, so a student who skips work does not look better
// than one who hands it in badly.
public static class PerformanceCalc
{
    public static PerformanceSummary Build(
        decimal? attendancePercent,
        IReadOnlyCollection<decimal> quizzes,
        IReadOnlyCollection<decimal> homework,
        IReadOnlyCollection<decimal> exercises)
    {
        var parts = new List<PerformancePart>();

        if (attendancePercent is { } attendance)
        {
            parts.Add(new PerformancePart
            {
                Name = "Attendance",
                Percent = Clamp(attendance),
                Detail = "Sessions attended"
            });
        }

        Add(parts, "Quizzes", quizzes, "quizzes marked or missed");
        Add(parts, "Homework", homework, "homework marked or missed");
        Add(parts, "Exercises", exercises, "exercises marked");

        return new PerformanceSummary
        {
            Parts = parts,
            Percent = parts.Count == 0 ? null : Math.Round(parts.Average(p => p.Percent), 1)
        };
    }

    private static void Add(List<PerformancePart> parts, string name, IReadOnlyCollection<decimal> values, string what)
    {
        if (values.Count == 0)
        {
            return;
        }

        parts.Add(new PerformancePart
        {
            Name = name,
            Percent = Math.Round(values.Average(Clamp), 1),
            Detail = $"{values.Count} {what}"
        });
    }

    private static decimal Clamp(decimal value) => Math.Min(100m, Math.Max(0m, value));
}
