using SagaFlow.Application.Abstractions;
using SagaFlow.Application.Exceptions;
using SagaFlow.Application.Serialization;
using SagaFlow.Domain.Entities;
using SagaFlow.Domain.Enums;

namespace SagaFlow.Application.Demo.OrderFulfillment;

internal abstract class OrderFulfillmentHandlerBase
{
    protected OrderFulfillmentHandlerBase(OrderFulfillmentServices services)
    {
        Services = services;
    }

    protected OrderFulfillmentServices Services { get; }

    protected static OrderFulfillmentInput Parse(string inputJson)
    {
        var input = SagaJson.Deserialize<OrderFulfillmentInput>(inputJson);
        if (string.IsNullOrWhiteSpace(input.OrderId))
        {
            throw new PermanentSagaException("orderId is required.");
        }

        return input;
    }

    protected static async Task MaybeInjectForwardFaultAsync(
        OrderFulfillmentServices services,
        OrderFulfillmentInput input,
        string stepName,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var faults = input.Faults;
        if (faults is null)
        {
            return;
        }

        if (string.Equals(faults.TimeoutStep, stepName, StringComparison.OrdinalIgnoreCase))
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        }

        if (faults.TransientFailures is not null &&
            faults.TransientFailures.TryGetValue(stepName, out var transient) &&
            services.TryConsumeTransientFailure(idempotencyKey, transient))
        {
            throw new TransientSagaException($"Injected transient failure in {stepName}.");
        }

        if (string.Equals(faults.FailStep, stepName, StringComparison.OrdinalIgnoreCase))
        {
            throw new PermanentSagaException($"Injected permanent failure in {stepName}.");
        }
    }

    protected static void MaybeInjectCompensationFault(
        OrderFulfillmentServices services,
        OrderFulfillmentInput input,
        string stepName,
        string idempotencyKey)
    {
        var faults = input.Faults;
        if (faults is null)
        {
            return;
        }

        if (faults.FailCompensationTimes is not null &&
            faults.FailCompensationTimes.TryGetValue(stepName, out var times) &&
            services.TryConsumeCompensationFailure(idempotencyKey, times))
        {
            throw new PermanentSagaException($"Injected compensation failure in {stepName}.");
        }

        if (string.Equals(faults.FailCompensationStep, stepName, StringComparison.OrdinalIgnoreCase))
        {
            throw new PermanentSagaException($"Injected permanent compensation failure in {stepName}.");
        }
    }

    protected static string ForwardKey(SagaStepContext context) =>
        StepExecutionRecord.CreateIdempotencyKey(context.SagaId, context.StepIndex, context.StepName, StepDirection.Forward);
}

internal sealed class ReserveInventoryHandler : OrderFulfillmentHandlerBase, ISagaStepHandler
{
    public ReserveInventoryHandler(OrderFulfillmentServices services)
        : base(services)
    {
    }

    public string Name => OrderFulfillmentSaga.ReserveInventory;

    public async Task<string> ExecuteAsync(SagaStepContext context, CancellationToken cancellationToken)
    {
        var input = Parse(context.InputJson);
        await MaybeInjectForwardFaultAsync(Services, input, Name, context.IdempotencyKey, cancellationToken)
            .ConfigureAwait(false);

        var reservation = Services.Reserve(input.OrderId, input.Sku, input.Quantity, context.IdempotencyKey);
        return SagaJson.Serialize(new
        {
            reservation.OrderId,
            reservation.Sku,
            reservation.Quantity,
            reserved = true
        });
    }
}

internal sealed class ReleaseInventoryHandler : OrderFulfillmentHandlerBase, ISagaStepHandler
{
    public ReleaseInventoryHandler(OrderFulfillmentServices services)
        : base(services)
    {
    }

    public string Name => "ReleaseInventory";

    public Task<string> ExecuteAsync(SagaStepContext context, CancellationToken cancellationToken)
    {
        var input = Parse(context.InputJson);
        MaybeInjectCompensationFault(Services, input, OrderFulfillmentSaga.ReserveInventory, context.IdempotencyKey);
        Services.Release(ForwardKey(context), context.SagaId);
        return Task.FromResult(SagaJson.Serialize(new { released = true, input.OrderId }));
    }
}

internal sealed class ChargePaymentHandler : OrderFulfillmentHandlerBase, ISagaStepHandler
{
    public ChargePaymentHandler(OrderFulfillmentServices services)
        : base(services)
    {
    }

    public string Name => OrderFulfillmentSaga.ChargePayment;

    public async Task<string> ExecuteAsync(SagaStepContext context, CancellationToken cancellationToken)
    {
        var input = Parse(context.InputJson);
        await MaybeInjectForwardFaultAsync(Services, input, Name, context.IdempotencyKey, cancellationToken)
            .ConfigureAwait(false);

        if (input.Amount <= 0)
        {
            throw new PermanentSagaException("amount must be greater than zero.");
        }

        var charge = Services.Charge(input.OrderId, input.Amount, input.Currency, context.IdempotencyKey);
        return SagaJson.Serialize(new
        {
            charge.OrderId,
            charge.Amount,
            charge.Currency,
            charged = true
        });
    }
}

internal sealed class RefundPaymentHandler : OrderFulfillmentHandlerBase, ISagaStepHandler
{
    public RefundPaymentHandler(OrderFulfillmentServices services)
        : base(services)
    {
    }

    public string Name => "RefundPayment";

    public Task<string> ExecuteAsync(SagaStepContext context, CancellationToken cancellationToken)
    {
        var input = Parse(context.InputJson);
        MaybeInjectCompensationFault(Services, input, OrderFulfillmentSaga.ChargePayment, context.IdempotencyKey);
        Services.Refund(ForwardKey(context), context.SagaId);
        return Task.FromResult(SagaJson.Serialize(new { refunded = true, input.OrderId }));
    }
}

internal sealed class ScheduleShipmentHandler : OrderFulfillmentHandlerBase, ISagaStepHandler
{
    public ScheduleShipmentHandler(OrderFulfillmentServices services)
        : base(services)
    {
    }

    public string Name => OrderFulfillmentSaga.ScheduleShipment;

    public async Task<string> ExecuteAsync(SagaStepContext context, CancellationToken cancellationToken)
    {
        var input = Parse(context.InputJson);
        await MaybeInjectForwardFaultAsync(Services, input, Name, context.IdempotencyKey, cancellationToken)
            .ConfigureAwait(false);

        var shipment = Services.Schedule(input.OrderId, context.IdempotencyKey);
        return SagaJson.Serialize(new
        {
            shipment.OrderId,
            shipment.ShipmentId,
            scheduled = true
        });
    }
}

internal sealed class CancelShipmentHandler : OrderFulfillmentHandlerBase, ISagaStepHandler
{
    public CancelShipmentHandler(OrderFulfillmentServices services)
        : base(services)
    {
    }

    public string Name => "CancelShipment";

    public Task<string> ExecuteAsync(SagaStepContext context, CancellationToken cancellationToken)
    {
        var input = Parse(context.InputJson);
        MaybeInjectCompensationFault(Services, input, OrderFulfillmentSaga.ScheduleShipment, context.IdempotencyKey);
        Services.CancelShipment(ForwardKey(context), context.SagaId);
        return Task.FromResult(SagaJson.Serialize(new { cancelled = true, input.OrderId }));
    }
}

internal sealed class SendConfirmationHandler : OrderFulfillmentHandlerBase, ISagaStepHandler
{
    public SendConfirmationHandler(OrderFulfillmentServices services)
        : base(services)
    {
    }

    public string Name => OrderFulfillmentSaga.SendConfirmation;

    public async Task<string> ExecuteAsync(SagaStepContext context, CancellationToken cancellationToken)
    {
        var input = Parse(context.InputJson);
        await MaybeInjectForwardFaultAsync(Services, input, Name, context.IdempotencyKey, cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(input.Email))
        {
            throw new PermanentSagaException("email is required.");
        }

        var notice = Services.SendConfirmation(input.OrderId, input.Email, context.IdempotencyKey);
        return SagaJson.Serialize(new
        {
            notice.OrderId,
            notice.Email,
            sent = true
        });
    }
}

internal sealed class RetractConfirmationHandler : OrderFulfillmentHandlerBase, ISagaStepHandler
{
    public RetractConfirmationHandler(OrderFulfillmentServices services)
        : base(services)
    {
    }

    public string Name => "RetractConfirmation";

    public Task<string> ExecuteAsync(SagaStepContext context, CancellationToken cancellationToken)
    {
        var input = Parse(context.InputJson);
        MaybeInjectCompensationFault(Services, input, OrderFulfillmentSaga.SendConfirmation, context.IdempotencyKey);
        Services.RetractConfirmation(ForwardKey(context), context.SagaId);
        return Task.FromResult(SagaJson.Serialize(new { retracted = true, input.OrderId }));
    }
}
