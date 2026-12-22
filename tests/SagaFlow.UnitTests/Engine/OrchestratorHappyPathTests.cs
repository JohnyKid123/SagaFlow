using SagaFlow.Application.Demo.OrderFulfillment;
using SagaFlow.Domain.Enums;
using SagaFlow.UnitTests.Support;

namespace SagaFlow.UnitTests.Engine;

public sealed class OrchestratorHappyPathTests
{
    [Fact]
    public async Task Happy_path_completes_all_four_steps()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson());

        Assert.Equal(SagaStatus.Completed, saga.Status);
        Assert.Equal(4, saga.CurrentStepIndex);
        Assert.Equal(4, saga.Steps.Count(s => s.Direction == StepDirection.Forward && s.Status == StepExecutionStatus.Succeeded));
        Assert.Single(harness.Services.Reservations);
        Assert.Single(harness.Services.Charges);
        Assert.Single(harness.Services.Shipments);
        Assert.Single(harness.Services.Confirmations);
        Assert.False(harness.Services.Reservations.Values.Single().Released);
    }

    [Fact]
    public async Task Happy_path_records_step_outputs_and_idempotency_keys()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson());
        var reserve = saga.Steps.Single(s => s.StepName == OrderFulfillmentSaga.ReserveInventory);
        Assert.Contains("reserved", reserve.OutputJson, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(StepExecutionRecordKey(saga.Id, 0, OrderFulfillmentSaga.ReserveInventory), reserve.IdempotencyKey);
        Assert.True(reserve.AttemptCount >= 1);
        Assert.True(reserve.DurationMs >= 0);
    }

    [Fact]
    public async Task Start_without_immediate_processing_leaves_saga_pending()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson(), process: false);
        Assert.Equal(SagaStatus.Pending, saga.Status);
        Assert.Empty(saga.Steps);
    }

    [Fact]
    public async Task Process_due_work_starts_pending_sagas()
    {
        var harness = new OrchestratorHarness();
        var pending = await harness.StartAsync(OrchestratorHarness.OrderJson(), process: false);
        var processed = await harness.Orchestrator.ProcessDueWorkAsync(CancellationToken.None);
        Assert.True(processed >= 1);
        var completed = await harness.Orchestrator.GetRequiredAsync(pending.Id, CancellationToken.None);
        Assert.Equal(SagaStatus.Completed, completed.Status);
    }

    [Fact]
    public async Task Completed_saga_process_is_noop()
    {
        var harness = new OrchestratorHarness();
        var saga = await harness.StartAsync(OrchestratorHarness.OrderJson());
        var again = await harness.Orchestrator.ProcessAsync(saga.Id, CancellationToken.None);
        Assert.Equal(SagaStatus.Completed, again.Status);
        Assert.Equal(saga.Version, again.Version);
    }

    [Fact]
    public async Task Unknown_definition_throws()
    {
        var harness = new OrchestratorHarness();
        await Assert.ThrowsAsync<Application.Exceptions.UnknownSagaDefinitionException>(() =>
            harness.Orchestrator.StartAsync(
                new Application.Abstractions.StartSagaCommand
                {
                    DefinitionName = "Missing",
                    InputJson = "{}"
                },
                CancellationToken.None));
    }

    [Fact]
    public async Task Metrics_increment_on_successful_run()
    {
        var harness = new OrchestratorHarness();
        await harness.StartAsync(OrchestratorHarness.OrderJson());
        var snapshot = harness.Metrics.Snapshot();
        Assert.Equal(1, snapshot.SagasStarted);
        Assert.Equal(1, snapshot.SagasCompleted);
        Assert.Equal(4, snapshot.StepsSucceeded);
    }

    private static string StepExecutionRecordKey(Guid sagaId, int index, string name) =>
        SagaFlow.Domain.Entities.StepExecutionRecord.CreateIdempotencyKey(sagaId, index, name, StepDirection.Forward);
}
