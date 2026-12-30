namespace AttendAI.Application.Common;

public static class LocalTime
{
    public static DateTime FromUtc(DateTime utc, string timeZoneId) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.FindSystemTimeZoneById(timeZoneId));

    public static DateOnly Today(this TimeProvider clock, string timeZoneId) =>
        DateOnly.FromDateTime(FromUtc(clock.GetUtcNow().UtcDateTime, timeZoneId));
}
