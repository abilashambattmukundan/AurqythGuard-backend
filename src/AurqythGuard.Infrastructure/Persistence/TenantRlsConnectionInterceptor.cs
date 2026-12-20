using System.Data.Common;
using AurqythGuard.Application.Abstractions;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AurqythGuard.Infrastructure.Persistence;

/// <summary>
/// Installs the authenticated tenant identifier on every EF-opened database
/// connection. A blank value is always installed for anonymous, platform, and
/// background contexts so a pooled connection cannot retain a prior tenant.
/// </summary>
public sealed class TenantRlsConnectionInterceptor(ICurrentActor actor) : DbConnectionInterceptor
{
    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        var tenantId = actor.IsAuthenticated && actor.TenantId is Guid id
            ? id.ToString("D")
            : string.Empty;

        await SetTenantContextAsync(connection, tenantId, cancellationToken);
        await base.ConnectionOpenedAsync(connection, eventData, cancellationToken);
    }

    public override async Task ConnectionClosingAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        CancellationToken cancellationToken = default)
    {
        // Clear the session-level setting before Npgsql returns a pooled
        // connection. ConnectionOpenedAsync also overwrites it on every lease.
        await SetTenantContextAsync(connection, string.Empty, cancellationToken);
        await base.ConnectionClosingAsync(connection, eventData, cancellationToken);
    }

    private static async Task SetTenantContextAsync(
        DbConnection connection,
        string tenantId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT set_config('app.tenant_id', @tenant_id, false)";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "tenant_id";
        parameter.Value = tenantId;
        command.Parameters.Add(parameter);
        await command.ExecuteScalarAsync(cancellationToken);
    }
}
