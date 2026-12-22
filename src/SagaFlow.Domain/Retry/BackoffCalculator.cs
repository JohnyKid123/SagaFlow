using SagaFlow.Domain.Models;

namespace SagaFlow.Domain.Retry;

public static class BackoffCalculator
{
    /// <summary>
    /// Computes exponential backoff for a 1-based attempt number, then adds jitter in
    /// [0, delay * jitterFactor]. Attempt 1 uses <see cref="BackoffPolicy.InitialDelay"/>.
    /// </summary>
    public static TimeSpan ComputeDelay(BackoffPolicy policy, int attempt, double jitterSample)
    {
        ArgumentNullException.ThrowIfNull(policy);
        policy.Validate();

        if (attempt < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(attempt), "Attempt must be at least 1.");
        }

        if (jitterSample is < 0.0 or > 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(jitterSample), "Jitter sample must be between 0 and 1.");
        }

        if (policy.InitialDelay == TimeSpan.Zero && policy.MaxDelay == TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        var exponentialMs = policy.InitialDelay.TotalMilliseconds * Math.Pow(policy.Multiplier, attempt - 1);
        var cappedMs = Math.Min(exponentialMs, policy.MaxDelay.TotalMilliseconds);
        var jitterMs = cappedMs * policy.JitterFactor * jitterSample;
        var totalMs = Math.Min(cappedMs + jitterMs, policy.MaxDelay.TotalMilliseconds * (1.0 + policy.JitterFactor));
        return TimeSpan.FromMilliseconds(totalMs);
    }
}
