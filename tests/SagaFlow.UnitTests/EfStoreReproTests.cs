using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SagaFlow.Application.Abstractions;
using SagaFlow.Application.Definitions;
using SagaFlow.Application.Demo.OrderFulfillment;
using SagaFlow.Application.Engine;
using SagaFlow.Application.Metrics;
using SagaFlow.Domain.Enums;
using SagaFlow.Infrastructure.Persistence;
using SagaFlow.Infrastructure.Time;

namespace SagaFlow.UnitTests;

public sealed class EfOrchestratorTests
{
    [Fact]
    public async Task Ef_backed_orchestrator_completes_order_saga()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sagaflow-ef-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<SagaFlowDbContext>()
            .UseSqlite($"Data Source={path}")
            .Options;

        await using var db = new SagaFlowDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var store = new EfSagaStore(db);
        var services = new OrderFulfillmentServices();
        var registry = new SagaDefinitionRegistry();
        registry.Register(OrderFulfillmentSaga.Create(services));

        var orchestrator = new SagaOrchestrator(
            store,
            registry,
            new SystemClock(),
            new ImmediateDelay(),
            new SystemRandomSource(),
            new InMemorySagaMetrics(),
            new SagaExecutionGate(),
            Options.Create(new SagaOrchestratorOptions()),
            NullLogger<SagaOrchestrator>.Instance);

        var started = await orchestrator.StartAsync(new StartSagaCommand
        {
            DefinitionName = OrderFulfillmentSaga.Name,
            InputJson = """{"orderId":"ORD-1","customerId":"C1","sku":"SKU-42","quantity":1,"amount":49.99,"currency":"USD","email":"buyer@example.com"}""",
            ProcessImmediately = true
        }, CancellationToken.None);

        Assert.Equal(SagaStatus.Completed, started.Status);
        Assert.Equal(4, started.Steps.Count(s => s.Direction == StepDirection.Forward));
    }

    [Fact]
    public async Task Ef_backed_orchestrator_compensates_on_payment_failure()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sagaflow-ef-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<SagaFlowDbContext>()
            .UseSqlite($"Data Source={path}")
            .Options;

        await using var db = new SagaFlowDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var store = new EfSagaStore(db);
        var services = new OrderFulfillmentServices();
        var registry = new SagaDefinitionRegistry();
        registry.Register(OrderFulfillmentSaga.Create(services));

        var orchestrator = new SagaOrchestrator(
            store,
            registry,
            new SystemClock(),
            new ImmediateDelay(),
            new SystemRandomSource(),
            new InMemorySagaMetrics(),
            new SagaExecutionGate(),
            Options.Create(new SagaOrchestratorOptions()),
            NullLogger<SagaOrchestrator>.Instance);

        var started = await orchestrator.StartAsync(new StartSagaCommand
        {
            DefinitionName = OrderFulfillmentSaga.Name,
            InputJson = """{"orderId":"ORD-2","customerId":"C1","sku":"SKU-42","quantity":1,"amount":49.99,"currency":"USD","email":"buyer@example.com","faults":{"failStep":"ChargePayment"}}""",
            ProcessImmediately = true
        }, CancellationToken.None);

        Assert.Equal(SagaStatus.Compensated, started.Status);
        Assert.True(services.Reservations.Values.Single().Released);
    }

    private sealed class ImmediateDelay : IDelay
    {
        public Task Delay(TimeSpan delay, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
