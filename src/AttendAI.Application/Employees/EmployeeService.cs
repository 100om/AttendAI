using AttendAI.Application.Common;

namespace AttendAI.Application.Employees;

public sealed class EmployeeService(IEmployeeRepository repository)
{
    public Task<PagedResult<EmployeeResponse>> ListAsync(CurrentUser user, EmployeeQuery query, CancellationToken ct) =>
        repository.ListAsync(user.OrganizationId, user.ResolveDepartmentScope(query.DepartmentId), query, ct);

    /// <summary>Returns the employee if the caller is that employee or oversees them.</summary>
    public async Task<EmployeeResponse> GetAsync(CurrentUser user, Guid employeeId, CancellationToken ct)
    {
        var employee = await repository.GetAsync(user.OrganizationId, employeeId, ct);

        // Callers without oversight get the same answer whether or not the employee exists.
        if (employeeId != user.EmployeeId && !user.IsAdmin
            && (employee is null || !user.Oversees(user.OrganizationId, employee.DepartmentId)))
            throw new AppException(ErrorKind.Forbidden, "You do not have access to this employee.");

        return employee ?? throw new AppException(ErrorKind.NotFound, "Employee not found.");
    }
}
