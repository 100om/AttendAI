using System.ComponentModel.DataAnnotations;
using AttendAI.Application.Common;
using AttendAI.Domain.Leave;

namespace AttendAI.Application.Auth;

public sealed record RegisterRequest(
    [Required, EmailAddress, MaxLength(254)] string Email,
    [Required, MinLength(8), MaxLength(128)] string Password,
    [Required, MaxLength(100)] string FirstName,
    [Required, MaxLength(100)] string LastName,
    [Required] Guid? DepartmentId);

public sealed record LoginRequest(
    [Required, MaxLength(254)] string Email,
    [Required, MaxLength(128)] string Password);

public sealed record RegisterResponse(Guid EmployeeId);

public sealed record TokenResponse(string AccessToken, DateTime ExpiresAt);

public sealed record DepartmentInfo(Guid Id, Guid OrganizationId, string TimeZone);

/// <remarks>Uses properties because Dapper cannot pass a PostgreSQL array to a constructor.</remarks>
public sealed record Credentials
{
    public Guid EmployeeId { get; init; }
    public Guid OrganizationId { get; init; }
    public Guid DepartmentId { get; init; }
    public string PasswordHash { get; init; } = "";
    public string[] Roles { get; init; } = [];
}

public sealed record NewEmployee(
    Guid Id,
    Guid OrganizationId,
    Guid DepartmentId,
    string FirstName,
    string LastName,
    string Email,
    string PasswordHash,
    DateOnly HireDate,
    DateTime CreatedAt,
    IReadOnlyDictionary<LeaveType, int> LeaveEntitlements);

public interface IAuthRepository
{
    Task<DepartmentInfo?> GetDepartmentAsync(Guid departmentId, CancellationToken ct);

    /// <summary>Finds an active employee.</summary>
    Task<Credentials?> FindCredentialsAsync(string email, CancellationToken ct);

    /// <summary>
    /// Creates the employee with the Employee role, the default shift and leave balances.
    /// Returns false if the email is taken.
    /// </summary>
    Task<bool> RegisterAsync(NewEmployee employee, CancellationToken ct);
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string hash);
}

public interface ITokenIssuer
{
    TokenResponse Issue(CurrentUser user);
}
