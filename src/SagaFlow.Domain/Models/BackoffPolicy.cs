namespace SagaFlow.Domain.Models;

/// <summary>
/// Exponential backoff with bounded jitter used between retry attempts.
/// </summary>
public sealed class BackoffPolicy
{
    public TimeSpan InitialDelay { get; init; } = TimeSpan.FromMilliseconds(100);

    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(5);

    public double Multiplier { get; init; } = 2.0;

    /// <summary>
    /// Fraction of the computed delay added as random jitter, in the range [0, 1].
    /// </summary>
    public double JitterFactor { get; init; } = 0.2;

    public static BackoffPolicy Default { get; } = new();

    public static BackoffPolicy None { get; } = new()
    {
        InitialDelay = TimeSpan.Zero,
        MaxDelay = TimeSpan.Zero,
        Multiplier = 1.0,
        JitterFactor = 0.0
    };

    public void Validate()
    {
        if (InitialDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(InitialDelay), "Initial delay cannot be negative.");
        }

        if (MaxDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxDelay), "Max delay cannot be negative.");
        }

        if (Multiplier < 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(Multiplier), "Multiplier must be at least 1.0.");
        }

        if (JitterFactor is < 0.0 or > 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(JitterFactor), "Jitter factor must be between 0 and 1.");
        }
    }
}
