using FWU.Exam.Management.Infrastructure;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FWU.Exam.Management.Web.Health;

// Readiness audit (OPS-3): new file.
/// <summary>
/// Readiness check behind /healthz/ready: can this instance reach its database?
/// It only opens a connection, so it is cheap enough for a probe every few seconds,
/// and it answers within five seconds even when the database does not.
/// </summary>
public sealed class DatabaseHealthCheck(AppDbContext dbContext) : IHealthCheck
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(5);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            return await dbContext.Database.CanConnectAsync(timeout.Token)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("The database did not accept a connection.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("The database did not answer within five seconds.");
        }
        catch (Exception)
        {
            // No exception text: the probe is anonymous and must not describe the server.
            return HealthCheckResult.Unhealthy("The database check failed.");
        }
    }
}
