using Dapper;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace AttendAI.Infrastructure.Persistence;

/// <summary>Applies the embedded SQL scripts in name order, each once and in its own transaction.</summary>
public sealed class DatabaseMigrator(NpgsqlDataSource dataSource, ILogger<DatabaseMigrator> logger)
{
    private const long LockKey = 4_151_301;

    public async Task MigrateAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var assembly = typeof(DatabaseMigrator).Assembly;
        var scripts = assembly.GetManifestResourceNames()
            .Where(name => name.EndsWith(".sql", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

        foreach (var script in scripts)
        {
            await using var transaction = await connection.BeginTransactionAsync(ct);

            // Two processes starting together must not apply the same script twice.
            await connection.ExecuteAsync("SELECT pg_advisory_xact_lock(@LockKey)", new { LockKey }, transaction);
            await connection.ExecuteAsync(
                "CREATE TABLE IF NOT EXISTS schema_migrations (name text PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now())",
                transaction: transaction);

            var applied = await connection.ExecuteScalarAsync<bool>(
                "SELECT EXISTS (SELECT 1 FROM schema_migrations WHERE name = @script)", new { script }, transaction);
            if (applied)
                continue;

            using var reader = new StreamReader(assembly.GetManifestResourceStream(script)!);
            await connection.ExecuteAsync(await reader.ReadToEndAsync(ct), transaction: transaction);
            await connection.ExecuteAsync("INSERT INTO schema_migrations (name) VALUES (@script)", new { script }, transaction);
            await transaction.CommitAsync(ct);
            logger.LogInformation("Applied database script {Script}", script);
        }

        // Pick up types from extensions the scripts installed.
        await connection.ReloadTypesAsync(ct);
    }
}
