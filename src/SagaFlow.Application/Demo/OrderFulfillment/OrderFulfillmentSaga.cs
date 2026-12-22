using SagaFlow.Application.Definitions;
using SagaFlow.Domain.Models;

namespace SagaFlow.Application.Demo.OrderFulfillment;

public static class OrderFulfillmentSaga
{
    public const string Name = "OrderFulfillment";
    public const string ReserveInventory = "ReserveInventory";
    public const string ChargePayment = "ChargePayment";
    public const string ScheduleShipment = "ScheduleShipment";
    public const string SendConfirmation = "SendConfirmation";

    public static SagaDefinition Create(OrderFulfillmentServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var backoff = new BackoffPolicy
        {
            InitialDelay = TimeSpan.FromMilliseconds(50),
            MaxDelay = TimeSpan.FromSeconds(1),
            Multiplier = 2.0,
            JitterFactor = 0.2
        };

        return new SagaDefinition
        {
            Name = Name,
            Version = 1,
            Description = "Reserve inventory, charge payment, schedule shipment, and send confirmation. Failures compensate in reverse order.",
            Steps =
            [
                new SagaStep
                {
                    Name = ReserveInventory,
                    Action = new ReserveInventoryHandler(services),
                    Compensation = new ReleaseInventoryHandler(services),
                    Timeout = TimeSpan.FromSeconds(5),
                    MaxRetries = 3,
                    Backoff = backoff
                },
                new SagaStep
                {
                    Name = ChargePayment,
                    Action = new ChargePaymentHandler(services),
                    Compensation = new RefundPaymentHandler(services),
                    Timeout = TimeSpan.FromSeconds(5),
                    MaxRetries = 3,
                    Backoff = backoff
                },
                new SagaStep
                {
                    Name = ScheduleShipment,
                    Action = new ScheduleShipmentHandler(services),
                    Compensation = new CancelShipmentHandler(services),
                    Timeout = TimeSpan.FromSeconds(5),
                    MaxRetries = 3,
                    Backoff = backoff
                },
                new SagaStep
                {
                    Name = SendConfirmation,
                    Action = new SendConfirmationHandler(services),
                    Compensation = new RetractConfirmationHandler(services),
                    Timeout = TimeSpan.FromSeconds(5),
                    MaxRetries = 3,
                    Backoff = backoff
                }
            ]
        };
    }
}
