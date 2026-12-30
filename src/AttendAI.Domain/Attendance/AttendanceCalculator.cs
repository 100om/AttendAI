using AttendAI.Domain.Common;

namespace AttendAI.Domain.Attendance;

public static class AttendanceCalculator
{
    /// <summary>
    /// How long a check-in stays open. After this, a record without a check-out is a missing check-out.
    /// </summary>
    public static readonly TimeSpan OpenSessionLimit = TimeSpan.FromHours(20);

    public static AttendanceStatus StatusAtCheckIn(Shift shift, DateOnly workDate, DateTime localCheckIn) =>
        localCheckIn > shift.GetStart(workDate).AddMinutes(shift.GraceMinutes)
            ? AttendanceStatus.Late
            : AttendanceStatus.Present;

    /// <summary>Too few worked minutes makes a half day, whether or not the employee was late.</summary>
    public static AttendanceStatus StatusAtCheckOut(Shift shift, AttendanceStatus checkInStatus, int workedMinutes) =>
        workedMinutes < shift.HalfDayMinutes ? AttendanceStatus.HalfDay : checkInStatus;

    public static int WorkedMinutes(DateTime checkInUtc, DateTime checkOutUtc)
    {
        if (checkOutUtc < checkInUtc)
            throw new DomainException("Check-out cannot be before check-in.");

        return (int)(checkOutUtc - checkInUtc).TotalMinutes;
    }
}
