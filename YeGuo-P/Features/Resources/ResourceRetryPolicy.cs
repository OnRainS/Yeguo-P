using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace YeGuo.UI.Prototype;

internal sealed record ResourceFailure(string Kind, int? HttpStatus, bool Retryable);

internal sealed class ResourceIntegrityException : Exception
{
    public ResourceIntegrityException(string message) : base(message) { }
}

internal static class ResourceRetryPolicy
{
    // One initial attempt plus three low-concurrency recovery rounds.
    public const int MaxRetryRounds = 3;

    public static TimeSpan DelayForRound(int round)
    {
        int minimum = round switch { <= 1 => 10, 2 => 20, _ => 40 };
        int spread = round switch { <= 1 => 10, 2 => 20, _ => 20 };
        return TimeSpan.FromSeconds(minimum + Random.Shared.NextDouble() * spread);
    }

    public static ResourceFailure Classify(Exception error)
    {
        if (error is TimeoutException) return new("timeout", null, true);
        // A downloaded archive that fails the authoritative digest check is a
        // transient transfer/integrity failure, not a permanent package-format error.
        if (error is ResourceIntegrityException) return new("integrity", null, true);
        if (error is HttpRequestException http)
        {
            int? status = (int?)http.StatusCode;
            // No retry for denied, locked, absent or other non-transient HTTP responses.
            bool retry = status is null or 408 or 429 or 500 or 502 or 503 or 504;
            // Certificate, authentication and configuration failures are not connectivity retries.
            if (status is null && http.HttpRequestError is (HttpRequestError.SecureConnectionError
                or HttpRequestError.UserAuthenticationError or HttpRequestError.ConfigurationLimitExceeded))
                retry = false;
            return new(status.HasValue ? "http" : "transport", status, retry);
        }
        if (error is InvalidDataException) return new("invalid_data", null, false);
        if (error is IOException or UnauthorizedAccessException) return new("local_io", null, false);
        return new("other", null, false);
    }
}

internal sealed class AdaptiveDownloadLimiter
{
    private readonly SemaphoreSlim permits;
    private readonly object sync = new object();
    private readonly int maximum;
    private int target;
    private int active;
    private int consecutiveSuccess;
    private int consecutiveFailures;
    private bool recoveringFromCongestion;
    internal const int MinRequestIntervalMs = 8;
    internal static int PacingIntervalMs(int concurrency) => Math.Max(MinRequestIntervalMs, (192 + concurrency - 1) / concurrency);
    internal int CurrentTarget { get { lock (sync) return target; } }
    internal (int Active, int Target, double CooldownSeconds) State
    {
        get { lock (sync) return (active, target, Math.Max(0, (blockedUntilUtc - DateTime.UtcNow).TotalSeconds)); }
    }
    private int priorityWaiters;
    private DateTime blockedUntilUtc;
    // Stagger the initial request across clients and pace every subsequent
    // admission using the monotonic clock (no burst credit).
    private long nextRequestTick = Environment.TickCount64 + Random.Shared.Next(0, 5001);

    public AdaptiveDownloadLimiter(int initial, int maximum)
    {
        this.maximum = Math.Max(1, maximum);
        target = Math.Clamp(initial, 1, this.maximum);
        permits = new SemaphoreSlim(this.maximum, this.maximum);
    }

    public async Task<IDisposable> EnterAsync(CancellationToken token, bool priority = false)
    {
        if (priority) Interlocked.Increment(ref priorityWaiters);
        try
        {
            while (true)
            {
                await permits.WaitAsync(token);
                TimeSpan delay;
                lock (sync)
                {
                    delay = blockedUntilUtc - DateTime.UtcNow;
                    long now = Environment.TickCount64;
                    var pacing = TimeSpan.FromMilliseconds(Math.Max(0, nextRequestTick - now));
                    if (active < target && delay <= TimeSpan.Zero && pacing <= TimeSpan.Zero &&
                        (priority || Volatile.Read(ref priorityWaiters) == 0))
                    {
                        active++;
                        nextRequestTick = now + PacingIntervalMs(target);
                        return new DownloadLease(this);
                    }
                    if (pacing > delay) delay = pacing;
                }
                permits.Release();
                await Task.Delay(delay > TimeSpan.Zero ? TimeSpan.FromSeconds(Math.Min(60, delay.TotalSeconds)) : TimeSpan.FromMilliseconds(40), token);
            }
        }
        finally { if (priority) Interlocked.Decrement(ref priorityWaiters); }
    }

    public void ReportSuccess()
    {
        lock (sync)
        {
            // Small resources often finish at a low apparent byte rate
            // because of fixed request latency. Do not treat that as congestion.
            consecutiveFailures = 0;
            if (blockedUntilUtc > DateTime.UtcNow) { consecutiveSuccess = 0; return; }
            // Healthy startup ramps 8 -> 12 -> 18 -> 24 after 24 successes
            // per step; after congestion, recover additively to avoid oscillation.
            if (++consecutiveSuccess >= (recoveringFromCongestion ? 32 : 24))
            {
                target = Math.Min(maximum, target + (recoveringFromCongestion ? 2 : Math.Max(1, target / 2)));
                consecutiveSuccess = 0;
                if (target == maximum) recoveringFromCongestion = false;
            }
        }
    }

    public void ReportThrottle(TimeSpan retryAfter)
    {
        lock (sync)
        {
            recoveringFromCongestion = true;
            target = Math.Max(1, target / 2);
            consecutiveSuccess = 0;
            consecutiveFailures = 0;
            // Bound each wait to what Task.Delay supports; honor server delay.
            var now = DateTime.UtcNow;
            var wait = retryAfter > TimeSpan.Zero ? retryAfter : TimeSpan.FromSeconds(30);
            // Positive jitter never shortens Retry-After.
            var remaining = DateTime.MaxValue - now;
            var until = wait >= remaining - TimeSpan.FromSeconds(5)
                ? DateTime.MaxValue : now.Add(wait).AddMilliseconds(Random.Shared.Next(1000, 5001));
            if (until > blockedUntilUtc) blockedUntilUtc = until;
        }
    }

    public void ReportFailure(Exception error)
    {
        var failure = ResourceRetryPolicy.Classify(error);
        bool congested = failure.Retryable && failure.HttpStatus is not (429 or 503);
        if (!congested) return;
        lock (sync)
        {
            // One transient failure reduces the window; repeated congestion
            // cuts it faster rather than continuing at a high request rate.
            recoveringFromCongestion = true;
            target = Math.Max(1, ++consecutiveFailures >= 3 ? target / 2 : target - 1);
            if (consecutiveFailures >= 3) consecutiveFailures = 0;
            consecutiveSuccess = 0;
        }
    }

    private void Exit()
    {
        lock (sync) active = Math.Max(0, active - 1);
        permits.Release();
    }

    private sealed class DownloadLease : IDisposable
    {
        private AdaptiveDownloadLimiter? owner;
        public DownloadLease(AdaptiveDownloadLimiter owner) { this.owner = owner; }
        public void Dispose() => Interlocked.Exchange(ref owner, null)?.Exit();
    }
}
