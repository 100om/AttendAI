using AttendAI.Application.Attendance;
using AttendAI.Application.Auth;
using AttendAI.Application.Employees;
using AttendAI.Application.Leave;
using AttendAI.Infrastructure.Persistence;
using AttendAI.Infrastructure.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace AttendAI.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString)
    {
        DapperConfiguration.Apply();

        // The data source owns the connection pool; repositories open short-lived connections from it.
        return services
            .AddSingleton(provider => new NpgsqlDataSourceBuilder(connectionString)
                .UseLoggerFactory(provider.GetRequiredService<ILoggerFactory>())
                .Build())
            .AddSingleton<IPasswordHasher, BCryptPasswordHasher>()
            .AddScoped<IAuthRepository, AuthRepository>()
            .AddScoped<IEmployeeRepository, EmployeeRepository>()
            .AddScoped<IAttendanceRepository, AttendanceRepository>()
            .AddScoped<ILeaveRepository, LeaveRepository>()
            .AddTransient<DatabaseMigrator>();
    }
}
