using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace AiSupport.Api.Common.Health;

// A health check is just a class implementing IHealthCheck: do a cheap probe,
// return Healthy / Degraded / Unhealthy. ASP.NET Core runs all registered checks
// when /health is requested and combines the results.
//
// "SELECT 1" proves the full path works: network → server → authentication → database exists.
public sealed class PostgresHealthCheck(string connectionString) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);

            await using var command = new NpgsqlCommand("SELECT 1", connection);
            await command.ExecuteScalarAsync(cancellationToken);

            return HealthCheckResult.Healthy($"Connected to '{connection.Database}'.");
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or System.Net.Sockets.SocketException)
        {
            // Unhealthy instead of throwing: the endpoint must still answer even when the DB is down.
            // The exception (shown in Development) tells you WHY: server down, wrong password (28P01),
            // database missing (3D000)...
            return HealthCheckResult.Unhealthy("PostgreSQL check failed.", ex);
        }
    }
}
