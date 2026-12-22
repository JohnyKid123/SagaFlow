using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SagaFlow.Application.Abstractions;

namespace SagaFlow.Infrastructure.Hosting;

/// <summary>
/// Polls for pending sagas, due retries, and crash-recovery candidates.
/// </summary>
public sealed class SagaWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<SagaWorkerOptions> _options;
    private readonly ILogger<SagaWorker> _logger;

    public SagaWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<SagaWorkerOptions> options,
        ILogger<SagaWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Value.Enabled)
        {
            _logger.LogInformation("Saga worker is disabled.");
            return;
        }

        _logger.LogInformation("Saga worker started with poll interval {Interval}", _options.Value.PollInterval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PollOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Saga worker poll failed.");
            }

            try
            {
                await Task.Delay(_options.Value.PollInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async Task<int> PollOnceAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var orchestrator = scope.ServiceProvider.GetRequiredService<ISagaOrchestrator>();
        return await orchestrator.ProcessDueWorkAsync(cancellationToken).ConfigureAwait(false);
    }
}
