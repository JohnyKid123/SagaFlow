using SagaFlow.Domain.Models;
using SagaFlow.Domain.Retry;

namespace SagaFlow.UnitTests.Domain;

public sealed class BackoffCalculatorTests
{
    [Fact]
    public void First_attempt_uses_initial_delay_without_jitter_when_sample_is_zero()
    {
        var policy = new BackoffPolicy
        {
            InitialDelay = TimeSpan.FromMilliseconds(100),
            MaxDelay = TimeSpan.FromSeconds(5),
            Multiplier = 2,
            JitterFactor = 0.2
        };

        var delay = BackoffCalculator.ComputeDelay(policy, 1, 0);
        Assert.Equal(100, delay.TotalMilliseconds, 3);
    }

    [Fact]
    public void Delay_grows_exponentially()
    {
        var policy = new BackoffPolicy
        {
            InitialDelay = TimeSpan.FromMilliseconds(100),
            MaxDelay = TimeSpan.FromSeconds(10),
            Multiplier = 2,
            JitterFactor = 0
        };

        Assert.Equal(100, BackoffCalculator.ComputeDelay(policy, 1, 0).TotalMilliseconds, 3);
        Assert.Equal(200, BackoffCalculator.ComputeDelay(policy, 2, 0).TotalMilliseconds, 3);
        Assert.Equal(400, BackoffCalculator.ComputeDelay(policy, 3, 0).TotalMilliseconds, 3);
    }

    [Fact]
    public void Delay_is_capped_by_max_delay()
    {
        var policy = new BackoffPolicy
        {
            InitialDelay = TimeSpan.FromMilliseconds(100),
            MaxDelay = TimeSpan.FromMilliseconds(250),
            Multiplier = 2,
            JitterFactor = 0
        };

        Assert.Equal(250, BackoffCalculator.ComputeDelay(policy, 5, 0).TotalMilliseconds, 3);
    }

    [Fact]
    public void Jitter_adds_up_to_jitter_factor()
    {
        var policy = new BackoffPolicy
        {
            InitialDelay = TimeSpan.FromMilliseconds(100),
            MaxDelay = TimeSpan.FromSeconds(5),
            Multiplier = 2,
            JitterFactor = 0.5
        };

        var delay = BackoffCalculator.ComputeDelay(policy, 1, 1);
        Assert.Equal(150, delay.TotalMilliseconds, 3);
    }

    [Fact]
    public void None_policy_returns_zero()
    {
        Assert.Equal(TimeSpan.Zero, BackoffCalculator.ComputeDelay(BackoffPolicy.None, 3, 1));
    }

    [Fact]
    public void Invalid_attempt_throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BackoffCalculator.ComputeDelay(BackoffPolicy.Default, 0, 0));
    }
}
