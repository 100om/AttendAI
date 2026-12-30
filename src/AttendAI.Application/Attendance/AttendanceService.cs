using AttendAI.Application.Common;
using AttendAI.Application.Employees;
using AttendAI.Domain.Attendance;
using Microsoft.Extensions.Logging;

namespace AttendAI.Application.Attendance;

public sealed class AttendanceService(
    IAttendanceRepository repository,
    EmployeeService employees,
    TimeProvider clock,
    ILogger<AttendanceService> logger)
{
    private const int MaxSummaryDays = 366;

    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;
    private DateTime OpenSince => UtcNow - AttendanceCalculator.OpenSessionLimit;

    public async Task<AttendanceResponse> CheckInAsync(CurrentUser user, CancellationToken ct)
    {
        var now = UtcNow;
        if (await repository.GetOpenAsync(user.EmployeeId, OpenSince, ct) is not null)
            throw new AppException(ErrorKind.Conflict, "You are already checked in.");

        var localNow = LocalTime.FromUtc(now, await repository.GetTimeZoneAsync(user.OrganizationId, ct));
        var (shift, workDate) = await FindShiftAsync(user.EmployeeId, localNow, ct);

        var record = new AttendanceResponse(
            Guid.CreateVersion7(), user.EmployeeId, workDate, now, null, 0,
            AttendanceCalculator.StatusAtCheckIn(shift, workDate, localNow));

        if (!await repository.CheckInAsync(record, shift.Id, ct))
            throw new AppException(ErrorKind.Conflict, $"Attendance for {workDate:yyyy-MM-dd} is already recorded.");

        logger.LogInformation("Employee {EmployeeId} checked in for {WorkDate} as {Status}", user.EmployeeId, workDate, record.Status);
        return record;
    }

    public async Task<AttendanceResponse> CheckOutAsync(CurrentUser user, CancellationToken ct)
    {
        var now = UtcNow;
        var open = await repository.GetOpenAsync(user.EmployeeId, OpenSince, ct)
            ?? throw new AppException(ErrorKind.Conflict, "You are not checked in.");

        var worked = AttendanceCalculator.WorkedMinutes(open.Record.CheckInAt!.Value, now);
        var record = open.Record with
        {
            CheckOutAt = now,
            WorkedMinutes = worked,
            Status = AttendanceCalculator.StatusAtCheckOut(open.Shift, open.Record.Status, worked)
        };

        if (!await repository.CheckOutAsync(record, ct))
            throw new AppException(ErrorKind.Conflict, "You are already checked out.");

        logger.LogInformation("Employee {EmployeeId} checked out for {WorkDate} as {Status}", user.EmployeeId, record.WorkDate, record.Status);
        return record;
    }

    public async Task<PagedResult<AttendanceResponse>> ListAsync(
        CurrentUser user, Guid employeeId, AttendanceQuery query, CancellationToken ct)
    {
        if (query.To < query.From)
            throw new AppException(ErrorKind.Validation, "'to' cannot be before 'from'.");

        await employees.GetAsync(user, employeeId, ct); // checks existence and access
        return await repository.ListAsync(employeeId, query, OpenSince, ct);
    }

    /// <summary>
    /// Admins see the organization, managers their department and employees only themselves.
    /// The default period is the current month to date.
    /// </summary>
    public async Task<SummaryResponse> SummarizeAsync(CurrentUser user, SummaryQuery query, CancellationToken ct)
    {
        var today = clock.Today(await repository.GetTimeZoneAsync(user.OrganizationId, ct));
        var to = query.To ?? today;
        var from = query.From ?? new DateOnly(to.Year, to.Month, 1);
        if (to < from)
            throw new AppException(ErrorKind.Validation, "'to' cannot be before 'from'.");
        if (to.DayNumber - from.DayNumber >= MaxSummaryDays)
            throw new AppException(ErrorKind.Validation, $"A summary can cover at most {MaxSummaryDays} days.");

        var selfOnly = !user.IsAdmin && !user.IsManager && query.DepartmentId is null;
        var department = selfOnly ? null : user.ResolveDepartmentScope(query.DepartmentId);
        var counts = await repository.CountAsync(
            user.OrganizationId, department, selfOnly ? user.EmployeeId : null, from, to, OpenSince, ct);

        var departments = counts
            .GroupBy(c => (c.DepartmentId, c.DepartmentName))
            .OrderBy(g => g.Key.DepartmentName, StringComparer.Ordinal)
            .Select(g => new DepartmentSummary(g.Key.DepartmentId, g.Key.DepartmentName, ToFigures(g)))
            .ToList();
        return new SummaryResponse(from, to, ToFigures(counts), departments);
    }

    public async Task<CorrectionResponse> RequestCorrectionAsync(CurrentUser user, CorrectionRequest request, CancellationToken ct)
    {
        var workDate = request.WorkDate ?? throw new AppException(ErrorKind.Validation, "A work date is required.");
        var today = clock.Today(await repository.GetTimeZoneAsync(user.OrganizationId, ct));
        var checkIn = request.CheckInAt?.UtcDateTime;
        var checkOut = request.CheckOutAt?.UtcDateTime;
        CorrectionRules.Validate(workDate, checkIn, checkOut, today, UtcNow);

        var correction = new NewCorrection(
            Guid.CreateVersion7(), user.EmployeeId, user.OrganizationId, workDate, checkIn, checkOut, request.Reason.Trim(), UtcNow);
        if (!await repository.AddCorrectionAsync(correction, ct))
            throw new AppException(ErrorKind.Conflict, "A correction for this date is already pending.");

        logger.LogInformation("Correction {CorrectionId} requested by {EmployeeId}", correction.Id, user.EmployeeId);
        return new CorrectionResponse(correction.Id, workDate, checkIn, checkOut, correction.Reason, "Pending");
    }

    /// <summary>After midnight the active shift may be the overnight one that started yesterday.</summary>
    private async Task<(Shift Shift, DateOnly WorkDate)> FindShiftAsync(Guid employeeId, DateTime localNow, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(localNow);
        var yesterday = today.AddDays(-1);

        var previous = await repository.GetShiftAsync(employeeId, yesterday, ct);
        if (previous is not null && previous.GetWorkDate(localNow) == yesterday)
            return (previous, yesterday);

        var current = await repository.GetShiftAsync(employeeId, today, ct)
            ?? throw new AppException(ErrorKind.Conflict, "You have no shift assigned for today.");
        return (current, today);
    }

    private static SummaryFigures ToFigures(IEnumerable<StatusCount> counts)
    {
        var rows = counts.ToList();
        int Days(AttendanceStatus status) => rows.Where(r => r.Status == status).Sum(r => r.Days);

        var absent = Days(AttendanceStatus.Absent);
        var onLeave = Days(AttendanceStatus.OnLeave);
        var expected = rows.Sum(r => r.Days) - onLeave;
        return new SummaryFigures(
            Days(AttendanceStatus.Present),
            Days(AttendanceStatus.Late),
            Days(AttendanceStatus.HalfDay),
            absent,
            Days(AttendanceStatus.MissingCheckout),
            onLeave,
            Math.Round(rows.Sum(r => r.WorkedMinutes) / 60.0, 1),
            expected == 0 ? 0 : Math.Round(100.0 * (expected - absent) / expected, 1));
    }
}
