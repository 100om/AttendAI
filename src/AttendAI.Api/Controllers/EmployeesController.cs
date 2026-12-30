using AttendAI.Api.Security;
using AttendAI.Application.Common;
using AttendAI.Application.Employees;
using Microsoft.AspNetCore.Mvc;

namespace AttendAI.Api.Controllers;

[ApiController]
[Route("api/employees")]
public sealed class EmployeesController(EmployeeService employees) : ControllerBase
{
    /// <summary>Admins list the organization; managers list their department.</summary>
    [HttpGet]
    public Task<PagedResult<EmployeeResponse>> List([FromQuery] EmployeeQuery query, CancellationToken ct) =>
        employees.ListAsync(User.ToCurrentUser(), query, ct);

    [HttpGet("{id:guid}")]
    public Task<EmployeeResponse> Get(Guid id, CancellationToken ct) =>
        employees.GetAsync(User.ToCurrentUser(), id, ct);
}
