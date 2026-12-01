using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// Periodically deactivates exam schedules whose effective end date has passed in Nepal time.
///
/// Expiry is intentionally checked against Nepal time (not the server's timezone) because the
/// app runs on UTC servers, and against the calendar date because a schedule remains valid for
/// the whole of its end date.
/// </summary>
public class ExamScheduleExpiryBackgroundService(
    IServiceScopeFactory scopeFactory,
    ILogger<ExamScheduleExpiryBackgroundService> logger) : BackgroundService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "ExamScheduleExpiryBackgroundService: started (interval {Interval}).",
            Interval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();

                // There is no HTTP request here, so the tenant context defaults to
                // tenant 0. Switch to the central scope so the global query filter
                // returns schedules from every tenant.
                var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
                tenantContext.SetTenant(1, "OCE", TenantType.Central);

                var examScheduleService = scope.ServiceProvider.GetRequiredService<IExamScheduleService>();
                await examScheduleService.DeactivateExpiredSchedulesAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "ExamScheduleExpiryBackgroundService: expiry run failed.");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (TaskCanceledException)
            {
                break;
            }
        }

        logger.LogInformation("ExamScheduleExpiryBackgroundService: stopped.");
    }
}
