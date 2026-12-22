namespace SagaFlow.Application.Demo.OrderFulfillment;

public sealed class OrderFulfillmentInput
{
    public string OrderId { get; set; } = string.Empty;

    public string CustomerId { get; set; } = string.Empty;

    public string Sku { get; set; } = "SKU-DEFAULT";

    public int Quantity { get; set; } = 1;

    public decimal Amount { get; set; }

    public string Currency { get; set; } = "USD";

    public string Email { get; set; } = string.Empty;

    public OrderFaultInjection? Faults { get; set; }
}

public sealed class OrderFaultInjection
{
    /// <summary>
    /// Permanent forward-step failure: ReserveInventory, ChargePayment, ScheduleShipment, or SendConfirmation.
    /// </summary>
    public string? FailStep { get; set; }

    /// <summary>
    /// Permanent compensation failure for the named forward step.
    /// </summary>
    public string? FailCompensationStep { get; set; }

    /// <summary>
    /// Number of times a compensation should fail before succeeding. Used to demonstrate DLQ resume.
    /// </summary>
    public Dictionary<string, int>? FailCompensationTimes { get; set; }

    /// <summary>
    /// Transient failures before a forward step succeeds, keyed by step name.
    /// </summary>
    public Dictionary<string, int>? TransientFailures { get; set; }

    /// <summary>
    /// When set, the named step delays longer than its timeout.
    /// </summary>
    public string? TimeoutStep { get; set; }
}
