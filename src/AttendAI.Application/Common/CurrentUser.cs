using AttendAI.Domain.Employees;

namespace AttendAI.Application.Common;

/// <summary>The authenticated caller. Every service call that touches employee data takes one.</summary>
public sealed record CurrentUser(Guid EmployeeId, Guid OrganizationId, Guid DepartmentId, IReadOnlyCollection<string> Roles)
{
    public bool IsAdmin => Roles.Contains(RoleNames.Admin);
    public bool IsManager => Roles.Contains(RoleNames.Manager);

    /// <summary>Admins oversee their organization and managers their department.</summary>
    public bool Oversees(Guid organizationId, Guid departmentId) =>
        organizationId == OrganizationId && (IsAdmin || (IsManager && departmentId == DepartmentId));

    /// <summary>
    /// The department an overseer's query is limited to, or null for the whole organization.
    /// </summary>
    public Guid? ResolveDepartmentScope(Guid? requested)
    {
        if (IsAdmin)
            return requested;
        if (!IsManager || (requested is not null && requested != DepartmentId))
            throw new AppException(ErrorKind.Forbidden, "You do not have access to this department.");
        return DepartmentId;
    }
}
