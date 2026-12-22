namespace SagaFlow.Infrastructure.Hosting;

public sealed class SagaWorkerOptions
{
    public const string SectionName = "SagaFlow:Worker";

    public bool Enabled { get; set; } = true;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);
}
