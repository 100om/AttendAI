using System.ComponentModel.DataAnnotations;
using AttendAI.Application.Common;
using AttendAI.Domain.Attendance;

namespace AttendAI.Application.Attendance;

public enum AttendanceSort
{
    WorkDate,
    CheckIn,
    WorkedMinutes
}

public sealed record AttendanceQuery : PagedQuery
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public AttendanceStatus? Status { get; init; }
    public AttendanceSort SortBy { get; init; }
}

public sealed record SummaryQuery
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public Guid? DepartmentId { get; init; }
}

public sealed record AttendanceResponse(
    Guid Id,
    Guid EmployeeId,
    DateOnly WorkDate,
    DateTime? CheckInAt,
    DateTime? CheckOutAt,
    int WorkedMinutes,
    AttendanceStatus Status);

public sealed record StatusCount(Guid DepartmentId, string DepartmentName, AttendanceStatus Status, int Days, long WorkedMinutes);

/// <param name="AttendanceRate">Attended days as a percentage of all days except leave.</param>
public sealed record SummaryFigures(
    int Present, int Late, int HalfDay, int Absent, int MissingCheckout, int OnLeave, double WorkedHours, double AttendanceRate);

public sealed record DepartmentSummary(Guid DepartmentId, string DepartmentName, SummaryFigures Figures);

public sealed record SummaryResponse(DateOnly From, DateOnly To, SummaryFigures Total, IReadOnlyList<DepartmentSummary> Departments);

public sealed record CorrectionRequest(
    [Required] DateOnly? WorkDate,
    DateTimeOffset? CheckInAt,
    DateTimeOffset? CheckOutAt,
    [Required, MaxLength(1000)] string Reason);

public sealed record CorrectionResponse(
    Guid Id, DateOnly WorkDate, DateTime? CheckInAt, DateTime? CheckOutAt, string Reason, string Status);

public sealed record NewCorrection(
    Guid Id, Guid EmployeeId, Guid OrganizationId, DateOnly WorkDate, DateTime? CheckInAt, DateTime? CheckOutAt, string Reason, DateTime CreatedAt);

public sealed record OpenAttendance(AttendanceResponse Record, Shift Shift);

public interface IAttendanceRepository
{
    Task<string> GetTimeZoneAsync(Guid organizationId, CancellationToken ct);
    Task<Shift?> GetShiftAsync(Guid employeeId, DateOnly date, CancellationToken ct);

    /// <summary>The latest record checked in at or after <paramref name="since"/> and not checked out.</summary>
    Task<OpenAttendance?> GetOpenAsync(Guid employeeId, DateTime since, CancellationToken ct);

    /// <summary>Saves the record and its event. Returns false if the work date already has a record.</summary>
    Task<bool> CheckInAsync(AttendanceResponse record, Guid shiftId, CancellationToken ct);

    /// <summary>Saves the check-out and its event. Returns false if the record is already checked out.</summary>
    Task<bool> CheckOutAsync(AttendanceResponse record, CancellationToken ct);

    /// <param name="openSince">Records checked in before this and never checked out count as missing check-outs.</param>
    Task<PagedResult<AttendanceResponse>> ListAsync(Guid employeeId, AttendanceQuery query, DateTime openSince, CancellationToken ct);

    Task<IReadOnlyList<StatusCount>> CountAsync(
        Guid organizationId, Guid? departmentId, Guid? employeeId, DateOnly from, DateOnly to, DateTime openSince, CancellationToken ct);

    /// <summary>Returns false if the work date already has a pending correction.</summary>
    Task<bool> AddCorrectionAsync(NewCorrection correction, CancellationToken ct);
}
