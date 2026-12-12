namespace ClassBridge.Client.Services;

// Temporary: fixed to Cairo until workspace time zone settings exist.
public static class WorkspaceTime
{
    private static readonly TimeZoneInfo Zone = Resolve();

    public static DateTime ToLocal(DateTime utc)
    {
        return TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(utc, DateTimeKind.Utc),
            Zone);
    }

    // "2026-12-11 14:30" in workspace (Cairo) time, as the quiz pages show it.
    public static string Format(DateTime utc) =>
        ToLocal(utc).ToString(
            "yyyy-MM-dd HH:mm",
            System.Globalization.CultureInfo.InvariantCulture);

    public static DateTime ToUtc(DateTime local)
    {
        var unspecified = DateTime.SpecifyKind(
            local,
            DateTimeKind.Unspecified);

        // Skip the hour that does not exist when clocks move forward.
        if (Zone.IsInvalidTime(unspecified))
        {
            unspecified = unspecified.AddHours(1);
        }

        return TimeZoneInfo.ConvertTimeToUtc(unspecified, Zone);
    }

    private static TimeZoneInfo Resolve()
    {
        foreach (var id in new[] { "Africa/Cairo", "Egypt Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone(
            "Cairo",
            TimeSpan.FromHours(2),
            "Cairo",
            "Cairo");
    }
}