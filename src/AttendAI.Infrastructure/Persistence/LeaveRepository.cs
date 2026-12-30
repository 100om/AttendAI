using AttendAI.Application.Leave;
using AttendAI.Domain.Leave;
using Dapper;
using Npgsql;

namespace AttendAI.Infrastructure.Persistence;

internal sealed class LeaveRepository(NpgsqlDataSource dataSource) : ILeaveRepository
{
    public async Task<IReadOnlySet<DateOnly>> GetHolidaysAsync(Guid organizationId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var dates = await connection.QueryAsync<DateOnly>(new CommandDefinition(
            "SELECT holiday_date FROM holidays WHERE organization_id = @organizationId AND holiday_date BETWEEN @from AND @to",
            new { organizationId, from, to }, cancellationToken: ct));
        return dates.ToHashSet();
    }

    public async Task<int> GetAvailableDaysAsync(Guid employeeId, LeaveType type, int year, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<int>(new CommandDefinition(
            """
            SELECT b.entitled_days - b.used_days - COALESCE((
                SELECT sum(l.days)::int FROM leave_requests l
                WHERE l.employee_id = b.employee_id AND l.leave_type = b.leave_type
                  AND l.status = 'Pending' AND extract(year FROM l.start_date) = b.year), 0)
            FROM leave_balances b
            WHERE b.employee_id = @employeeId AND b.leave_type = @type AND b.year = @year
            """,
            new { employeeId, type = type.ToString(), year }, cancellationToken: ct));
    }

    public async Task<bool> AddAsync(LeaveResponse leave, Guid organizationId, DateTime createdAt, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        try
        {
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO leave_requests (id, employee_id, leave_type, start_date, end_date, days, reason, status, created_at)
                VALUES (@Id, @EmployeeId, @type, @StartDate, @EndDate, @Days, @Reason, 'Pending', @createdAt)
                """,
                new
                {
                    leave.Id, leave.EmployeeId, type = leave.LeaveType.ToString(), leave.StartDate, leave.EndDate,
                    leave.Days, leave.Reason, createdAt
                },
                transaction, cancellationToken: ct));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ExclusionViolation)
        {
            return false;
        }

        await AuditLog.WriteAsync(
            transaction, organizationId, leave.EmployeeId, "LeaveRequested", "LeaveRequest", leave.Id, createdAt, ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<LeaveForApproval?> GetForApprovalAsync(Guid organizationId, Guid leaveId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<LeaveResponse, Guid, LeaveForApproval>(new CommandDefinition(
            """
            SELECT l.id, l.employee_id, l.leave_type, l.start_date, l.end_date, l.days, l.reason, l.status, e.department_id
            FROM leave_requests l JOIN employees e ON e.id = l.employee_id
            WHERE l.id = @leaveId AND e.organization_id = @organizationId
            """,
            new { leaveId, organizationId }, cancellationToken: ct),
            (leave, departmentId) => new LeaveForApproval(leave, departmentId),
            splitOn: "department_id");
        return rows.SingleOrDefault();
    }

    public async Task<ApprovalOutcome> ApproveAsync(
        LeaveResponse leave, Guid organizationId, Guid approverId, IReadOnlyList<DateOnly> workingDays, DateTime decidedAt, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        // The status condition makes concurrent approvals safe: only one of them updates the row.
        var approved = await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE leave_requests SET status = 'Approved', decided_by = @approverId, decided_at = @decidedAt
            WHERE id = @Id AND status = 'Pending'
            """,
            new { leave.Id, approverId, decidedAt }, transaction, cancellationToken: ct));
        if (approved == 0)
            return ApprovalOutcome.NotPending;

        var deducted = await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE leave_balances SET used_days = used_days + @Days
            WHERE employee_id = @EmployeeId AND leave_type = @type AND year = @Year
              AND used_days + @Days <= entitled_days
            """,
            new { leave.Days, leave.EmployeeId, type = leave.LeaveType.ToString(), leave.StartDate.Year },
            transaction, cancellationToken: ct));
        if (deducted == 0)
            return ApprovalOutcome.InsufficientBalance;

        // Days already worked stay as they are; an absence becomes leave.
        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO attendance_records (id, employee_id, work_date, status)
            VALUES (gen_random_uuid(), @EmployeeId, @day, 'OnLeave')
            ON CONFLICT (employee_id, work_date) DO UPDATE SET status = 'OnLeave'
            WHERE attendance_records.status = 'Absent'
            """,
            workingDays.Select(day => new { leave.EmployeeId, day }), transaction, cancellationToken: ct));

        await AuditLog.WriteAsync(
            transaction, organizationId, approverId, "LeaveApproved", "LeaveRequest", leave.Id, decidedAt, ct);
        await transaction.CommitAsync(ct);
        return ApprovalOutcome.Approved;
    }
}
