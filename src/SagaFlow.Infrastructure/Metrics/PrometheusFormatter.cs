using System.Globalization;
using System.Text;
using SagaFlow.Application.Abstractions;

namespace SagaFlow.Infrastructure.Metrics;

public static class PrometheusFormatter
{
    public static string Format(SagaMetricsSnapshot snapshot)
    {
        var sb = new StringBuilder();
        AppendCounter(sb, "sagaflow_sagas_started_total", "Sagas accepted by the orchestrator.", snapshot.SagasStarted);
        AppendCounter(sb, "sagaflow_sagas_completed_total", "Sagas that finished successfully.", snapshot.SagasCompleted);
        AppendCounter(sb, "sagaflow_sagas_compensated_total", "Sagas that completed reverse compensation.", snapshot.SagasCompensated);
        AppendCounter(sb, "sagaflow_sagas_faulted_total", "Sagas parked in the DLQ after compensation failure.", snapshot.SagasFaulted);
        AppendCounter(sb, "sagaflow_steps_succeeded_total", "Forward and compensation steps that succeeded.", snapshot.StepsSucceeded);
        AppendCounter(sb, "sagaflow_steps_failed_total", "Forward and compensation step failures.", snapshot.StepsFailed);
        AppendCounter(sb, "sagaflow_step_retries_total", "Retry attempts scheduled with backoff.", snapshot.StepRetries);
        AppendCounter(sb, "sagaflow_compensations_started_total", "Compensation workflows started.", snapshot.CompensationsStarted);
        AppendCounter(sb, "sagaflow_recoveries_total", "Stuck sagas recovered from persisted checkpoints.", snapshot.Recoveries);
        AppendCounter(sb, "sagaflow_resumes_total", "Manual DLQ resume requests.", snapshot.Resumes);
        return sb.ToString();
    }

    private static void AppendCounter(StringBuilder sb, string name, string help, long value)
    {
        sb.Append("# HELP ").Append(name).Append(' ').Append(help).Append('\n');
        sb.Append("# TYPE ").Append(name).Append(" counter\n");
        sb.Append(name).Append(' ').Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
    }
}
