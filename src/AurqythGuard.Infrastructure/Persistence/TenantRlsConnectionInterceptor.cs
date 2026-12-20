using System.Data.Common;
using AurqythGuard.Application.Abstractions;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AurqythGuard.Infrastructure.Persistence;

/// <summary>
/// Installs the authenticated tenant identifier on every EF-opened database
/// connection. Every open overwrites the session setting, including with an
/// empty value for anonymous, platform, or background contexts, preventing a
/// pooled connection from carrying a prior request's tenant.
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

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT set_config('app.tenant_id', @tenant_id, false)";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "tenant_id";
        parameter.Value = tenantId;
        command.Parameters.Add(parameter);
        await command.ExecuteScalarAsync(cancellationToken);

        await base.ConnectionOpenedAsync(connection, eventData, cancellationToken);
    }
}
