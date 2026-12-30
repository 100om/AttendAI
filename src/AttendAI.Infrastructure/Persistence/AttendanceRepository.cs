using AttendAI.Application.Attendance;
using AttendAI.Application.Common;
using AttendAI.Domain.Attendance;
using Dapper;
using Npgsql;

namespace AttendAI.Infrastructure.Persistence;

internal sealed class AttendanceRepository(NpgsqlDataSource dataSource) : IAttendanceRepository
{
    // A session left open past the limit reads as a missing check-out without needing a nightly job.
    private const string EffectiveStatus =
        "CASE WHEN r.check_out_at IS NULL AND r.check_in_at < @openSince THEN 'MissingCheckout' ELSE r.status END";

    private const string ShiftColumns = "s.id, s.name, s.start_time, s.end_time, s.grace_minutes, s.half_day_minutes";

    public async Task<string> GetTimeZoneAsync(Guid organizationId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleAsync<string>(new CommandDefinition(
            "SELECT time_zone FROM organizations WHERE id = @organizationId", new { organizationId }, cancellationToken: ct));
    }

    public async Task<Shift?> GetShiftAsync(Guid employeeId, DateOnly date, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<Shift>(new CommandDefinition(
            $"""
            SELECT {ShiftColumns}
            FROM employee_shifts es JOIN shifts s ON s.id = es.shift_id
            WHERE es.employee_id = @employeeId
              AND es.effective_from <= @date AND (es.effective_to IS NULL OR es.effective_to >= @date)
            """,
            new { employeeId, date }, cancellationToken: ct));
    }

    public async Task<OpenAttendance?> GetOpenAsync(Guid employeeId, DateTime since, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<AttendanceResponse, Shift, OpenAttendance>(new CommandDefinition(
            $"""
            SELECT r.id, r.employee_id, r.work_date, r.check_in_at, r.check_out_at, r.worked_minutes, r.status, {ShiftColumns}
            FROM attendance_records r JOIN shifts s ON s.id = r.shift_id
            WHERE r.employee_id = @employeeId AND r.check_out_at IS NULL AND r.check_in_at >= @since
            ORDER BY r.check_in_at DESC LIMIT 1
            """,
            new { employeeId, since }, cancellationToken: ct),
            (record, shift) => new OpenAttendance(record, shift));
        return rows.SingleOrDefault();
    }

    public async Task<bool> CheckInAsync(AttendanceResponse record, Guid shiftId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var inserted = await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO attendance_records (id, employee_id, work_date, shift_id, check_in_at, status)
            VALUES (@Id, @EmployeeId, @WorkDate, @shiftId, @CheckInAt, @status)
            ON CONFLICT (employee_id, work_date) DO NOTHING
            """,
            new { record.Id, record.EmployeeId, record.WorkDate, shiftId, record.CheckInAt, status = record.Status.ToString() },
            transaction, cancellationToken: ct));
        if (inserted == 0)
            return false;

        await InsertEventAsync(transaction, record.EmployeeId, "CheckIn", record.CheckInAt!.Value, ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<bool> CheckOutAsync(AttendanceResponse record, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var updated = await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE attendance_records
            SET check_out_at = @CheckOutAt, worked_minutes = @WorkedMinutes, status = @status
            WHERE id = @Id AND check_out_at IS NULL
            """,
            new { record.Id, record.CheckOutAt, record.WorkedMinutes, status = record.Status.ToString() },
            transaction, cancellationToken: ct));
        if (updated == 0)
            return false;

        await InsertEventAsync(transaction, record.EmployeeId, "CheckOut", record.CheckOutAt!.Value, ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<PagedResult<AttendanceResponse>> ListAsync(
        Guid employeeId, AttendanceQuery query, DateTime openSince, CancellationToken ct)
    {
        const string where =
            $"""
            WHERE r.employee_id = @employeeId
              AND (@From::date IS NULL OR r.work_date >= @From)
              AND (@To::date IS NULL OR r.work_date <= @To)
              AND (@status::text IS NULL OR {EffectiveStatus} = @status)
            """;
        var direction = query.Descending ? "DESC" : "ASC";
        var orderBy = query.SortBy switch
        {
            AttendanceSort.CheckIn => "r.check_in_at",
            AttendanceSort.WorkedMinutes => "r.worked_minutes",
            _ => "r.work_date"
        };

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var results = await connection.QueryMultipleAsync(new CommandDefinition(
            $"""
            SELECT count(*)::int FROM attendance_records r {where};
            SELECT r.id, r.employee_id, r.work_date, r.check_in_at, r.check_out_at, r.worked_minutes, {EffectiveStatus} AS status
            FROM attendance_records r {where}
            ORDER BY {orderBy} {direction} NULLS LAST, r.id LIMIT @PageSize OFFSET @offset;
            """,
            new
            {
                employeeId,
                query.From,
                query.To,
                status = query.Status?.ToString(),
                openSince,
                query.PageSize,
                offset = (query.Page - 1) * query.PageSize
            },
            cancellationToken: ct));

        var total = await results.ReadSingleAsync<int>();
        var items = (await results.ReadAsync<AttendanceResponse>()).AsList();
        return new PagedResult<AttendanceResponse>(items, query.Page, query.PageSize, total);
    }

    public async Task<IReadOnlyList<StatusCount>> CountAsync(
        Guid organizationId, Guid? departmentId, Guid? employeeId, DateOnly from, DateOnly to, DateTime openSince, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<StatusCount>(new CommandDefinition(
            $"""
            SELECT d.id AS department_id, d.name AS department_name, {EffectiveStatus} AS status,
                   count(*)::int AS days, sum(r.worked_minutes)::bigint AS worked_minutes
            FROM attendance_records r
            JOIN employees e ON e.id = r.employee_id
            JOIN departments d ON d.id = e.department_id
            WHERE e.organization_id = @organizationId
              AND (@departmentId::uuid IS NULL OR e.department_id = @departmentId)
              AND (@employeeId::uuid IS NULL OR e.id = @employeeId)
              AND r.work_date BETWEEN @from AND @to
            GROUP BY 1, 2, 3
            """,
            new { organizationId, departmentId, employeeId, from, to, openSince }, cancellationToken: ct));
        return rows.AsList();
    }

    public async Task<bool> AddCorrectionAsync(NewCorrection correction, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var inserted = await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO correction_requests (id, employee_id, work_date, requested_check_in_at, requested_check_out_at,
                                             reason, status, created_at)
            VALUES (@Id, @EmployeeId, @WorkDate, @CheckInAt, @CheckOutAt, @Reason, 'Pending', @CreatedAt)
            ON CONFLICT (employee_id, work_date) WHERE status = 'Pending' DO NOTHING
            """,
            correction, transaction, cancellationToken: ct));
        if (inserted == 0)
            return false;

        await AuditLog.WriteAsync(
            transaction, correction.OrganizationId, correction.EmployeeId, "CorrectionRequested", "CorrectionRequest",
            correction.Id, correction.CreatedAt, ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    private static Task InsertEventAsync(
        NpgsqlTransaction transaction, Guid employeeId, string eventType, DateTime occurredAt, CancellationToken ct) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO attendance_events (id, employee_id, event_type, occurred_at)
            VALUES (gen_random_uuid(), @employeeId, @eventType, @occurredAt)
            """,
            new { employeeId, eventType, occurredAt }, transaction, cancellationToken: ct));
}
