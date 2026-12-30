using AttendAI.Application.Common;
using AttendAI.Domain.Leave;
using Microsoft.Extensions.Logging;

namespace AttendAI.Application.Auth;

public sealed class AuthService(
    IAuthRepository repository,
    IPasswordHasher passwordHasher,
    ITokenIssuer tokenIssuer,
    TimeProvider clock,
    ILogger<AuthService> logger)
{
    /// <summary>New accounts always get the Employee role; callers cannot choose one.</summary>
    public async Task<RegisterResponse> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        var department = await repository.GetDepartmentAsync(request.DepartmentId ?? Guid.Empty, ct)
            ?? throw new AppException(ErrorKind.Validation, "The department does not exist.");

        var employee = new NewEmployee(
            Guid.CreateVersion7(),
            department.OrganizationId,
            department.Id,
            request.FirstName.Trim(),
            request.LastName.Trim(),
            request.Email.Trim(),
            passwordHasher.Hash(request.Password),
            clock.Today(department.TimeZone),
            clock.GetUtcNow().UtcDateTime,
            LeaveEntitlements.Yearly);

        if (!await repository.RegisterAsync(employee, ct))
            throw new AppException(ErrorKind.Conflict, "An account with this email already exists.");

        logger.LogInformation("Registered employee {EmployeeId}", employee.Id);
        return new RegisterResponse(employee.Id);
    }

    public async Task<TokenResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var credentials = await repository.FindCredentialsAsync(request.Email.Trim(), ct);
        if (credentials is null)
        {
            // Do the same work as a real check so timing does not reveal which emails exist.
            passwordHasher.Hash(request.Password);
        }

        if (credentials is null || !passwordHasher.Verify(request.Password, credentials.PasswordHash))
        {
            logger.LogWarning("Failed login attempt");
            throw new AppException(ErrorKind.Unauthorized, "Invalid email or password.");
        }

        return tokenIssuer.Issue(new CurrentUser(
            credentials.EmployeeId, credentials.OrganizationId, credentials.DepartmentId, credentials.Roles));
    }
}
