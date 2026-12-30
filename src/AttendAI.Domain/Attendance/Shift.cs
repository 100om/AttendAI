namespace AttendAI.Domain.Attendance;

/// <summary>
/// A shift in the organization's local time. A shift whose end is not after its start runs overnight.
/// </summary>
public sealed record Shift(
    Guid Id,
    string Name,
    TimeOnly StartTime,
    TimeOnly EndTime,
    int GraceMinutes,
    int HalfDayMinutes)
{
    public bool IsOvernight => EndTime <= StartTime;

    /// <summary>
    /// The work date is the local date on which the shift starts. For an overnight shift, times before
    /// the midpoint of the off-duty gap still belong to the shift that started the previous day.
    /// </summary>
    public DateOnly GetWorkDate(DateTime localTime)
    {
        var date = DateOnly.FromDateTime(localTime);
        if (!IsOvernight)
            return date;

        var offDuty = StartTime.ToTimeSpan() - EndTime.ToTimeSpan();
        var boundary = EndTime.ToTimeSpan() + offDuty / 2;
        return localTime.TimeOfDay < boundary ? date.AddDays(-1) : date;
    }

    public DateTime GetStart(DateOnly workDate) => workDate.ToDateTime(StartTime);
}
