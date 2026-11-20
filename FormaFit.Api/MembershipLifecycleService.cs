using FormaFit.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace FormaFit.Api;

public sealed class MembershipLifecycleService(
    IServiceScopeFactory scopeFactory,
    ILogger<MembershipLifecycleService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RefreshAsync(stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await RefreshAsync(stoppingToken);
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var now = DateTime.UtcNow;
            var memberships = await db.Memberships.Include(x => x.Payments)
                .Where(x => x.Status == MembershipStatus.Active || x.Status == MembershipStatus.Pending)
                .ToListAsync(cancellationToken);
            var changed = 0;
            foreach (var membership in memberships)
            {
                if (membership.Status == MembershipStatus.Active && membership.EndsOn < today)
                {
                    membership.Status = membership.CancelAtPeriodEnd
                        ? MembershipStatus.Cancelled
                        : MembershipStatus.Expired;
                    if (membership.CancelAtPeriodEnd) membership.CancelledAt ??= now;
                    changed++;
                }
                else if (membership.Status == MembershipStatus.Pending && membership.StartsOn <= today &&
                         membership.Payments.Any(x => x.Status == PaymentStatus.Paid))
                {
                    membership.Status = MembershipStatus.Active;
                    changed++;
                }
            }
            if (changed > 0)
            {
                await db.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Membership lifecycle updated {Count} records", changed);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Membership lifecycle refresh failed");
        }
    }
}
