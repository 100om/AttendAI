using AttendAI.Application.Attendance;
using AttendAI.Application.Auth;
using AttendAI.Application.Employees;
using AttendAI.Application.Leave;
using Microsoft.Extensions.DependencyInjection;

namespace AttendAI.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services) => services
        .AddSingleton(TimeProvider.System)
        .AddScoped<AuthService>()
        .AddScoped<EmployeeService>()
        .AddScoped<AttendanceService>()
        .AddScoped<LeaveService>();
}
