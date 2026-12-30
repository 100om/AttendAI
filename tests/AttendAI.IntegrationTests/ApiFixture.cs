using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AttendAI.Application.Auth;
using AttendAI.Infrastructure.Persistence;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace AttendAI.IntegrationTests;

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "Api";
}

/// <summary>Runs the API against a new database loaded from database/seed_data.sql, and drops that database afterwards.</summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public const string Password = "AttendAI-Demo-2026";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly string _database = $"attendai_test_{Guid.NewGuid():N}";
    private string _serverConnection = "";
    private WebApplicationFactory<Program> _factory = null!;

    /// <summary>Starts at noon in India on Wednesday 30 December 2026, the day after the demo data ends.</summary>
    public TestClock Clock { get; } = new(new DateTimeOffset(2026, 12, 30, 6, 30, 0, TimeSpan.Zero));

    public NpgsqlDataSource Database => _factory.Services.GetRequiredService<NpgsqlDataSource>();

    public DatabaseMigrator Migrator => _factory.Services.GetRequiredService<DatabaseMigrator>();

    public async Task InitializeAsync()
    {
        _serverConnection = Environment.GetEnvironmentVariable("ATTENDAI_TEST_CONNECTION")
            ?? throw new InvalidOperationException(
                "Set ATTENDAI_TEST_CONNECTION to a PostgreSQL login that may create databases. See the README.");
        await ExecuteOnServerAsync($"CREATE DATABASE {_database}");

        var connection = new NpgsqlConnectionStringBuilder(_serverConnection) { Database = _database }.ConnectionString;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:AttendAI", connection)
            .UseSetting("Jwt:Key", Guid.NewGuid().ToString("N"))
            .ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock)));

        await Migrator.MigrateAsync();
        await LoadSeedScriptAsync();
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
            await _factory.DisposeAsync();
        await ExecuteOnServerAsync($"DROP DATABASE IF EXISTS {_database} WITH (FORCE)");
    }

    public async Task LoadSeedScriptAsync()
    {
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "seed_data.sql"));
        await using var connection = await Database.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(script, connection);
        await command.ExecuteNonQueryAsync();
    }

    public HttpClient Anonymous() => _factory.CreateClient();

    public async Task<HttpClient> SignInAsync(string email, string password = Password)
    {
        var client = Anonymous();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<TokenResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.AccessToken);
        return client;
    }

    /// <summary>Registers a new employee, who has the default 09:00-18:00 shift and no attendance.</summary>
    public async Task<(HttpClient Client, Guid Id)> NewEmployeeAsync(Guid departmentId)
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var response = await Anonymous().PostAsJsonAsync(
            "/api/auth/register", new RegisterRequest(email, Password, "Test", "Person", departmentId));
        response.EnsureSuccessStatusCode();
        var registered = await response.Content.ReadFromJsonAsync<RegisterResponse>();
        return (await SignInAsync(email), registered!.EmployeeId);
    }

    /// <summary>The seeded admin is E00001 and E00002-E00011 are managers of different departments.</summary>
    public async Task<(HttpClient Client, Guid Id, Guid DepartmentId)> SeededAsync(string code)
    {
        var (email, id, departmentId) = await QuerySingleAsync<(string, Guid, Guid)>(
            "SELECT email, id, department_id FROM employees WHERE employee_code = @code", new { code });
        return (await SignInAsync(email), id, departmentId);
    }

    public async Task<T> QuerySingleAsync<T>(string sql, object? parameters = null)
    {
        await using var connection = await Database.OpenConnectionAsync();
        return await connection.QuerySingleAsync<T>(sql, parameters);
    }

    private async Task ExecuteOnServerAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_serverConnection);
        await connection.ExecuteAsync(sql);
    }
}

public sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    /// <summary>Moves the clock until the result is disposed.</summary>
    public IDisposable At(DateTimeOffset time)
    {
        var previous = _now;
        _now = time;
        return new Restore(() => _now = previous);
    }

    private sealed class Restore(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
