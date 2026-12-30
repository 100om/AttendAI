using AttendAI.Application.Common;
using AttendAI.Domain.Employees;

namespace AttendAI.UnitTests;

public class CurrentUserTests
{
    private static readonly Guid Organization = Guid.NewGuid();
    private static readonly Guid Own = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();

    private static CurrentUser User(string role) => new(Guid.NewGuid(), Organization, Own, [role]);

    [Fact]
    public void Oversight_follows_role_department_and_organization()
    {
        Assert.True(User(RoleNames.Admin).Oversees(Organization, Other));
        Assert.True(User(RoleNames.Manager).Oversees(Organization, Own));
        Assert.False(User(RoleNames.Manager).Oversees(Organization, Other));
        Assert.False(User(RoleNames.Employee).Oversees(Organization, Own));
        Assert.False(User(RoleNames.Admin).Oversees(Guid.NewGuid(), Own));
    }

    [Fact]
    public void Department_scope_never_widens_a_managers_access()
    {
        Assert.Null(User(RoleNames.Admin).ResolveDepartmentScope(null));
        Assert.Equal(Own, User(RoleNames.Manager).ResolveDepartmentScope(null));
        Assert.Throws<AppException>(() => User(RoleNames.Manager).ResolveDepartmentScope(Other));
        Assert.Throws<AppException>(() => User(RoleNames.Employee).ResolveDepartmentScope(null));
    }
}
