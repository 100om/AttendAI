using AttendAI.Domain.Attendance;
using AttendAI.Domain.Common;

namespace AttendAI.UnitTests;

public class AttendanceRulesTests
{
    private static readonly Shift Day = new(Guid.NewGuid(), "Day", new(9, 0), new(18, 0), 15, 270);
    private static readonly Shift Night = new(Guid.NewGuid(), "Night", new(22, 0), new(7, 0), 15, 270);
    private static readonly DateOnly Monday = new(2026, 3, 2);

    [Theory]
    [InlineData(8, 50, AttendanceStatus.Present)]
    [InlineData(9, 15, AttendanceStatus.Present)]
    [InlineData(9, 16, AttendanceStatus.Late)]
    public void Check_in_is_late_only_after_the_grace_period(int hour, int minute, AttendanceStatus expected) =>
        Assert.Equal(expected, AttendanceCalculator.StatusAtCheckIn(Day, Monday, Monday.ToDateTime(new(hour, minute))));

    [Fact]
    public void Night_shift_check_in_after_midnight_is_late_for_the_previous_day()
    {
        var local = Monday.AddDays(1).ToDateTime(new(0, 30));

        Assert.Equal(Monday, Night.GetWorkDate(local));
        Assert.Equal(AttendanceStatus.Late, AttendanceCalculator.StatusAtCheckIn(Night, Monday, local));
    }

    [Theory]
    [InlineData(14, 29, 1)] // off duty is 07:00-22:00, so its midpoint is 14:30
    [InlineData(14, 30, 2)]
    [InlineData(21, 50, 2)]
    public void Night_shift_work_date_changes_midway_through_the_off_duty_gap(int hour, int minute, int expectedDay) =>
        Assert.Equal(new DateOnly(2026, 3, expectedDay), Night.GetWorkDate(Monday.ToDateTime(new(hour, minute))));

    [Fact]
    public void Day_shift_work_date_is_the_calendar_date() =>
        Assert.Equal(Monday, Day.GetWorkDate(Monday.ToDateTime(new(0, 5))));

    [Theory]
    [InlineData(269, AttendanceStatus.HalfDay)]
    [InlineData(270, AttendanceStatus.Late)]
    public void Short_days_become_half_days_and_others_keep_their_status(int minutes, AttendanceStatus expected) =>
        Assert.Equal(expected, AttendanceCalculator.StatusAtCheckOut(Day, AttendanceStatus.Late, minutes));

    [Fact]
    public void Check_out_before_check_in_is_rejected()
    {
        var now = DateTime.UtcNow;
        Assert.Throws<DomainException>(() => AttendanceCalculator.WorkedMinutes(now, now.AddMinutes(-1)));
    }

    [Theory]
    [InlineData(null, null)]                                     // nothing to correct
    [InlineData("2026-03-02T18:00", "2026-03-02T09:00")]         // out before in
    [InlineData("2026-03-02T09:00", "2026-03-10T09:00")]         // future
    [InlineData("2026-02-20T09:00", null)]                       // another date
    public void Invalid_corrections_are_rejected(string? checkIn, string? checkOut) =>
        Assert.Throws<DomainException>(() => Validate(Monday, checkIn, checkOut));

    [Fact]
    public void Corrections_for_future_dates_are_rejected() =>
        Assert.Throws<DomainException>(() => Validate(new DateOnly(2026, 3, 6), "2026-03-05T09:00", null));

    [Fact]
    public void Valid_correction_is_accepted() => Validate(Monday, null, "2026-03-02T18:00");

    private static void Validate(DateOnly workDate, string? checkIn, string? checkOut) => CorrectionRules.Validate(
        workDate,
        checkIn is null ? null : DateTime.Parse(checkIn),
        checkOut is null ? null : DateTime.Parse(checkOut),
        new DateOnly(2026, 3, 5),
        new DateTime(2026, 3, 5, 12, 0, 0));
}
