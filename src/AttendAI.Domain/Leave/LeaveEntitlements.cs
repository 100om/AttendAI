namespace AttendAI.Domain.Leave;

/// <summary>Yearly days granted to every employee.</summary>
public static class LeaveEntitlements
{
    public static readonly IReadOnlyDictionary<LeaveType, int> Yearly = new Dictionary<LeaveType, int>
    {
        [LeaveType.Annual] = 18,
        [LeaveType.Sick] = 10,
        [LeaveType.Casual] = 7
    };
}
