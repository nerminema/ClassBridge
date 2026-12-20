using System.Globalization;

namespace ClassBridge.Client.Services;

// Reports cover a day, a week, a month or any date range. A report with no end
// date is a whole calendar month starting on the first (the original reports).
public static class ReportPeriod
{
    public const int MaxDays = 366;

    public static string Label(DateOnly start, DateOnly? end)
    {
        var culture = CultureInfo.InvariantCulture;
        if (end is not { } last) return start.ToString("MMMM yyyy", culture);
        if (last == start) return start.ToString("d MMM yyyy", culture);
        return start.Year == last.Year
            ? $"{start.ToString("d MMM", culture)} – {last.ToString("d MMM yyyy", culture)}"
            : $"{start.ToString("d MMM yyyy", culture)} – {last.ToString("d MMM yyyy", culture)}";
    }

    // Monday to Sunday of the week that contains the date.
    public static (DateOnly Start, DateOnly End) WeekOf(DateOnly day)
    {
        var offset = ((int)day.DayOfWeek + 6) % 7;
        var monday = day.AddDays(-offset);
        return (monday, monday.AddDays(6));
    }
}
