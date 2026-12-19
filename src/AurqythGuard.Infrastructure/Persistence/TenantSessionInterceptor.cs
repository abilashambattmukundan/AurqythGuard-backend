using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AurqythGuard.Infrastructure.Persistence;

/// <summary>
/// Sets the PostgreSQL tenant session variable whenever EF Core opens a connection.
/// Npgsql resets pooled connections when they are returned to the pool; setting the value
/// on every open also ensures a reused physical connection never inherits a prior request's
/// tenant context. An empty value is fail-closed for requests without an application tenant.
/// </summary>
public sealed class TenantSessionInterceptor(ITenantContext tenantContext) : DbConnectionInterceptor
{
    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT set_config('app.tenant_id', @tenant_id, false);";

        var parameter = command.CreateParameter();
        parameter.ParameterName = "tenant_id";
        parameter.Value = tenantContext.TenantId?.ToString("D") ?? string.Empty;
        command.Parameters.Add(parameter);

        await command.ExecuteScalarAsync(cancellationToken);
        await base.ConnectionOpenedAsync(connection, eventData, cancellationToken);
    }
}
