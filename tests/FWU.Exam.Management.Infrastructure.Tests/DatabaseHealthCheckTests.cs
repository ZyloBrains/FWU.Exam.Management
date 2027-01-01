using FWU.Exam.Management.Web.Health;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

// Readiness audit (OPS-3): new tests for the check behind /healthz/ready.
public class DatabaseHealthCheckTests
{
    [Fact]
    public async Task ReportsHealthy_WhenTheDatabaseAcceptsAConnection()
    {
        using var db = new TestDb(TestTenantContext.Central());

        var result = await new DatabaseHealthCheck(db.Context).CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task ReportsUnhealthy_WithoutServerDetails_WhenTheDatabaseIsGone()
    {
        var db = new TestDb(TestTenantContext.Central());
        var check = new DatabaseHealthCheck(db.Context);
        db.Dispose();

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Null(result.Exception);
        Assert.DoesNotContain("SQLite", result.Description ?? "", StringComparison.OrdinalIgnoreCase);
    }
}
