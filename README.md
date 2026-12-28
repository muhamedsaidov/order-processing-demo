# Order Processing Demo

A small backend for an online shop, built with .NET 10, PostgreSQL and Kafka. Two services process an order asynchronously: one accepts it, the other handles the payment. The project shows how to keep data consistent between services when messages are repeated, delayed or fail.

No real payment system is involved: the payment is simulated.

## How it works

```mermaid
flowchart LR
    client([Client]) -->|HTTP| api[Orders.Api]
    api -->|order + outbox| odb[(orders DB)]
    api -->|order-created| kafka{{Kafka}}
    kafka -->|order-created| worker[Payments.Worker]
    worker -->|payment + outbox| pdb[(payments DB)]
    worker -->|payment-processed| kafka
    kafka -->|payment-processed| api
```

1. `POST /api/orders` saves the order and an `OrderCreated` event in one database transaction.
2. A background publisher sends the event from the outbox table to Kafka.
3. `Payments.Worker` charges the order, then saves the payment and a `PaymentProcessed` event in one transaction.
4. `Orders.Api` reads the result and changes the order status.

```mermaid
stateDiagram-v2
    [*] --> PendingPayment
    PendingPayment --> Paid
    PendingPayment --> PaymentFailed
    PendingPayment --> Cancelled
```

## Run it

You need Docker with Compose.

```bash
docker compose up --build
```

| What | Address |
| --- | --- |
| API documentation | http://localhost:8080/scalar |
| OpenAPI document | http://localhost:8080/openapi/v1.json |
| Liveness | http://localhost:8080/health/live |
| Readiness | http://localhost:8080/health/ready |

`docker compose down --volumes` stops everything and deletes the data.

To debug the services outside containers, start the infrastructure with `docker compose up kafka-init postgres`, then run `dotnet run --project src/Orders.Api` and `dotnet run --project src/Payments.Worker`.

## Try it

Create an order (bash):

```bash
curl -i http://localhost:8080/api/orders \
  -H "Content-Type: application/json" \
  -d '{
        "customerId": "0198c5d2-7a10-7000-8000-000000000001",
        "currency": "USD",
        "items": [{ "sku": "KEYBOARD", "quantity": 2, "unitPrice": 49.90 }]
      }'
```

The response is `201 Created` with the status `PendingPayment`. A moment later the order is `Paid`:

```bash
curl http://localhost:8080/api/orders/{id}
```

| Request | Result |
| --- | --- |
| `GET /api/orders?page=1&pageSize=20&status=Paid` | A page of orders, newest first |
| `POST /api/orders/{id}/cancel` | `204`, or `409` if the order is no longer waiting for payment |
| An order with a total above 10,000 | The payment is declined, the status becomes `PaymentFailed` |

Every error has the same format, ProblemDetails (RFC 9457):

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.10",
  "title": "The order status does not allow this",
  "status": 409,
  "detail": "An order in status 'Paid' cannot be changed to 'Cancelled'.",
  "traceId": "00-9601d05b77f91db34fa529cc54a36396-09be59cdbe0be9f4-00"
}
```

## Tests

```bash
dotnet test
```

- **Unit tests** cover the rules of the order: totals, validation and allowed status changes.
- **Integration tests** run both services against real PostgreSQL and Kafka, started by Testcontainers, so Docker must be running. They cover the full payment flow, duplicates, retries, the dead-letter topics and concurrent changes.

GitHub Actions runs all tests on every push and pull request. A second job starts the project with Docker Compose and checks the flow with real requests (`scripts/smoke-test.sh`).

## Project structure

```
src/
  Orders.Api/        HTTP API, order domain model, payment result handler
  Payments.Worker/   Payment processing
  Messaging/         Event contracts, outbox, inbox, Kafka consumer
tests/
  Orders.UnitTests/
  IntegrationTests/
```

## Decisions and trade-offs

**Transactional outbox.** Writing to PostgreSQL and Kafka separately can lose an event if the process stops between the two writes. The outbox makes it one database write. The price is a short delay, because the publisher polls the table every 500 ms, and possible duplicates.

**Idempotent consumers.** Delivery is at-least-once, so each consumer stores the message id in an inbox table in the same transaction as its changes. A repeated message is skipped. In `Payments.Worker`, a unique index on the order id is a second protection.

**The payment call is outside the transaction.** If the worker stops after charging but before saving, it charges again after the restart. No local transaction can prevent that, so the order id is passed to the gateway as an idempotency key, which a real provider must respect.

**Three kinds of failure.**

| Failure | Reaction |
| --- | --- |
| Malformed message | Goes to the dead-letter topic at once, because a retry cannot fix it |
| Handler error | Retried with exponential backoff, 5 attempts, then the dead-letter topic |
| Database or Kafka is down | The consumer pauses and reads the same message again; nothing is dead-lettered |

Retries block the partition while they run. This keeps the order of messages, but one slow message delays the ones behind it.

**CQRS without extra infrastructure.** Commands change the domain model; queries read projections without tracking. Both use one database. Handlers are plain classes injected by DI: with four operations, a mediator library would only add indirection.

**Domain model.** `Order` has no public setters and checks its own status changes. Two simultaneous changes, such as a cancellation and a payment result, are caught by optimistic concurrency on the PostgreSQL `xmin` column.

**One database per service.** Compose runs one PostgreSQL server with two databases. The services never read each other's data.

**Readiness.** Without PostgreSQL the API is not ready. Without Kafka it is only degraded: orders are still accepted, and events wait in the outbox.

**Simplifications for a demo.**

- Migrations run at startup. In production they would be a separate deployment step.
- Prices come from the client. A real shop would take them from its catalog.
- Both services share the `Messaging` library. Separate teams would publish the contracts as a versioned package or a schema.

## What I would do next

- Refund a payment that succeeds after the order was cancelled. Now it is only logged, and the order stays cancelled.
- Add OpenTelemetry traces that continue through Kafka, and metrics for outbox size and consumer lag.
- Add a tool to send messages from the dead-letter topics back for processing.
- Delete old outbox and inbox rows on a schedule.
- Support an `Idempotency-Key` header on `POST /api/orders`, so that a client can safely repeat the request.
- Add authentication, and keep secrets outside the configuration files.
