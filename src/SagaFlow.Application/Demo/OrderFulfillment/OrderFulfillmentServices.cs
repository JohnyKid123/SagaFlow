using System.Collections.Concurrent;

namespace SagaFlow.Application.Demo.OrderFulfillment;

public sealed class InventoryReservation
{
    public required string OrderId { get; init; }

    public required string Sku { get; init; }

    public required int Quantity { get; init; }

    public required string IdempotencyKey { get; init; }

    public bool Released { get; set; }
}

public sealed class PaymentCharge
{
    public required string OrderId { get; init; }

    public required decimal Amount { get; init; }

    public required string Currency { get; init; }

    public required string IdempotencyKey { get; init; }

    public bool Refunded { get; set; }
}

public sealed class ShipmentBooking
{
    public required string OrderId { get; init; }

    public required string ShipmentId { get; init; }

    public required string IdempotencyKey { get; init; }

    public bool Cancelled { get; set; }
}

public sealed class ConfirmationNotice
{
    public required string OrderId { get; init; }

    public required string Email { get; init; }

    public required string IdempotencyKey { get; init; }

    public bool Retracted { get; set; }
}

/// <summary>
/// In-memory downstream systems used by the order-fulfillment demo saga.
/// All mutations are idempotent on the supplied step key.
/// </summary>
public sealed class OrderFulfillmentServices
{
    private readonly ConcurrentDictionary<string, int> _stock = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, InventoryReservation> _reservations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PaymentCharge> _charges = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ShipmentBooking> _shipments = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConfirmationNotice> _confirmations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _transientHits = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _compensationHits = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, List<string>> _compensationOrder = new(StringComparer.Ordinal);

    public OrderFulfillmentServices()
    {
        _stock["SKU-DEFAULT"] = 1_000;
        _stock["SKU-42"] = 1_000;
        _stock["WIDGET"] = 1_000;
    }

    public IReadOnlyDictionary<string, InventoryReservation> Reservations => _reservations;

    public IReadOnlyDictionary<string, PaymentCharge> Charges => _charges;

    public IReadOnlyDictionary<string, ShipmentBooking> Shipments => _shipments;

    public IReadOnlyDictionary<string, ConfirmationNotice> Confirmations => _confirmations;

    public int GetStock(string sku) => _stock.GetOrAdd(sku, _ => 1_000);

    public void SetStock(string sku, int quantity) => _stock[sku] = quantity;

    public IReadOnlyList<string> GetCompensationOrder(Guid sagaId) =>
        _compensationOrder.TryGetValue(sagaId.ToString("N"), out var list)
            ? list.ToArray()
            : [];

    public void RecordCompensation(Guid sagaId, string stepName)
    {
        var list = _compensationOrder.GetOrAdd(sagaId.ToString("N"), _ => []);
        lock (list)
        {
            list.Add(stepName);
        }
    }

    public bool TryConsumeTransientFailure(string idempotencyKey, int configuredFailures)
    {
        if (configuredFailures <= 0)
        {
            return false;
        }

        var hits = _transientHits.AddOrUpdate(idempotencyKey, 1, (_, current) => current + 1);
        return hits <= configuredFailures;
    }

    public bool TryConsumeCompensationFailure(string idempotencyKey, int configuredFailures)
    {
        if (configuredFailures <= 0)
        {
            return false;
        }

        var hits = _compensationHits.AddOrUpdate(idempotencyKey, 1, (_, current) => current + 1);
        return hits <= configuredFailures;
    }

    public InventoryReservation Reserve(string orderId, string sku, int quantity, string idempotencyKey)
    {
        return _reservations.GetOrAdd(idempotencyKey, _ =>
        {
            var available = _stock.AddOrUpdate(sku, _ => 1_000 - quantity, (_, current) => current - quantity);
            if (available < 0)
            {
                _stock.AddOrUpdate(sku, quantity, (_, current) => current + quantity);
                throw new InvalidOperationException($"Insufficient stock for SKU '{sku}'.");
            }

            return new InventoryReservation
            {
                OrderId = orderId,
                Sku = sku,
                Quantity = quantity,
                IdempotencyKey = idempotencyKey
            };
        });
    }

    public void Release(string idempotencyKey, Guid sagaId)
    {
        if (_reservations.TryGetValue(idempotencyKey, out var reservation) && !reservation.Released)
        {
            reservation.Released = true;
            _stock.AddOrUpdate(reservation.Sku, reservation.Quantity, (_, current) => current + reservation.Quantity);
        }

        RecordCompensation(sagaId, OrderFulfillmentSaga.ReserveInventory);
    }

    public PaymentCharge Charge(string orderId, decimal amount, string currency, string idempotencyKey)
    {
        return _charges.GetOrAdd(idempotencyKey, _ => new PaymentCharge
        {
            OrderId = orderId,
            Amount = amount,
            Currency = currency,
            IdempotencyKey = idempotencyKey
        });
    }

    public void Refund(string forwardIdempotencyKey, Guid sagaId)
    {
        if (_charges.TryGetValue(forwardIdempotencyKey, out var charge))
        {
            charge.Refunded = true;
        }

        RecordCompensation(sagaId, OrderFulfillmentSaga.ChargePayment);
    }

    public ShipmentBooking Schedule(string orderId, string idempotencyKey)
    {
        return _shipments.GetOrAdd(idempotencyKey, _ => new ShipmentBooking
        {
            OrderId = orderId,
            ShipmentId = $"shp-{orderId}",
            IdempotencyKey = idempotencyKey
        });
    }

    public void CancelShipment(string forwardIdempotencyKey, Guid sagaId)
    {
        if (_shipments.TryGetValue(forwardIdempotencyKey, out var shipment))
        {
            shipment.Cancelled = true;
        }

        RecordCompensation(sagaId, OrderFulfillmentSaga.ScheduleShipment);
    }

    public ConfirmationNotice SendConfirmation(string orderId, string email, string idempotencyKey)
    {
        return _confirmations.GetOrAdd(idempotencyKey, _ => new ConfirmationNotice
        {
            OrderId = orderId,
            Email = email,
            IdempotencyKey = idempotencyKey
        });
    }

    public void RetractConfirmation(string forwardIdempotencyKey, Guid sagaId)
    {
        if (_confirmations.TryGetValue(forwardIdempotencyKey, out var notice))
        {
            notice.Retracted = true;
        }

        RecordCompensation(sagaId, OrderFulfillmentSaga.SendConfirmation);
    }
}
