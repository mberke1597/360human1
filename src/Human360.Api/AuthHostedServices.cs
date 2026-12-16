using Human360.Application.Auth;
using Human360.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Human360.Api;

/// <summary>Logs, through ILogger, sign-in configuration that is allowed but worth a warning.</summary>
public sealed class AuthStartupLogger(AuthStartupInfo info, ILogger<AuthStartupLogger> logger) : IHostedService
{
    public Task StartAsync(CancellationToken ct)
    {
        if (info.PepperMissing && info.IsDevelopment)
            logger.LogInformation("Auth:CodePepper is not set: using a random pepper for this process, pending sign-in codes stop working after a restart.");
        else if (info.PepperMissing)
            logger.LogWarning("Auth:CodePepper is not set: using a random pepper for this process. Sign-in codes are not created while no SMS provider is configured.");
        if (info.LogCodes && !info.IsDevelopment)
            logger.LogWarning("Auth:LogCodes is on outside Development (Auth:AllowLogCodesInProduction): sign-in codes are written to the log.");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}

/// <summary>Hourly retention cleanup of expired sign-in codes and ended sessions (see <see cref="PurgeAuthData"/>).</summary>
public sealed class AuthCleanupService(IServiceScopeFactory scopes, ILogger<AuthCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var (codes, sessions) = await scope.ServiceProvider.GetRequiredService<PurgeAuthData>().ExecuteAsync(stoppingToken);
                    if (codes + sessions > 0) logger.LogInformation("Auth cleanup removed {Codes} sign-in codes and {Sessions} sessions.", codes, sessions);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogError(e, "Auth cleanup failed; it runs again in an hour.");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { }
    }
}
