using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SagaFlow.Application.Abstractions;
using SagaFlow.Application.Engine;
using SagaFlow.Infrastructure.Hosting;
using SagaFlow.Infrastructure.Persistence;
using SagaFlow.Infrastructure.Time;

namespace SagaFlow.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddSagaFlowInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<SagaOrchestratorOptions>(configuration.GetSection(SagaOrchestratorOptions.SectionName));
        services.Configure<SagaWorkerOptions>(configuration.GetSection(SagaWorkerOptions.SectionName));

        var connectionString = configuration.GetConnectionString("SagaFlow")
            ?? "Data Source=sagaflow.db";

        services.AddDbContext<SagaFlowDbContext>(options =>
        {
            if (IsPostgres(connectionString))
            {
                options.UseNpgsql(connectionString);
            }
            else
            {
                options.UseSqlite(connectionString);
            }
        });

        services.AddScoped<ISagaStore, EfSagaStore>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IDelay, TaskDelay>();
        services.AddSingleton<IRandomSource, SystemRandomSource>();
        services.AddHostedService<SagaWorker>();
        services.AddHealthChecks().AddDbContextCheck<SagaFlowDbContext>("database");
        return services;
    }

    public static bool IsPostgres(string connectionString) =>
        connectionString.Contains("Host=", StringComparison.OrdinalIgnoreCase) ||
        connectionString.Contains("Server=", StringComparison.OrdinalIgnoreCase) ||
        connectionString.Contains("Username=", StringComparison.OrdinalIgnoreCase);
}
