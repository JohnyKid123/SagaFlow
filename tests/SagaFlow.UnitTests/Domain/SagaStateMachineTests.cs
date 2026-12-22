using SagaFlow.Domain.Entities;
using SagaFlow.Domain.Enums;
using SagaFlow.Domain.Exceptions;
using SagaFlow.Domain.StateMachine;

namespace SagaFlow.UnitTests.Domain;

public sealed class SagaStateMachineTests
{
    [Theory]
    [InlineData(SagaStatus.Pending, SagaStatus.Running)]
    [InlineData(SagaStatus.Pending, SagaStatus.Compensated)]
    [InlineData(SagaStatus.Running, SagaStatus.Completed)]
    [InlineData(SagaStatus.Running, SagaStatus.Compensating)]
    [InlineData(SagaStatus.Compensating, SagaStatus.Compensated)]
    [InlineData(SagaStatus.Compensating, SagaStatus.Faulted)]
    [InlineData(SagaStatus.Faulted, SagaStatus.Running)]
    [InlineData(SagaStatus.Faulted, SagaStatus.Compensating)]
    public void Allows_legal_transitions(SagaStatus from, SagaStatus to)
    {
        Assert.True(SagaStateMachine.CanTransition(from, to));
    }

    [Theory]
    [InlineData(SagaStatus.Completed, SagaStatus.Running)]
    [InlineData(SagaStatus.Compensated, SagaStatus.Compensating)]
    [InlineData(SagaStatus.Pending, SagaStatus.Completed)]
    [InlineData(SagaStatus.Running, SagaStatus.Pending)]
    [InlineData(SagaStatus.Faulted, SagaStatus.Completed)]
    public void Rejects_illegal_transitions(SagaStatus from, SagaStatus to)
    {
        Assert.False(SagaStateMachine.CanTransition(from, to));
        Assert.Throws<InvalidSagaTransitionException>(() => SagaStateMachine.EnsureCanTransition(from, to));
    }

    [Fact]
    public void Completed_and_compensated_are_terminal()
    {
        Assert.True(SagaStateMachine.IsTerminal(SagaStatus.Completed));
        Assert.True(SagaStateMachine.IsTerminal(SagaStatus.Compensated));
        Assert.False(SagaStateMachine.IsTerminal(SagaStatus.Faulted));
        Assert.True(SagaStateMachine.IsActive(SagaStatus.Running));
    }

    [Fact]
    public void Instance_create_starts_pending_with_version_one()
    {
        var now = DateTimeOffset.UtcNow;
        var saga = SagaInstance.Create("OrderFulfillment", 1, "{}", "key-1", now);
        Assert.Equal(SagaStatus.Pending, saga.Status);
        Assert.Equal(1, saga.Version);
        Assert.Equal("key-1", saga.IdempotencyKey);
        Assert.Equal(0, saga.CurrentStepIndex);
    }

    [Fact]
    public void Instance_transition_updates_timestamps()
    {
        var now = DateTimeOffset.UtcNow;
        var saga = SagaInstance.Create("OrderFulfillment", 1, "{}", null, now);
        saga.TransitionTo(SagaStatus.Running, now.AddSeconds(1));
        Assert.Equal(SagaStatus.Running, saga.Status);
        Assert.NotNull(saga.StartedAt);
        saga.TransitionTo(SagaStatus.Completed, now.AddSeconds(2));
        Assert.NotNull(saga.CompletedAt);
    }

    [Fact]
    public void Step_idempotency_key_is_stable_and_direction_specific()
    {
        var sagaId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var forward = StepExecutionRecord.CreateIdempotencyKey(sagaId, 1, "ChargePayment", StepDirection.Forward);
        var compensate = StepExecutionRecord.CreateIdempotencyKey(sagaId, 1, "ChargePayment", StepDirection.Compensation);
        Assert.Equal("aaaaaaaabbbbccccddddeeeeeeeeeeee:1:ChargePayment:forward", forward);
        Assert.Equal("aaaaaaaabbbbccccddddeeeeeeeeeeee:1:ChargePayment:compensate", compensate);
        Assert.NotEqual(forward, compensate);
    }
}
