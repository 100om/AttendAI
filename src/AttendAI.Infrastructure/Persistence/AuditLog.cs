using Dapper;
using Npgsql;

namespace AttendAI.Infrastructure.Persistence;

internal static class AuditLog
{
    /// <summary>Writes the entry in the caller's transaction, so it exists only if the action succeeded.</summary>
    public static Task WriteAsync(
        NpgsqlTransaction transaction, Guid organizationId, Guid actorId, string action,
        string entityType, Guid entityId, DateTime occurredAt, CancellationToken ct) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO audit_logs (organization_id, actor_employee_id, action, entity_type, entity_id, occurred_at)
            VALUES (@organizationId, @actorId, @action, @entityType, @entityId, @occurredAt)
            """,
            new { organizationId, actorId, action, entityType, entityId, occurredAt }, transaction, cancellationToken: ct));
}
