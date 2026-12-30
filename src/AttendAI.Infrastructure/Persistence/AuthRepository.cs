using AttendAI.Application.Auth;
using AttendAI.Domain.Employees;
using Dapper;
using Npgsql;

namespace AttendAI.Infrastructure.Persistence;

internal sealed class AuthRepository(NpgsqlDataSource dataSource) : IAuthRepository
{
    public async Task<DepartmentInfo?> GetDepartmentAsync(Guid departmentId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<DepartmentInfo>(new CommandDefinition(
            """
            SELECT d.id, d.organization_id, o.time_zone
            FROM departments d JOIN organizations o ON o.id = d.organization_id
            WHERE d.id = @departmentId
            """,
            new { departmentId }, cancellationToken: ct));
    }

    public async Task<Credentials?> FindCredentialsAsync(string email, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<Credentials>(new CommandDefinition(
            """
            SELECT e.id AS employee_id, e.organization_id, e.department_id, e.password_hash,
                   ARRAY(SELECT r.name FROM employee_roles er JOIN roles r ON r.id = er.role_id
                         WHERE er.employee_id = e.id) AS roles
            FROM employees e
            WHERE lower(e.email) = lower(@email) AND e.is_active
            """,
            new { email }, cancellationToken: ct));
    }

    public async Task<bool> RegisterAsync(NewEmployee employee, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var inserted = await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO employees (id, organization_id, department_id, employee_code, first_name, last_name,
                                   email, password_hash, hire_date, created_at)
            VALUES (@Id, @OrganizationId, @DepartmentId, 'E' || lpad(nextval('employee_code_seq')::text, 5, '0'),
                    @FirstName, @LastName, @Email, @PasswordHash, @HireDate, @CreatedAt)
            ON CONFLICT (lower(email)) DO NOTHING
            """,
            new
            {
                employee.Id, employee.OrganizationId, employee.DepartmentId, employee.FirstName, employee.LastName,
                employee.Email, employee.PasswordHash, employee.HireDate, employee.CreatedAt
            },
            transaction, cancellationToken: ct));
        if (inserted == 0)
            return false;

        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO employee_roles (employee_id, role_id) SELECT @Id, id FROM roles WHERE name = @Role;

            INSERT INTO employee_shifts (id, employee_id, shift_id, effective_from)
            SELECT gen_random_uuid(), @Id, id, @HireDate FROM shifts
            WHERE organization_id = @OrganizationId AND is_default;
            """,
            new { employee.Id, Role = RoleNames.Employee, employee.HireDate, employee.OrganizationId },
            transaction, cancellationToken: ct));

        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO leave_balances (employee_id, leave_type, year, entitled_days)
            VALUES (@Id, @Type, @Year, @Days)
            """,
            // Next year is included so leave can be planned ahead.
            from e in employee.LeaveEntitlements
            from year in new[] { employee.HireDate.Year, employee.HireDate.Year + 1 }
            select new
            {
                employee.Id, Type = e.Key.ToString(), Year = year, Days = e.Value
            },
            transaction, cancellationToken: ct));

        await AuditLog.WriteAsync(
            transaction, employee.OrganizationId, employee.Id, "EmployeeRegistered", "Employee", employee.Id, employee.CreatedAt, ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
