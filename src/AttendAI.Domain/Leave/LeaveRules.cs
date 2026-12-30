using AttendAI.Domain.Common;

namespace AttendAI.Domain.Leave;

public static class LeaveRules
{
    public static bool IsWorkingDay(DateOnly date, IReadOnlySet<DateOnly> holidays) =>
        date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !holidays.Contains(date);

    public static void ValidatePeriod(DateOnly start, DateOnly end)
    {
        if (end < start)
            throw new DomainException("The leave end date cannot be before the start date.");
        if (start.Year != end.Year)
            throw new DomainException("Leave cannot span two calendar years. Submit one request per year.");
    }

    /// <summary>The working days in the period: weekends and holidays do not use up leave.</summary>
    public static IReadOnlyList<DateOnly> WorkingDays(DateOnly start, DateOnly end, IReadOnlySet<DateOnly> holidays)
    {
        ValidatePeriod(start, end);
        return Enumerable.Range(0, end.DayNumber - start.DayNumber + 1)
            .Select(start.AddDays)
            .Where(day => IsWorkingDay(day, holidays))
            .ToList();
    }

    public static void EnsureBalance(int requestedDays, int availableDays)
    {
        if (requestedDays == 0)
            throw new DomainException("The leave period contains no working days.");
        if (requestedDays > availableDays)
            throw new DomainException($"Insufficient leave balance: {requestedDays} requested, {availableDays} available.");
    }
}
