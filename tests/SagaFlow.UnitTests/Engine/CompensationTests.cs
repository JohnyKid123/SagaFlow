using SagaFlow.Application.Demo.OrderFulfillment;
using SagaFlow.Domain.Enums;
using SagaFlow.UnitTests.Support;

namespace SagaFlow.UnitTests.Engine;

public sealed class CompensationTests
{
    [Fact]
    public async Task Failure_at_step_2_compensates_only_reserve()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson(failStep: OrderFulfillmentSaga.ChargePayment));

        Assert.Equal(SagaStatus.Compensated, saga.Status);
        Assert.True(harness.Services.Reservations.Values.Single().Released);
        Assert.Empty(harness.Services.Charges);
        Assert.Equal([OrderFulfillmentSaga.ReserveInventory], harness.Services.GetCompensationOrder(saga.Id));
    }

    [Fact]
    public async Task Failure_at_step_3_compensates_payment_then_inventory()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson(failStep: OrderFulfillmentSaga.ScheduleShipment));

        Assert.Equal(SagaStatus.Compensated, saga.Status);
        Assert.True(harness.Services.Charges.Values.Single().Refunded);
        Assert.True(harness.Services.Reservations.Values.Single().Released);
        Assert.Equal(
            [OrderFulfillmentSaga.ChargePayment, OrderFulfillmentSaga.ReserveInventory],
            harness.Services.GetCompensationOrder(saga.Id));
    }

    [Fact]
    public async Task Failure_at_step_4_compensates_in_strict_reverse_order()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson(failStep: OrderFulfillmentSaga.SendConfirmation));

        Assert.Equal(SagaStatus.Compensated, saga.Status);
        Assert.True(harness.Services.Shipments.Values.Single().Cancelled);
        Assert.True(harness.Services.Charges.Values.Single().Refunded);
        Assert.True(harness.Services.Reservations.Values.Single().Released);
        Assert.Equal(
            [
                OrderFulfillmentSaga.ScheduleShipment,
                OrderFulfillmentSaga.ChargePayment,
                OrderFulfillmentSaga.ReserveInventory
            ],
            harness.Services.GetCompensationOrder(saga.Id));
    }

    [Fact]
    public async Task Compensation_records_are_persisted_for_each_undone_step()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson(failStep: OrderFulfillmentSaga.ScheduleShipment));
        var compensations = saga.Steps.Where(s => s.Direction == StepDirection.Compensation).OrderByDescending(s => s.StepIndex).ToArray();
        Assert.Equal(2, compensations.Length);
        Assert.All(compensations, c => Assert.Equal(StepExecutionStatus.Compensated, c.Status));
    }

    [Fact]
    public async Task Compensation_failure_moves_saga_to_faulted_dlq()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson(
            failStep: OrderFulfillmentSaga.ScheduleShipment,
            failCompensationStep: OrderFulfillmentSaga.ChargePayment));

        Assert.Equal(SagaStatus.Faulted, saga.Status);
        Assert.Contains("compensation", saga.Error, StringComparison.OrdinalIgnoreCase);
        Assert.False(harness.Services.Reservations.Values.Single().Released);
        Assert.Equal(1, harness.Metrics.Snapshot().SagasFaulted);
    }

    [Fact]
    public async Task Resume_from_dlq_retries_failed_compensation_and_finishes()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson(
            failStep: OrderFulfillmentSaga.ScheduleShipment,
            failCompensationTimes: new Dictionary<string, int> { [OrderFulfillmentSaga.ChargePayment] = 1 }));

        Assert.Equal(SagaStatus.Faulted, saga.Status);

        var resumed = await harness.Orchestrator.ResumeAsync(saga.Id, null, CancellationToken.None);
        Assert.Equal(SagaStatus.Compensated, resumed.Status);
        Assert.True(harness.Services.Charges.Values.Single().Refunded);
        Assert.True(harness.Services.Reservations.Values.Single().Released);
        Assert.Equal(1, harness.Metrics.Snapshot().Resumes);
    }

    [Fact]
    public async Task Resume_with_clear_faults_allows_permanent_compensation_fault_to_succeed()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson(
            failStep: OrderFulfillmentSaga.ScheduleShipment,
            failCompensationStep: OrderFulfillmentSaga.ChargePayment));
        Assert.Equal(SagaStatus.Faulted, saga.Status);

        var resumed = await harness.Orchestrator.ResumeAsync(
            saga.Id,
            new Application.Abstractions.ResumeSagaCommand { ClearFaults = true },
            CancellationToken.None);

        Assert.Equal(SagaStatus.Compensated, resumed.Status);
    }

    [Fact]
    public async Task Resume_non_faulted_saga_conflicts()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson());
        await Assert.ThrowsAsync<Application.Exceptions.SagaConflictException>(() =>
            harness.Orchestrator.ResumeAsync(saga.Id, null, CancellationToken.None));
    }

    [Fact]
    public async Task Failure_at_first_step_compensates_nothing()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson(failStep: OrderFulfillmentSaga.ReserveInventory));
        Assert.Equal(SagaStatus.Compensated, saga.Status);
        Assert.Empty(harness.Services.Reservations);
        Assert.Empty(harness.Services.GetCompensationOrder(saga.Id));
    }
}
