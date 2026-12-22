using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SagaFlow.Application.Abstractions;
using SagaFlow.Application.Definitions;
using SagaFlow.Application.Demo.OrderFulfillment;
using SagaFlow.Application.Engine;
using SagaFlow.Application.Metrics;
using SagaFlow.Application.Serialization;

namespace SagaFlow.UnitTests.Support;

internal sealed class FakeClock : IClock
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    public void Advance(TimeSpan delta) => UtcNow = UtcNow.Add(delta);
}

internal sealed class ImmediateDelay : IDelay
{
    public List<TimeSpan> Delays { get; } = [];

    public Task Delay(TimeSpan delay, CancellationToken cancellationToken)
    {
        Delays.Add(delay);
        return Task.CompletedTask;
    }
}

internal sealed class FixedRandom : IRandomSource
{
    public double NextUnit() => 0.5;
}

internal sealed class OrchestratorHarness
{
    public InMemorySagaStore Store { get; } = new();

    public OrderFulfillmentServices Services { get; } = new();

    public SagaDefinitionRegistry Registry { get; } = new();

    public FakeClock Clock { get; } = new();

    public ImmediateDelay Delay { get; } = new();

    public InMemorySagaMetrics Metrics { get; } = new();

    public SagaOrchestrator Orchestrator { get; }

    public OrchestratorHarness()
    {
        Registry.Register(OrderFulfillmentSaga.Create(Services));
        Orchestrator = new SagaOrchestrator(
            Store,
            Registry,
            Clock,
            Delay,
            new FixedRandom(),
            Metrics,
            new SagaExecutionGate(),
            Options.Create(new SagaOrchestratorOptions
            {
                StuckThreshold = TimeSpan.FromSeconds(5),
                LeaseDuration = TimeSpan.FromSeconds(30)
            }),
            NullLogger<SagaOrchestrator>.Instance);
    }

    public static string OrderJson(
        string orderId = "ORD-1",
        string? failStep = null,
        string? failCompensationStep = null,
        Dictionary<string, int>? transientFailures = null,
        Dictionary<string, int>? failCompensationTimes = null,
        decimal amount = 49.99m,
        string email = "buyer@example.com")
    {
        var input = new OrderFulfillmentInput
        {
            OrderId = orderId,
            CustomerId = "CUST-1",
            Sku = "SKU-42",
            Quantity = 1,
            Amount = amount,
            Currency = "USD",
            Email = email,
            Faults = failStep is null && failCompensationStep is null && transientFailures is null && failCompensationTimes is null
                ? null
                : new OrderFaultInjection
                {
                    FailStep = failStep,
                    FailCompensationStep = failCompensationStep,
                    TransientFailures = transientFailures,
                    FailCompensationTimes = failCompensationTimes
                }
        };

        return SagaJson.Serialize(input);
    }

    public Task<SagaFlow.Domain.Entities.SagaInstance> StartAsync(string inputJson, string? idempotencyKey = null, bool process = true) =>
        Orchestrator.StartAsync(
            new StartSagaCommand
            {
                DefinitionName = OrderFulfillmentSaga.Name,
                InputJson = inputJson,
                IdempotencyKey = idempotencyKey,
                ProcessImmediately = process
            },
            CancellationToken.None);
}
