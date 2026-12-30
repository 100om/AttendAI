using System.ComponentModel.DataAnnotations;
using AttendAI.Application.Common;

namespace AttendAI.Application.Employees;

public enum EmployeeSort
{
    Name,
    EmployeeCode,
    HireDate
}

public sealed record EmployeeQuery : PagedQuery
{
    public Guid? DepartmentId { get; init; }

    /// <summary>Matches part of the name, email or employee code.</summary>
    [MaxLength(100)]
    public string? Search { get; init; }

    public bool? IsActive { get; init; }
    public EmployeeSort SortBy { get; init; }
}

public sealed record EmployeeResponse(
    Guid Id,
    string EmployeeCode,
    string FirstName,
    string LastName,
    string Email,
    Guid DepartmentId,
    string DepartmentName,
    DateOnly HireDate,
    bool IsActive);

public interface IEmployeeRepository
{
    Task<PagedResult<EmployeeResponse>> ListAsync(Guid organizationId, Guid? departmentId, EmployeeQuery query, CancellationToken ct);
    Task<EmployeeResponse?> GetAsync(Guid organizationId, Guid employeeId, CancellationToken ct);
}
