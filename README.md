# SagaFlow

Production-grade distributed **saga and compensation orchestrator** in **.NET 10 / C# / ASP.NET Core / EF Core**.

SagaFlow runs multi-step business transactions as a durable state machine. Forward steps execute sequentially with idempotent step keys. After every attempt the orchestrator writes a crash-safe checkpoint. Transient failures retry with exponential backoff and jitter. Terminal failure automatically runs compensating actions in **strict reverse order**. Compensation failure parks the saga in a DLQ (`Faulted`) until an operator resumes it.

The default store is SQLite for a zero-config local run. PostgreSQL is supported through a connection string and Docker Compose.

## Saga state machine

```mermaid
stateDiagram-v2
    [*] --> Pending
    Pending --> Running: start / worker pickup
    Pending --> Compensated: cancel before execution
    Running --> Completed: all forward steps succeed
    Running --> Compensating: terminal step failure or cancel
    Compensating --> Compensated: reverse compensations succeed
    Compensating --> Faulted: compensation retries exhausted
    Faulted --> Compensating: resume DLQ (compensation path)
    Faulted --> Running: resume DLQ (forward path)
    Completed --> [*]
    Compensated --> [*]
```

## Reverse compensation

When `ScheduleShipment` fails, SagaFlow undoes previously completed steps from last to first:

```mermaid
sequenceDiagram
    participant API
    participant Orchestrator
    participant Inventory
    participant Payment
    participant Shipping

    API->>Orchestrator: POST /api/sagas (OrderFulfillment)
    Orchestrator->>Inventory: ReserveInventory
    Inventory-->>Orchestrator: reserved
    Note over Orchestrator: checkpoint step 0
    Orchestrator->>Payment: ChargePayment
    Payment-->>Orchestrator: charged
    Note over Orchestrator: checkpoint step 1
    Orchestrator->>Shipping: ScheduleShipment
    Shipping-->>Orchestrator: permanent failure
    Note over Orchestrator: status = Compensating
    Orchestrator->>Payment: RefundPayment
    Payment-->>Orchestrator: refunded
    Note over Orchestrator: checkpoint compensation 1
    Orchestrator->>Inventory: ReleaseInventory
    Inventory-->>Orchestrator: released
    Note over Orchestrator: status = Compensated
```

## Architecture

| Project | Responsibility |
| --- | --- |
| `SagaFlow.Domain` | Saga definition metadata, instance state machine, step records, backoff math, concurrency token |
| `SagaFlow.Application` | Orchestration engine, retries, reverse compensation, crash recovery, DLQ resume, order-fulfillment demo |
| `SagaFlow.Infrastructure` | EF Core (SQLite / PostgreSQL), background poller, Prometheus metrics |
| `SagaFlow.Api` | OpenAPI, ProblemDetails, saga HTTP API, health, metrics |

### Durability model

- Each saga instance has an optimistic concurrency `Version` token.
- Each forward and compensation step has a stable idempotency key: `{sagaId}:{index}:{step}:{forward\|compensate}`.
- The orchestrator persists a checkpoint after every attempt, success, and state transition.
- A lease plus `RecoverStuckSagas` resumes work after a process crash from the last durable checkpoint.
- `POST /api/sagas` honors the `Idempotency-Key` header and returns the original saga on replay.

## Quickstart

Requirements: .NET 10 SDK.

```bash
dotnet restore SagaFlow.sln
dotnet build SagaFlow.sln -warnaserror
dotnet test SagaFlow.sln
dotnet run --project src/SagaFlow.Api
```

The API listens on `http://localhost:5080`. Swagger UI is at `/swagger`. SQLite creates `sagaflow.db` on first start.

### Docker Compose (PostgreSQL + API)

```bash
docker compose up --build
```

API: `http://localhost:8080`.

## HTTP API

| Method | Path | Purpose |
| --- | --- | --- |
| `POST` | `/api/sagas` | Start a saga (`Idempotency-Key` optional) |
| `GET` | `/api/sagas` | List sagas (`status`, `definitionName`, `skip`, `take`) |
| `GET` | `/api/sagas/{id}` | Get saga state and step records |
| `GET` | `/api/sagas/{id}/timeline` | Chronological execution timeline |
| `POST` | `/api/sagas/{id}/resume` | Resume a `Faulted` / DLQ saga |
| `POST` | `/api/sagas/{id}/cancel` | Cancel a pending or running saga |
| `GET` | `/api/definitions` | Registered definitions and step graphs |
| `GET` | `/health` | Liveness / database health |
| `GET` | `/metrics` | Prometheus text format |
| `GET` | `/metrics/json` | JSON metrics snapshot |

## Curl walkthrough

Start the API, then run the following against `http://localhost:5080`.

### Happy path

```bash
curl -sS -X POST http://localhost:5080/api/sagas \
  -H 'Content-Type: application/json' \
  -H 'Idempotency-Key: order-1001' \
  -d '{
    "definitionName": "OrderFulfillment",
    "input": {
      "orderId": "ORD-1001",
      "customerId": "CUST-9",
      "sku": "SKU-42",
      "quantity": 1,
      "amount": 149.50,
      "currency": "USD",
      "email": "buyer@example.com"
    }
  }'
```

Expect `"status": "completed"` and four succeeded forward steps: `ReserveInventory` → `ChargePayment` → `ScheduleShipment` → `SendConfirmation`.

Replay the same `Idempotency-Key` to receive the original saga instead of a second execution.

### Fault-injected compensation

```bash
curl -sS -X POST http://localhost:5080/api/sagas \
  -H 'Content-Type: application/json' \
  -d '{
    "definitionName": "OrderFulfillment",
    "input": {
      "orderId": "ORD-1002",
      "customerId": "CUST-9",
      "sku": "SKU-42",
      "quantity": 1,
      "amount": 149.50,
      "currency": "USD",
      "email": "buyer@example.com",
      "faults": { "failStep": "ScheduleShipment" }
    }
  }'
```

Expect `"status": "compensated"`. Compensations run as `RefundPayment` then `ReleaseInventory`.

Inject a failure on step 2 (`ChargePayment`) or step 4 (`SendConfirmation`) the same way to see reverse compensation of one or three completed steps.

### DLQ and manual resume

```bash
# Compensation of ChargePayment fails once, saga parks in Faulted / DLQ
curl -sS -X POST http://localhost:5080/api/sagas \
  -H 'Content-Type: application/json' \
  -d '{
    "definitionName": "OrderFulfillment",
    "input": {
      "orderId": "ORD-1003",
      "customerId": "CUST-9",
      "sku": "SKU-42",
      "quantity": 1,
      "amount": 149.50,
      "currency": "USD",
      "email": "buyer@example.com",
      "faults": {
        "failStep": "ScheduleShipment",
        "failCompensationTimes": { "ChargePayment": 1 }
      }
    }
  }'
```

Expect `"status": "faulted"`. Resume from the DLQ:

```bash
curl -sS -X POST http://localhost:5080/api/sagas/<id>/resume \
  -H 'Content-Type: application/json' \
  -d '{}'
```

Expect `"status": "compensated"`. If a compensation fault is permanent (`failCompensationStep`), resume with `"clearFaults": true` so the demo handler can succeed.

Inspect the timeline:

```bash
curl -sS http://localhost:5080/api/sagas/<id>/timeline
```

## Order fulfillment demo

The built-in `OrderFulfillment` saga is a realistic four-step checkout:

1. `ReserveInventory` / `ReleaseInventory`
2. `ChargePayment` / `RefundPayment`
3. `ScheduleShipment` / `CancelShipment`
4. `SendConfirmation` / `RetractConfirmation`

Fault injection lives on the saga input so tests and demos can force transient retries, permanent step failure, compensation failure, and DLQ resume without changing code.

## Design decisions

- **Orchestration, not choreography.** A single durable coordinator owns step order, retries, and compensation. That makes reverse-order rollback and crash recovery explicit and testable.
- **Checkpoint after every attempt.** A crash between steps never loses completed work. Recovery reloads the instance and continues from `CurrentStepIndex` or `CompensationStepIndex`.
- **Idempotent step keys.** Handlers receive a stable key so a retry or replay after a crash-before-checkpoint does not double-reserve inventory or double-charge a card.
- **Retries are for transient faults only.** `TransientSagaException`, timeouts, and I/O errors retry with exponential backoff plus jitter. Permanent faults skip remaining attempts and start compensation.
- **Compensation is reverse-order and itself retryable.** If a compensation exhausts retries, the saga moves to `Faulted` (DLQ) instead of silently skipping the undo.
- **Optimistic concurrency.** Concurrent workers cannot clobber each other; a version mismatch surfaces as HTTP 409 and the orchestrator reloads.
- **SQLite by default, PostgreSQL in Compose.** Local demos and tests need no infrastructure. Production-like runs switch the connection string to Npgsql.
- **Inline start plus background polling.** `POST /api/sagas` processes immediately for a snappy demo. The worker still picks up pending work, due retries, and stuck leases.

## Tests

```bash
dotnet test SagaFlow.sln
```

The suite covers happy-path execution, reverse compensation at steps 2/3/4, compensation failure and DLQ resume, idempotent start and step execution, retry exhaustion, crash recovery from checkpoints, optimistic concurrency, EF Core persistence, and HTTP integration flows.

## License

MIT
