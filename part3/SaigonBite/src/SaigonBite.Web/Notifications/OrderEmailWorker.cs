using SaigonBite.Data.Email;

namespace SaigonBite.Web.Notifications;

/// <summary>
/// Runs <see cref="OrderEmailDispatcher"/> every 15 seconds in its own DI scope. A message that fails three runs in a row is
/// skipped, so one bad address cannot hold back the others; a failure never affects orders, which are already committed.
/// </summary>
public sealed class OrderEmailWorker(IServiceScopeFactory scopes, ILogger<OrderEmailWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);
    private const int MaxAttempts = 3;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string? failedKey = null;
        var failures = 0;
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<OrderEmailDispatcher>();
                var result = await dispatcher.DispatchAsync(failures >= MaxAttempts ? failedKey : null, stoppingToken);
                if (result.Sent > 0) logger.LogInformation("Sent {Count} order email(s).", result.Sent);
                if (result.Error is null)
                {
                    failedKey = null;
                    failures = 0;
                }
                else
                {
                    failures = result.FailedKey == failedKey ? failures + 1 : 1;
                    failedKey = result.FailedKey;
                    logger.LogWarning(result.Error, "Order email {Key} failed (attempt {Attempt} of {Max}).",
                        failedKey, failures, MaxAttempts);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Order email dispatch failed.");
            }
        } while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
