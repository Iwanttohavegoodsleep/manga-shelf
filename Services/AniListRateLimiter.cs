using System.Threading.RateLimiting;

namespace MangaShelf.Services;

/// <summary>
/// Keeps the app under AniList's limit of 30 requests a minute. In guest mode, one visitor
/// can use only part of that. Cached answers don't count.
/// </summary>
public sealed class AniListRateLimiter(IHttpContextAccessor httpContextAccessor, IConfiguration configuration)
    : IDisposable
{
    private readonly bool _limitVisitors = configuration.GetValue<bool>("GuestMode");
    private readonly FixedWindowRateLimiter _everyone = new(PerMinute(25));
    private readonly PartitionedRateLimiter<string> _visitors =
        PartitionedRateLimiter.Create<string, string>(
            address => RateLimitPartition.GetFixedWindowLimiter(address, _ => PerMinute(8)));

    public bool TryAcquire()
    {
        if (_limitVisitors)
        {
            var address = httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString() ?? "";
            using var visitorLease = _visitors.AttemptAcquire(address);
            if (!visitorLease.IsAcquired)
            {
                return false;
            }
        }

        using var lease = _everyone.AttemptAcquire();
        return lease.IsAcquired;
    }

    public void Dispose()
    {
        _everyone.Dispose();
        _visitors.Dispose();
    }

    private static FixedWindowRateLimiterOptions PerMinute(int requests) => new()
    {
        PermitLimit = requests,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0
    };
}
