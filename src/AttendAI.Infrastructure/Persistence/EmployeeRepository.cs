using AttendAI.Application.Common;
using AttendAI.Application.Employees;
using Dapper;
using Npgsql;

namespace AttendAI.Infrastructure.Persistence;

internal sealed class EmployeeRepository(NpgsqlDataSource dataSource) : IEmployeeRepository
{
    private const string SelectEmployee =
        """
        SELECT e.id, e.employee_code, e.first_name, e.last_name, e.email,
               e.department_id, d.name AS department_name, e.hire_date, e.is_active
        FROM employees e JOIN departments d ON d.id = e.department_id
        """;

    public async Task<PagedResult<EmployeeResponse>> ListAsync(
        Guid organizationId, Guid? departmentId, EmployeeQuery query, CancellationToken ct)
    {
        const string where =
            """
            WHERE e.organization_id = @organizationId
              AND (@departmentId::uuid IS NULL OR e.department_id = @departmentId)
              AND (@IsActive::boolean IS NULL OR e.is_active = @IsActive)
              AND (@search::text IS NULL
                   OR strpos(lower(e.first_name || ' ' || e.last_name), lower(@search)) > 0
                   OR strpos(lower(e.email), lower(@search)) > 0
                   OR strpos(lower(e.employee_code), lower(@search)) > 0)
            """;
        var direction = query.Descending ? "DESC" : "ASC";
        var orderBy = query.SortBy switch
        {
            EmployeeSort.EmployeeCode => $"e.employee_code {direction}",
            EmployeeSort.HireDate => $"e.hire_date {direction}",
            _ => $"e.last_name {direction}, e.first_name {direction}"
        };

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var results = await connection.QueryMultipleAsync(new CommandDefinition(
            $"""
            SELECT count(*)::int FROM employees e {where};
            {SelectEmployee} {where} ORDER BY {orderBy}, e.id LIMIT @PageSize OFFSET @offset;
            """,
            new
            {
                organizationId,
                departmentId,
                query.IsActive,
                search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(),
                query.PageSize,
                offset = (query.Page - 1) * query.PageSize
            },
            cancellationToken: ct));

        var total = await results.ReadSingleAsync<int>();
        var items = (await results.ReadAsync<EmployeeResponse>()).AsList();
        return new PagedResult<EmployeeResponse>(items, query.Page, query.PageSize, total);
    }

    public async Task<EmployeeResponse?> GetAsync(Guid organizationId, Guid employeeId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<EmployeeResponse>(new CommandDefinition(
            $"{SelectEmployee} WHERE e.id = @employeeId AND e.organization_id = @organizationId",
            new { employeeId, organizationId }, cancellationToken: ct));
    }
}
