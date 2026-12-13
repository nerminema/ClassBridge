namespace ClassBridge.Client.Services;

// Legacy screens default to Cairo. Scoped conversions never mutate a shared zone.
public static class WorkspaceTime
{
    public const string DefaultId = "Africa/Cairo";
    public static readonly string[] Supported = [DefaultId, "Asia/Riyadh", "Asia/Dubai",
        "Asia/Amman", "Asia/Beirut", "Asia/Kuwait", "Asia/Qatar", "Africa/Casablanca",
        "Europe/London", "Europe/Paris", "America/New_York", "America/Chicago",
        "America/Los_Angeles", "America/Toronto", "UTC"];
    private static readonly TimeZoneInfo Cairo = Resolve();
    private static TimeZoneInfo Zone(string id) => id == DefaultId ? Cairo : TimeZoneInfo.FindSystemTimeZoneById(id);

    public static DateTime ToLocal(DateTime utc, string id = DefaultId)
    {
        return TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(utc, DateTimeKind.Utc),
            Zone(id));
    }

    // "2026-12-11 14:30" in workspace (Cairo) time, as the quiz pages show it.
    public static string Format(DateTime utc, string id = DefaultId) =>
        ToLocal(utc, id).ToString(
            "yyyy-MM-dd HH:mm",
            System.Globalization.CultureInfo.InvariantCulture);

    public static DateTime ToUtc(DateTime local, string id = DefaultId)
    {
        var zone = Zone(id);
        var unspecified = DateTime.SpecifyKind(
            local,
            DateTimeKind.Unspecified);

        // Skip the hour that does not exist when clocks move forward.
        if (zone.IsInvalidTime(unspecified))
        {
            unspecified = unspecified.AddHours(1);
        }

        return TimeZoneInfo.ConvertTimeToUtc(unspecified, zone);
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