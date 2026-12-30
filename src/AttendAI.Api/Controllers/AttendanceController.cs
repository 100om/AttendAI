using AttendAI.Api.Security;
using AttendAI.Application.Attendance;
using AttendAI.Application.Common;
using Microsoft.AspNetCore.Mvc;

namespace AttendAI.Api.Controllers;

[ApiController]
[Route("api/attendance")]
public sealed class AttendanceController(AttendanceService attendance) : ControllerBase
{
    [HttpPost("check-in")]
    public Task<AttendanceResponse> CheckIn(CancellationToken ct) =>
        attendance.CheckInAsync(User.ToCurrentUser(), ct);

    [HttpPost("check-out")]
    public Task<AttendanceResponse> CheckOut(CancellationToken ct) =>
        attendance.CheckOutAsync(User.ToCurrentUser(), ct);

    [HttpGet("my-records")]
    public Task<PagedResult<AttendanceResponse>> MyRecords([FromQuery] AttendanceQuery query, CancellationToken ct)
    {
        var user = User.ToCurrentUser();
        return attendance.ListAsync(user, user.EmployeeId, query, ct);
    }

    [HttpGet("employee/{id:guid}")]
    public Task<PagedResult<AttendanceResponse>> EmployeeRecords(Guid id, [FromQuery] AttendanceQuery query, CancellationToken ct) =>
        attendance.ListAsync(User.ToCurrentUser(), id, query, ct);

    /// <summary>Covers the organization, a department or the caller, depending on the caller's role.</summary>
    [HttpGet("summary")]
    public Task<SummaryResponse> Summary([FromQuery] SummaryQuery query, CancellationToken ct) =>
        attendance.SummarizeAsync(User.ToCurrentUser(), query, ct);

    [HttpPost("corrections")]
    [ProducesResponseType<CorrectionResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> RequestCorrection(CorrectionRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await attendance.RequestCorrectionAsync(User.ToCurrentUser(), request, ct));
}
