using System.ComponentModel.DataAnnotations;
using AttendAI.Domain.Leave;

namespace AttendAI.Application.Leave;

public sealed record ApplyLeaveRequest(
    [Required] LeaveType? LeaveType,
    [Required] DateOnly? StartDate,
    [Required] DateOnly? EndDate,
    [Required, MaxLength(1000)] string Reason);

public sealed record LeaveResponse(
    Guid Id,
    Guid EmployeeId,
    LeaveType LeaveType,
    DateOnly StartDate,
    DateOnly EndDate,
    int Days,
    string Reason,
    LeaveStatus Status);

/// <summary>A leave request with the department that decides who may approve it.</summary>
public sealed record LeaveForApproval(LeaveResponse Leave, Guid DepartmentId);

public enum ApprovalOutcome
{
    Approved,
    NotPending,
    InsufficientBalance
}

public interface ILeaveRepository
{
    Task<IReadOnlySet<DateOnly>> GetHolidaysAsync(Guid organizationId, DateOnly from, DateOnly to, CancellationToken ct);

    /// <summary>Entitled days less used days and days in pending requests.</summary>
    Task<int> GetAvailableDaysAsync(Guid employeeId, LeaveType type, int year, CancellationToken ct);

    /// <summary>Returns false if the period overlaps another live request.</summary>
    Task<bool> AddAsync(LeaveResponse leave, Guid organizationId, DateTime createdAt, CancellationToken ct);

    Task<LeaveForApproval?> GetForApprovalAsync(Guid organizationId, Guid leaveId, CancellationToken ct);

    /// <summary>
    /// In one transaction: approves the request, deducts the balance, marks the working days as leave
    /// and writes the audit log.
    /// </summary>
    Task<ApprovalOutcome> ApproveAsync(
        LeaveResponse leave, Guid organizationId, Guid approverId, IReadOnlyList<DateOnly> workingDays, DateTime decidedAt, CancellationToken ct);
}
