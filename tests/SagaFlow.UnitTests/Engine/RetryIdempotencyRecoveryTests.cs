using SagaFlow.Application.Demo.OrderFulfillment;
using SagaFlow.Domain.Entities;
using SagaFlow.Domain.Enums;
using SagaFlow.Domain.Exceptions;
using SagaFlow.UnitTests.Support;

namespace SagaFlow.UnitTests.Engine;

public sealed class RetryIdempotencyRecoveryTests
{
    [Fact]
    public async Task Transient_failures_retry_then_succeed()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson(
            transientFailures: new Dictionary<string, int> { [OrderFulfillmentSaga.ChargePayment] = 2 }));

        Assert.Equal(SagaStatus.Completed, saga.Status);
        var charge = saga.Steps.Single(s => s.StepName == OrderFulfillmentSaga.ChargePayment && s.Direction == StepDirection.Forward);
        Assert.Equal(3, charge.AttemptCount);
        Assert.True(harness.Delay.Delays.Count >= 2);
        Assert.True(harness.Metrics.Snapshot().StepRetries >= 2);
    }

    [Fact]
    public async Task Retry_exhaustion_triggers_compensation()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson(
            transientFailures: new Dictionary<string, int> { [OrderFulfillmentSaga.ChargePayment] = 10 }));

        Assert.Equal(SagaStatus.Compensated, saga.Status);
        var charge = saga.Steps.Single(s => s.StepName == OrderFulfillmentSaga.ChargePayment && s.Direction == StepDirection.Forward);
        Assert.Equal(3, charge.AttemptCount);
        Assert.Equal(StepExecutionStatus.Failed, charge.Status);
        Assert.True(harness.Services.Reservations.Values.Single().Released);
    }

    [Fact]
    public async Task Idempotent_start_returns_existing_saga()
    {
        var harness = new OrchestratorHarness();
        var first = await harness.StartAsync(OrchestratorHarness.OrderJson(), "idem-1");
        var second = await harness.StartAsync(OrchestratorHarness.OrderJson(orderId: "ORD-OTHER"), "idem-1");
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, harness.Metrics.Snapshot().SagasStarted);
        Assert.Single(harness.Services.Charges);
    }

    [Fact]
    public async Task Idempotent_step_execution_does_not_double_reserve()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson());
        var stockAfterFirst = harness.Services.GetStock("SKU-42");

        var reloaded = await harness.Store.GetAsync(saga.Id, CancellationToken.None);
        Assert.NotNull(reloaded);
        reloaded!.Status = SagaStatus.Running;
        reloaded.CurrentStepIndex = 0;
        reloaded.CompletedAt = null;
        reloaded.LeaseExpiresAt = harness.Clock.UtcNow.AddMinutes(-1);
        harness.Store.Seed(reloaded);

        var replayed = await harness.Orchestrator.ProcessAsync(saga.Id, CancellationToken.None);
        Assert.Equal(SagaStatus.Completed, replayed.Status);
        Assert.Equal(stockAfterFirst, harness.Services.GetStock("SKU-42"));
        Assert.Single(harness.Services.Reservations);
        Assert.Single(harness.Services.Charges);
    }

    [Fact]
    public async Task Crash_recovery_continues_from_persisted_checkpoint()
    {
        var harness = new OrchestratorHarness();
        var pending = await harness.StartAsync(OrchestratorHarness.OrderJson(), process: false);
        var now = harness.Clock.UtcNow;

        var crashed = await harness.Store.GetAsync(pending.Id, CancellationToken.None);
        Assert.NotNull(crashed);
        crashed!.Status = SagaStatus.Running;
        crashed.StartedAt = now;
        crashed.CurrentStepIndex = 1;
        crashed.UpdatedAt = now.AddSeconds(-30);
        crashed.LeaseExpiresAt = now.AddSeconds(-1);
        crashed.LeaseOwner = "dead-worker";
        var reserve = StepExecutionRecord.Create(crashed.Id, 0, OrderFulfillmentSaga.ReserveInventory, StepDirection.Forward, crashed.InputJson, now);
        reserve.Status = StepExecutionStatus.Succeeded;
        reserve.AttemptCount = 1;
        reserve.OutputJson = """{"reserved":true}""";
        crashed.Steps.Add(reserve);
        harness.Services.Reserve("ORD-1", "SKU-42", 1, reserve.IdempotencyKey);
        harness.Store.Seed(crashed);

        harness.Clock.Advance(TimeSpan.FromSeconds(10));
        var recovered = await harness.Orchestrator.RecoverStuckSagasAsync(CancellationToken.None);
        Assert.Equal(1, recovered);

        var saga = await harness.Orchestrator.GetRequiredAsync(pending.Id, CancellationToken.None);
        Assert.Equal(SagaStatus.Completed, saga.Status);
        Assert.Single(harness.Services.Charges);
        Assert.Single(harness.Services.Shipments);
        Assert.Equal(1, harness.Metrics.Snapshot().Recoveries);
    }

    [Fact]
    public async Task Crash_recovery_resumes_compensation_from_checkpoint()
    {
        var harness = new OrchestratorHarness();
        var pending = await harness.StartAsync(OrchestratorHarness.OrderJson(failStep: OrderFulfillmentSaga.ScheduleShipment), process: false);
        var now = harness.Clock.UtcNow;
        var crashed = await harness.Store.GetAsync(pending.Id, CancellationToken.None);
        Assert.NotNull(crashed);

        crashed!.Status = SagaStatus.Compensating;
        crashed.StartedAt = now;
        crashed.CurrentStepIndex = 2;
        crashed.CompensationStepIndex = 1;
        crashed.UpdatedAt = now.AddSeconds(-30);
        crashed.LeaseExpiresAt = now.AddSeconds(-1);
        crashed.Error = "Injected permanent failure in ScheduleShipment.";

        var reserve = SucceededForward(crashed, 0, OrderFulfillmentSaga.ReserveInventory, now);
        var charge = SucceededForward(crashed, 1, OrderFulfillmentSaga.ChargePayment, now);
        crashed.Steps.Add(reserve);
        crashed.Steps.Add(charge);
        harness.Services.Reserve("ORD-1", "SKU-42", 1, reserve.IdempotencyKey);
        harness.Services.Charge("ORD-1", 49.99m, "USD", charge.IdempotencyKey);
        harness.Store.Seed(crashed);

        harness.Clock.Advance(TimeSpan.FromSeconds(10));
        await harness.Orchestrator.RecoverStuckSagasAsync(CancellationToken.None);
        var saga = await harness.Orchestrator.GetRequiredAsync(pending.Id, CancellationToken.None);
        Assert.Equal(SagaStatus.Compensated, saga.Status);
        Assert.True(harness.Services.Charges.Values.Single().Refunded);
        Assert.True(harness.Services.Reservations.Values.Single().Released);
    }

    [Fact]
    public async Task Optimistic_concurrency_conflict_is_detected()
    {
        var store = new InMemorySagaStore();
        var saga = SagaInstance.Create("OrderFulfillment", 1, "{}", null, DateTimeOffset.UtcNow);
        await store.AddAsync(saga, CancellationToken.None);
        var first = await store.GetAsync(saga.Id, CancellationToken.None);
        var second = await store.GetAsync(saga.Id, CancellationToken.None);
        Assert.NotNull(first);
        Assert.NotNull(second);
        first!.Error = "one";
        await store.UpdateAsync(first, CancellationToken.None);
        second!.Error = "two";
        await Assert.ThrowsAsync<SagaConcurrencyException>(() => store.UpdateAsync(second, CancellationToken.None));
    }

    [Fact]
    public async Task Cancel_pending_saga_marks_compensated()
    {
        var harness = new OrchestratorHarness();
        var pending = await harness.StartAsync(OrchestratorHarness.OrderJson(), process: false);
        var cancelled = await harness.Orchestrator.CancelAsync(pending.Id, CancellationToken.None);
        Assert.Equal(SagaStatus.Compensated, cancelled.Status);
        Assert.True(cancelled.CancelRequested);
    }

    [Fact]
    public async Task Cancel_completed_saga_conflicts()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson());
        await Assert.ThrowsAsync<Application.Exceptions.SagaConflictException>(() =>
            harness.Orchestrator.CancelAsync(saga.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Missing_saga_throws_not_found()
    {
        var harness = new OrchestratorHarness();
        await Assert.ThrowsAsync<Application.Exceptions.SagaNotFoundException>(() =>
            harness.Orchestrator.GetRequiredAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task Invalid_order_amount_compensates()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson(amount: 0));
        Assert.Equal(SagaStatus.Compensated, saga.Status);
        Assert.True(harness.Services.Reservations.Values.Single().Released);
    }

    private static StepExecutionRecord SucceededForward(SagaInstance saga, int index, string name, DateTimeOffset now)
    {
        var record = StepExecutionRecord.Create(saga.Id, index, name, StepDirection.Forward, saga.InputJson, now);
        record.Status = StepExecutionStatus.Succeeded;
        record.AttemptCount = 1;
        record.OutputJson = "{}";
        return record;
    }
}
