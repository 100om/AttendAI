using AttendAI.Domain.Common;
using AttendAI.Domain.Leave;

namespace AttendAI.UnitTests;

public class LeaveRulesTests
{
    private static readonly HashSet<DateOnly> NoHolidays = [];

    [Fact]
    public void Weekends_and_holidays_do_not_use_leave()
    {
        HashSet<DateOnly> holidays = [new(2026, 3, 9)];

        // Friday to Tuesday, with a holiday on Monday.
        var days = LeaveRules.WorkingDays(new(2026, 3, 6), new(2026, 3, 10), holidays);

        Assert.Equal([new(2026, 3, 6), new(2026, 3, 10)], days);
    }

    [Fact]
    public void End_before_start_is_rejected() =>
        Assert.Throws<DomainException>(() => LeaveRules.WorkingDays(new(2026, 3, 6), new(2026, 3, 5), NoHolidays));

    [Fact]
    public void Leave_across_two_years_is_rejected() =>
        Assert.Throws<DomainException>(() => LeaveRules.WorkingDays(new(2026, 12, 31), new(2027, 1, 1), NoHolidays));

    [Theory]
    [InlineData(0, 5)]
    [InlineData(6, 5)]
    public void Empty_or_unaffordable_leave_is_rejected(int requested, int available) =>
        Assert.Throws<DomainException>(() => LeaveRules.EnsureBalance(requested, available));

    [Fact]
    public void Leave_can_use_the_whole_balance() => LeaveRules.EnsureBalance(5, 5);
}
