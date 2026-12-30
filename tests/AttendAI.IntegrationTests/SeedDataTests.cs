namespace AttendAI.IntegrationTests;

/// <summary>Checks that database/seed_data.sql is complete and consistent.</summary>
[Collection(ApiCollection.Name)]
public class SeedDataTests(ApiFixture api)
{
    // Other tests register employees in the same database, so only seeded codes are checked.
    private const string Seeded = "e.employee_code <= 'E00500'";

    [Theory]
    [InlineData("departments d", 10)]
    [InlineData("employees e WHERE " + Seeded, 500)]
    public async Task Has_the_planned_size(string from, int expected) =>
        Assert.Equal(expected, await api.QuerySingleAsync<int>($"SELECT count(*)::int FROM {from}"));

    [Fact]
    public async Task Covers_every_attendance_status() =>
        Assert.Equal(6, await api.QuerySingleAsync<int>(
            $"SELECT count(DISTINCT r.status)::int FROM attendance_records r JOIN employees e ON e.id = r.employee_id WHERE {Seeded}"));

    [Theory]
    [InlineData("attendance on a weekend, a holiday or before hiring",
        """
        FROM attendance_records r JOIN employees e ON e.id = r.employee_id
        WHERE (extract(isodow FROM r.work_date) > 5 OR r.work_date < e.hire_date
               OR EXISTS (SELECT 1 FROM holidays h WHERE h.organization_id = e.organization_id AND h.holiday_date = r.work_date))
          AND r.work_date < '2026-12-30'
        """)]
    [InlineData("a check-in without its event",
        """
        FROM attendance_records r JOIN employees e ON e.id = r.employee_id
        WHERE r.check_in_at IS NOT NULL AND NOT EXISTS (
            SELECT 1 FROM attendance_events v
            WHERE v.employee_id = r.employee_id AND v.event_type = 'CheckIn' AND v.occurred_at = r.check_in_at)
        """)]
    [InlineData("used leave that differs from approved leave",
        """
        FROM leave_balances b JOIN employees e ON e.id = b.employee_id
        WHERE b.used_days <> COALESCE((
            SELECT sum(l.days) FROM leave_requests l
            WHERE l.employee_id = b.employee_id AND l.leave_type = b.leave_type AND l.status = 'Approved'
              AND extract(year FROM l.start_date) = b.year), 0)
          AND e.employee_code <= 'E00500'
        """)]
    [InlineData("a correction approved by its requester",
        "FROM correction_approvals a JOIN correction_requests c ON c.id = a.correction_request_id WHERE a.approver_id = c.employee_id")]
    public async Task Has_no_inconsistent_rows(string problem, string from)
    {
        var count = await api.QuerySingleAsync<int>($"SELECT count(*)::int {from}");
        Assert.True(count == 0, $"{count} rows have {problem}.");
    }
}
