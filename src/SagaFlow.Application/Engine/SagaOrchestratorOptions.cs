namespace SagaFlow.Application.Engine;

public sealed class SagaOrchestratorOptions
{
    public const string SectionName = "SagaFlow:Orchestrator";

    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan StuckThreshold { get; set; } = TimeSpan.FromSeconds(15);

    public int MaxConcurrencyRetries { get; set; } = 5;

    public int PollBatchSize { get; set; } = 20;

    public string InstanceId { get; set; } = $"{Environment.MachineName}:{Environment.ProcessId}";
}
