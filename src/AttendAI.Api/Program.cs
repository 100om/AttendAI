using System.Text.Json.Serialization;
using AttendAI.Api.Errors;
using AttendAI.Api.Security;
using AttendAI.Application;
using AttendAI.Infrastructure;
using AttendAI.Infrastructure.Persistence;
using Microsoft.OpenApi;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    // Holds this machine's secrets and is ignored by Git. Environment variables and arguments still win.
    builder.Configuration
        .AddJsonFile("appsettings.Local.json", optional: true)//means if the file doesn't exist, the application will not throw an error because of its absence.
        .AddEnvironmentVariables()
        .AddCommandLine(args);
}

builder.Services.AddSerilog(logging => logging.ReadFrom.Configuration(builder.Configuration));

var connectionString = builder.Configuration.GetConnectionString("AttendAI");
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("Set ConnectionStrings:AttendAI. ");

builder.Services
    .AddApplication()
    .AddInfrastructure(connectionString)
    .AddJwtAuthentication(builder.Configuration.GetSection("Jwt").Get<JwtSettings>() ?? new JwtSettings())
    .AddProblemDetails()
    .AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "AttendAI API", Version = "v1" });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Paste the accessToken returned by /api/auth/login."
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

var app = builder.Build();

// "migrate" creates or updates the tables and exits instead of starting the API.
if (args.Contains("migrate"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<DatabaseMigrator>().MigrateAsync();
    return;
}

app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();

// Lets the integration tests start the API.
public partial class Program;
