using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SagaFlow.Application.Abstractions;
using SagaFlow.Application.Definitions;
using SagaFlow.Application.Demo.OrderFulfillment;
using SagaFlow.Application.Engine;
using SagaFlow.Application.Metrics;

namespace SagaFlow.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddSagaFlowApplication(this IServiceCollection services)
    {
        services.AddOptions<SagaOrchestratorOptions>();
        services.TryAddSingleton<ISagaMetrics, InMemorySagaMetrics>();
        services.TryAddSingleton<SagaExecutionGate>();
        services.TryAddSingleton<OrderFulfillmentServices>();
        services.TryAddSingleton<ISagaDefinitionRegistry>(sp =>
        {
            var registry = new SagaDefinitionRegistry();
            registry.Register(OrderFulfillmentSaga.Create(sp.GetRequiredService<OrderFulfillmentServices>()));
            return registry;
        });
        services.TryAddScoped<ISagaOrchestrator, SagaOrchestrator>();
        return services;
    }
}
