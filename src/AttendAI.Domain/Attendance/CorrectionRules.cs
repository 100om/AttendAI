using AttendAI.Domain.Common;

namespace AttendAI.Domain.Attendance;

public static class CorrectionRules
{
    public static void Validate(DateOnly workDate, DateTime? checkInUtc, DateTime? checkOutUtc, DateOnly today, DateTime nowUtc)
    {
        if (workDate > today)
            throw new DomainException("A correction cannot be requested for a future date.");
        if (checkInUtc is null && checkOutUtc is null)
            throw new DomainException("Provide a corrected check-in time, check-out time, or both.");
        if (checkInUtc > nowUtc || checkOutUtc > nowUtc)
            throw new DomainException("Corrected times cannot be in the future.");
        if (checkOutUtc <= checkInUtc)
            throw new DomainException("The corrected check-out must be after the corrected check-in.");

        // One day of slack either side covers time zones and overnight shifts.
        var earliest = workDate.AddDays(-1).ToDateTime(TimeOnly.MinValue);
        var latest = workDate.AddDays(2).ToDateTime(TimeOnly.MinValue);
        if (checkInUtc < earliest || checkInUtc >= latest || checkOutUtc < earliest || checkOutUtc >= latest)
            throw new DomainException("Corrected times must belong to the requested work date.");
    }
}
