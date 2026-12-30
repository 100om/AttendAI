using System.Net;
using System.Net.Http.Json;
using AttendAI.Application.Attendance;
using AttendAI.Application.Auth;
using AttendAI.Application.Common;
using AttendAI.Application.Employees;
using AttendAI.Application.Leave;
using AttendAI.Domain.Attendance;
using AttendAI.Domain.Leave;
using Npgsql;

namespace AttendAI.IntegrationTests;

[Collection(ApiCollection.Name)]
public class ApiTests(ApiFixture api)
{
    private const string Admin = "E00001";
    private const string Manager = "E00002";
    private const string OtherManager = "E00003";

    private static DateTimeOffset India(int day, int hour, int minute = 0) =>
        new(2026, 12, day, hour, minute, 0, TimeSpan.FromMinutes(330));

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiFixture.Json))!;
    }

    private static async Task<T> Get<T>(HttpClient client, string url) => await Read<T>(await client.GetAsync(url));

    [Theory]
    [InlineData("/api/employees")]
    [InlineData("/api/attendance/my-records")]
    [InlineData("/api/attendance/summary")]
    public async Task Endpoints_need_a_token(string url) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.Anonymous().GetAsync(url)).StatusCode);

    [Fact]
    public async Task Tokens_expire()
    {
        var (client, _, _) = await api.SeededAsync(Admin);
        using (api.Clock.At(api.Clock.GetUtcNow().AddMinutes(61)))
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/employees")).StatusCode);
    }

    [Fact]
    public async Task Registration_rejects_bad_input_duplicates_and_wrong_passwords()
    {
        var (_, _, department) = await api.SeededAsync(Manager);
        var client = api.Anonymous();
        var request = new RegisterRequest($"{Guid.NewGuid():N}@example.com", ApiFixture.Password, "New", "Person", department);
        Task<HttpResponseMessage> Register(RegisterRequest r) => client.PostAsJsonAsync("/api/auth/register", r);

        Assert.Equal(HttpStatusCode.Created, (await Register(request)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Register(request with { Email = request.Email.ToUpperInvariant() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Register(request with { Email = "not-an-email" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Register(request with { Password = "short" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Register(request with { Email = "a@example.com", DepartmentId = Guid.NewGuid() })).StatusCode);

        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(request.Email, "wrong-password"));
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Equal("application/problem+json", login.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Employee_list_is_paged_sorted_and_filtered()
    {
        var (admin, _, department) = await api.SeededAsync(Admin);

        var page = await Get<PagedResult<EmployeeResponse>>(admin, "/api/employees?page=2&pageSize=5&sortBy=EmployeeCode");
        Assert.Equal(["E00006", "E00007", "E00008", "E00009", "E00010"], page.Items.Select(e => e.EmployeeCode));
        Assert.True(page.TotalCount >= 500);

        var filtered = await Get<PagedResult<EmployeeResponse>>(admin, $"/api/employees?departmentId={department}&sortBy=HireDate&descending=true&pageSize=100");
        Assert.All(filtered.Items, e => Assert.Equal(department, e.DepartmentId));
        Assert.Equal(filtered.Items.OrderByDescending(e => e.HireDate).Select(e => e.HireDate), filtered.Items.Select(e => e.HireDate));

        var found = await Get<PagedResult<EmployeeResponse>>(admin, "/api/employees?search=e00042");
        Assert.Equal("E00042", Assert.Single(found.Items).EmployeeCode);

        // Wildcards in a search are plain text.
        Assert.Empty((await Get<PagedResult<EmployeeResponse>>(admin, "/api/employees?search=%25")).Items);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/employees?pageSize=1000")).StatusCode);
    }

    [Fact]
    public async Task Access_follows_role_and_department()
    {
        var (admin, _, _) = await api.SeededAsync(Admin);
        var (manager, _, department) = await api.SeededAsync(Manager);
        var (otherManager, _, _) = await api.SeededAsync(OtherManager);
        var (employee, id) = await api.NewEmployeeAsync(department);
        var (colleague, _) = await api.NewEmployeeAsync(department);

        foreach (var url in new[] { $"/api/employees/{id}", $"/api/attendance/employee/{id}" })
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await employee.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await otherManager.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await colleague.GetAsync(url)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await employee.GetAsync("/api/employees")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/employees/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Check_in_and_out_records_the_day_once()
    {
        var (_, _, department) = await api.SeededAsync(Manager);
        var (client, id) = await api.NewEmployeeAsync(department);

        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/attendance/check-out", null)).StatusCode);

        // It is noon, so a 09:00 shift is late.
        var checkedIn = await Read<AttendanceResponse>(await client.PostAsync("/api/attendance/check-in", null));
        Assert.Equal(AttendanceStatus.Late, checkedIn.Status);
        Assert.Equal(new DateOnly(2026, 12, 30), checkedIn.WorkDate);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/attendance/check-in", null)).StatusCode);

        using (api.Clock.At(India(30, 12, 50)))
        {
            var checkedOut = await Read<AttendanceResponse>(await client.PostAsync("/api/attendance/check-out", null));
            Assert.Equal((50, AttendanceStatus.HalfDay), (checkedOut.WorkedMinutes, checkedOut.Status));
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/attendance/check-out", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/attendance/check-in", null)).StatusCode);

            var records = await Get<PagedResult<AttendanceResponse>>(client, "/api/attendance/my-records");
            Assert.Equal(checkedOut, Assert.Single(records.Items));
        }

        Assert.Equal(2, await api.QuerySingleAsync<int>("SELECT count(*)::int FROM attendance_events WHERE employee_id = @id", new { id }));
    }

    [Fact]
    public async Task Concurrent_check_ins_create_one_record()
    {
        var (_, _, department) = await api.SeededAsync(Manager);
        var (client, _) = await api.NewEmployeeAsync(department);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.PostAsync("/api/attendance/check-in", null)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Night_shift_keeps_one_work_date_across_midnight()
    {
        var email = await api.QuerySingleAsync<string>(
            """
            SELECT e.email FROM employees e JOIN employee_shifts es ON es.employee_id = e.id JOIN shifts s ON s.id = es.shift_id
            WHERE s.name = 'Night' AND e.hire_date < '2026-06-01'
              AND NOT EXISTS (SELECT 1 FROM leave_requests l WHERE l.employee_id = e.id AND l.status = 'Approved' AND l.end_date > '2026-12-24')
            ORDER BY e.employee_code LIMIT 1
            """);

        using (api.Clock.At(India(30, 21, 55)))
        {
            var client = await api.SignInAsync(email);
            var checkedIn = await Read<AttendanceResponse>(await client.PostAsync("/api/attendance/check-in", null));
            Assert.Equal((new DateOnly(2026, 12, 30), AttendanceStatus.Present), (checkedIn.WorkDate, checkedIn.Status));
        }

        using (api.Clock.At(India(31, 7, 5)))
        {
            var client = await api.SignInAsync(email);
            var checkedOut = await Read<AttendanceResponse>(await client.PostAsync("/api/attendance/check-out", null));
            Assert.Equal((new DateOnly(2026, 12, 30), 550), (checkedOut.WorkDate, checkedOut.WorkedMinutes));
        }
    }

    [Fact]
    public async Task Forgotten_check_out_reads_as_missing()
    {
        var (_, _, department) = await api.SeededAsync(Manager);
        var (client, id) = await api.NewEmployeeAsync(department);
        await Read<AttendanceResponse>(await client.PostAsync("/api/attendance/check-in", null));

        using (api.Clock.At(India(31, 9)))
        {
            var (manager, _, _) = await api.SeededAsync(Manager);
            var records = await Get<PagedResult<AttendanceResponse>>(manager, $"/api/attendance/employee/{id}?status=MissingCheckout");
            Assert.Equal(AttendanceStatus.MissingCheckout, Assert.Single(records.Items).Status);
        }
    }

    [Fact]
    public async Task Summary_matches_the_database_and_is_scoped_to_the_caller()
    {
        const string period = "from=2026-07-01&to=2026-11-30";
        var (admin, _, _) = await api.SeededAsync(Admin);
        var (manager, _, department) = await api.SeededAsync(Manager);
        var (_, _, otherDepartment) = await api.SeededAsync(OtherManager);

        var all = await Get<SummaryResponse>(admin, $"/api/attendance/summary?{period}");
        var absent = await api.QuerySingleAsync<int>(
            "SELECT count(*)::int FROM attendance_records WHERE status = 'Absent' AND work_date BETWEEN '2026-07-01' AND '2026-11-30'");
        Assert.Equal(absent, all.Total.Absent);
        Assert.Equal(10, all.Departments.Count);
        Assert.Equal(all.Total.Present, all.Departments.Sum(d => d.Figures.Present));
        Assert.InRange(all.Total.AttendanceRate, 90, 100);

        var own = await Get<SummaryResponse>(manager, $"/api/attendance/summary?{period}");
        Assert.Equal(department, Assert.Single(own.Departments).DepartmentId);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync($"/api/attendance/summary?departmentId={otherDepartment}")).StatusCode);

        var (employee, _) = await api.NewEmployeeAsync(department);
        await Read<AttendanceResponse>(await employee.PostAsync("/api/attendance/check-in", null));
        Assert.Equal(1, (await Get<SummaryResponse>(employee, "/api/attendance/summary")).Total.Late);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.GetAsync($"/api/attendance/summary?departmentId={department}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/attendance/summary?from=2020-01-01&to=2026-01-01")).StatusCode);
    }

    [Fact]
    public async Task Leave_is_applied_for_and_approved_by_the_right_manager()
    {
        var (manager, managerId, department) = await api.SeededAsync(Manager);
        var (otherManager, _, _) = await api.SeededAsync(OtherManager);
        var (employee, id) = await api.NewEmployeeAsync(department);
        Task<HttpResponseMessage> Apply(DateOnly start, DateOnly end, LeaveType type = LeaveType.Annual) =>
            employee.PostAsJsonAsync("/api/leaves", new ApplyLeaveRequest(type, start, end, "Trip"), ApiFixture.Json);

        // Friday to Monday is two working days.
        var leave = await Read<LeaveResponse>(await Apply(new(2027, 1, 8), new(2027, 1, 11)));
        Assert.Equal((2, LeaveStatus.Pending), (leave.Days, leave.Status));
        Assert.Equal(HttpStatusCode.Conflict, (await Apply(new(2027, 1, 11), new(2027, 1, 12))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Apply(new(2027, 2, 1), new(2027, 2, 26), LeaveType.Casual)).StatusCode);

        var url = $"/api/leaves/{leave.Id}/approve";
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PutAsync(url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherManager.PutAsync(url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PutAsync($"/api/leaves/{Guid.NewGuid()}/approve", null)).StatusCode);

        // Two approvals at once must deduct the balance once.
        var approvals = await Task.WhenAll(manager.PutAsync(url, null), manager.PutAsync(url, null));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], approvals.Select(r => r.StatusCode).Order());

        Assert.Equal(2, await api.QuerySingleAsync<int>(
            "SELECT used_days FROM leave_balances WHERE employee_id = @id AND leave_type = 'Annual' AND year = 2027", new { id }));
        Assert.Equal(2, await api.QuerySingleAsync<int>(
            "SELECT count(*)::int FROM attendance_records WHERE employee_id = @id AND status = 'OnLeave'", new { id }));
        Assert.Equal(managerId, await api.QuerySingleAsync<Guid>(
            "SELECT actor_employee_id FROM audit_logs WHERE entity_id = @Id AND action = 'LeaveApproved'", new { leave.Id }));
    }

    [Fact]
    public async Task Failed_approval_changes_nothing()
    {
        var (manager, _, department) = await api.SeededAsync(Manager);
        var (employee, id) = await api.NewEmployeeAsync(department);
        var leave = await Read<LeaveResponse>(await employee.PostAsJsonAsync(
            "/api/leaves", new ApplyLeaveRequest(LeaveType.Sick, new(2027, 1, 18), new(2027, 1, 19), "Unwell"), ApiFixture.Json));
        await api.QuerySingleAsync<int>(
            "UPDATE leave_balances SET used_days = entitled_days WHERE employee_id = @id AND leave_type = 'Sick' AND year = 2027 RETURNING used_days", new { id });

        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsync($"/api/leaves/{leave.Id}/approve", null)).StatusCode);
        Assert.Equal("Pending", await api.QuerySingleAsync<string>("SELECT status FROM leave_requests WHERE id = @Id", new { leave.Id }));
    }

    [Fact]
    public async Task Managers_cannot_approve_their_own_leave()
    {
        var (manager, id, _) = await api.SeededAsync("E00004");
        var leave = await Read<LeaveResponse>(await manager.PostAsJsonAsync(
            "/api/leaves", new ApplyLeaveRequest(LeaveType.Sick, new(2027, 2, 1), new(2027, 2, 1), "Checkup"), ApiFixture.Json));
        Assert.Equal(id, leave.EmployeeId);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsync($"/api/leaves/{leave.Id}/approve", null)).StatusCode);
    }

    [Fact]
    public async Task Correction_is_validated_and_pending_once_per_day()
    {
        var (_, _, department) = await api.SeededAsync(Manager);
        var (client, _) = await api.NewEmployeeAsync(department);
        Task<HttpResponseMessage> Send(CorrectionRequest r) => client.PostAsJsonAsync("/api/attendance/corrections", r);
        var request = new CorrectionRequest(new DateOnly(2026, 12, 29), India(29, 9), India(29, 18), "Forgot to check out");

        var response = await Send(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(India(29, 18).UtcDateTime, (await Read<CorrectionResponse>(response)).CheckOutAt);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(request)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(request with { WorkDate = new DateOnly(2026, 12, 31) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(request with { Reason = "" })).StatusCode);
    }

    [Fact]
    public async Task Migrating_and_loading_the_data_again_change_nothing()
    {
        await api.Migrator.MigrateAsync();
        await Assert.ThrowsAsync<PostgresException>(api.LoadSeedScriptAsync);
        Assert.Equal(1, await api.QuerySingleAsync<int>("SELECT count(*)::int FROM organizations"));
    }
}
