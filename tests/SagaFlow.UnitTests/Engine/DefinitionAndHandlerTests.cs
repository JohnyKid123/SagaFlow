using SagaFlow.Application.Definitions;
using SagaFlow.Application.Demo.OrderFulfillment;
using SagaFlow.Application.Exceptions;
using SagaFlow.Domain.Models;

namespace SagaFlow.UnitTests.Engine;

public sealed class DefinitionAndHandlerTests
{
    [Fact]
    public void Order_fulfillment_definition_exposes_four_steps_with_compensations()
    {
        var definition = OrderFulfillmentSaga.Create(new OrderFulfillmentServices());
        Assert.Equal(4, definition.Steps.Count);
        Assert.All(definition.Steps, s => Assert.NotNull(s.Compensation));
        Assert.Equal(
            [
                OrderFulfillmentSaga.ReserveInventory,
                OrderFulfillmentSaga.ChargePayment,
                OrderFulfillmentSaga.ScheduleShipment,
                OrderFulfillmentSaga.SendConfirmation
            ],
            definition.Steps.Select(s => s.Name).ToArray());
    }

    [Fact]
    public void Registry_lists_blueprints()
    {
        var registry = new SagaDefinitionRegistry();
        registry.Register(OrderFulfillmentSaga.Create(new OrderFulfillmentServices()));
        var blueprints = registry.ListBlueprints();
        Assert.Single(blueprints);
        Assert.Equal(4, blueprints[0].Steps.Count);
        Assert.Equal("RefundPayment", blueprints[0].Steps[1].CompensationHandler);
    }

    [Fact]
    public void Duplicate_definition_registration_throws()
    {
        var registry = new SagaDefinitionRegistry();
        var definition = OrderFulfillmentSaga.Create(new OrderFulfillmentServices());
        registry.Register(definition);
        Assert.Throws<InvalidOperationException>(() => registry.Register(definition));
    }

    [Fact]
    public void Definition_without_steps_is_invalid()
    {
        var definition = new SagaDefinition
        {
            Name = "Empty",
            Steps = []
        };
        Assert.Throws<InvalidOperationException>(() => definition.Validate());
    }

    [Fact]
    public void Duplicate_step_names_are_invalid()
    {
        var services = new OrderFulfillmentServices();
        var source = OrderFulfillmentSaga.Create(services);
        var definition = new SagaDefinition
        {
            Name = "Dup",
            Steps =
            [
                source.Steps[0],
                source.Steps[0]
            ]
        };
        Assert.Throws<InvalidOperationException>(() => definition.Validate());
    }

    [Fact]
    public async Task Reserve_is_idempotent_for_the_same_key()
    {
        var services = new OrderFulfillmentServices();
        services.SetStock("SKU-42", 5);
        var first = services.Reserve("ORD-1", "SKU-42", 1, "key");
        var second = services.Reserve("ORD-1", "SKU-42", 1, "key");
        Assert.Same(first, second);
        Assert.Equal(4, services.GetStock("SKU-42"));
        await Task.CompletedTask;
    }

    [Fact]
    public void Release_is_idempotent()
    {
        var services = new OrderFulfillmentServices();
        services.SetStock("SKU-42", 5);
        services.Reserve("ORD-1", "SKU-42", 2, "key");
        services.Release("key", Guid.NewGuid());
        services.Release("key", Guid.NewGuid());
        Assert.Equal(5, services.GetStock("SKU-42"));
    }

    [Fact]
    public void Backoff_policy_rejects_invalid_jitter()
    {
        var policy = new BackoffPolicy { JitterFactor = 1.5 };
        Assert.Throws<ArgumentOutOfRangeException>(() => policy.Validate());
    }

    [Fact]
    public void Unknown_definition_lookup_throws()
    {
        var registry = new SagaDefinitionRegistry();
        Assert.Throws<UnknownSagaDefinitionException>(() => registry.GetRequired("nope"));
    }
}
