using AttendAI.Application.Common;
using AttendAI.Domain.Leave;
using Microsoft.Extensions.Logging;

namespace AttendAI.Application.Leave;

public sealed class LeaveService(ILeaveRepository repository, TimeProvider clock, ILogger<LeaveService> logger)
{
    public async Task<LeaveResponse> ApplyAsync(CurrentUser user, ApplyLeaveRequest request, CancellationToken ct)
    {
        if (request is not { LeaveType: { } type, StartDate: { } start, EndDate: { } end })
            throw new AppException(ErrorKind.Validation, "Leave type, start date and end date are required.");

        LeaveRules.ValidatePeriod(start, end);
        var holidays = await repository.GetHolidaysAsync(user.OrganizationId, start, end, ct);
        var days = LeaveRules.WorkingDays(start, end, holidays).Count;
        LeaveRules.EnsureBalance(days, await repository.GetAvailableDaysAsync(user.EmployeeId, type, start.Year, ct));

        var leave = new LeaveResponse(
            Guid.CreateVersion7(), user.EmployeeId, type, start, end, days, request.Reason.Trim(), LeaveStatus.Pending);
        if (!await repository.AddAsync(leave, user.OrganizationId, clock.GetUtcNow().UtcDateTime, ct))
            throw new AppException(ErrorKind.Conflict, "This period overlaps another leave request.");

        logger.LogInformation("Leave {LeaveId} requested by {EmployeeId}", leave.Id, user.EmployeeId);
        return leave;
    }

    public async Task<LeaveResponse> ApproveAsync(CurrentUser user, Guid leaveId, CancellationToken ct)
    {
        var found = await repository.GetForApprovalAsync(user.OrganizationId, leaveId, ct)
            ?? throw new AppException(ErrorKind.NotFound, "Leave request not found.");
        var leave = found.Leave;

        if (!user.Oversees(user.OrganizationId, found.DepartmentId))
            throw new AppException(ErrorKind.Forbidden, "You cannot approve leave for this employee.");
        if (leave.EmployeeId == user.EmployeeId)
            throw new AppException(ErrorKind.Forbidden, "You cannot approve your own leave.");

        var holidays = await repository.GetHolidaysAsync(user.OrganizationId, leave.StartDate, leave.EndDate, ct);
        var outcome = await repository.ApproveAsync(
            leave, user.OrganizationId, user.EmployeeId,
            LeaveRules.WorkingDays(leave.StartDate, leave.EndDate, holidays),
            clock.GetUtcNow().UtcDateTime, ct);

        switch (outcome)
        {
            case ApprovalOutcome.NotPending:
                throw new AppException(ErrorKind.Conflict, "This leave request has already been decided.");
            case ApprovalOutcome.InsufficientBalance:
                throw new AppException(ErrorKind.Conflict, "The employee no longer has enough leave balance.");
        }

        logger.LogInformation("Leave {LeaveId} approved by {ApproverId}", leaveId, user.EmployeeId);
        return leave with { Status = LeaveStatus.Approved };
    }
}
