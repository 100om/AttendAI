using AttendAI.Api.Security;
using AttendAI.Application.Leave;
using Microsoft.AspNetCore.Mvc;

namespace AttendAI.Api.Controllers;

[ApiController]
[Route("api/leaves")]
public sealed class LeavesController(LeaveService leaves) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<LeaveResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Apply(ApplyLeaveRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await leaves.ApplyAsync(User.ToCurrentUser(), request, ct));

    [HttpPut("{id:guid}/approve")]
    public Task<LeaveResponse> Approve(Guid id, CancellationToken ct) =>
        leaves.ApproveAsync(User.ToCurrentUser(), id, ct);
}
