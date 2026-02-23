# Clean Architecture .NET 10 — E‑Commerce Microservices

- .NET 10, ASP.NET Core, Ocelot API Gateway, gRPC, RabbitMQ
- MongoDB (Catalog), Redis (Basket), PostgreSQL (Discount), SQL Server (Ordering, Identity)
- JWT authentication across all services and gateway
- OpenTelemetry tracing/metrics via a shared ServiceDefaults package
- Docker Compose for production-like orchestration; .NET Aspire AppHost for local orchestration

## Services

- ApiGateway: Ocelot routing, JWT validation, CORS, correlation ID middleware
- Identity: ASP.NET Core Identity, JWT issuance, auth endpoints
- Catalog.API: MongoDB-backed product catalog, MediatR handlers
- Basket.API: Redis-backed shopping cart, gRPC client to Discount, RabbitMQ publisher
- Discount.API: gRPC service with PostgreSQL, pricing rules
- Ordering.API: SQL Server, domain/order aggregate, outbox dispatcher, RabbitMQ consumers
- Payment: RabbitMQ consumer, publishes payment outcome events

## Communication

- Gateway → Services: HTTP routing via Ocelot
- Basket → Discount: gRPC (sync) for discount calculation
- Services ↔ Services: RabbitMQ (async) with event choreography
  - Events: Basket checkout, OrderCreated, PaymentCompleted, PaymentFailed
  - Queues defined in EventBus constants; consumers registered in Ordering/Payment

## Saga Pattern (Choreography)

- Flow
  1. Basket receives Checkout and publishes an event
  2. Ordering consumes checkout, creates Order, emits OrderCreated
  3. Payment consumes OrderCreated, processes payment
     - Success → publishes PaymentCompleted
     - Failure → publishes PaymentFailed
  4. Ordering consumes PaymentCompleted/Failed and updates Order status

- Characteristics
  - Decentralized coordination via events (no orchestrator service)
  - Compensation handled by consumers (e.g., mark order failed, optional rollback)
  - Outbox pattern in Ordering persists messages reliably before publishing

## Patterns

- Saga (event choreography) for cross-service transactions
- Outbox for reliable event publishing (Ordering.Infrastructure)
- API Gateway (Ocelot) for routing and cross-cutting auth
- Repository + MediatR in Catalog/Basket/Discount/Ordering for application flow
- gRPC for service-to-service low-latency RPC (Basket → Discount)
- Observability via OpenTelemetry (HTTP, ASP.NET Core, SQL Client, gRPC client)

## Observability

- Shared ServiceDefaults config adds:
  - Resource metadata: service name/version, environment, host
  - Metrics: AspNetCore, HttpClient, Runtime
  - Traces: ASP.NET Core requests, HttpClient, gRPC client, SQL
  - Exporter: OTLP configurable via `OTEL_EXPORTER_OTLP_ENDPOINT`
- Health endpoints:
  - `/health` and `/alive` mapped in development for probes

## Security

- JWT configured in every service and in ApiGateway
- Required claims validated in token handlers
- Secrets and config injected via environment (Compose, Aspire)

## Configuration

- Appsettings hold defaults; Compose/Aspire override via environment
- Key variables (see `.env` and `docker-compose.override.yml`):
  - Jwt: `Jwt__Key`, `Jwt__Issuer`, `Jwt__Audience`, `Jwt__DurationInMinutes`
  - Databases: connection strings per service
  - Messaging: `EventBusSettings__HostAddress`
  - gRPC URLs: `GrpcSettings__DiscountUrl`
  - OTEL: `OTEL_EXPORTER_OTLP_ENDPOINT`, `OTEL_SAMPLING_RATIO`

## Run

- Docker Compose
  - Edit `.env` as needed
  - `docker compose up -d`
- Aspire AppHost
  - Start `Aspire/Ecommerce.AppHost` for local orchestration
  - Mirrors Compose env settings for consistent behavior

## Code References

- Gateway Program: [Program.cs](file:///c:/Users/Ramil/Desktop/clean-architecture-dotnet-10/ApiGateway/ApiGateway/Program.cs)
- Identity Auth: [AuthController.cs](file:///c:/Users/Ramil/Desktop/clean-architecture-dotnet-10/Services/Identity/Identity/Controllers/AuthController.cs)
- Ordering Consumers: [BasketOrderingConsumer](file:///c:/Users/Ramil/Desktop/clean-architecture-dotnet-10/Services/Ordering/Ordering.Application/EventBusConsumer/BasketOrderingConsumer.cs), [PaymentCompletedConsumer](file:///c:/Users/Ramil/Desktop/clean-architecture-dotnet-10/Services/Ordering/Ordering.Application/EventBusConsumer/PaymentCompletedConsumer.cs), [PaymentFailedConsumer](file:///c:/Users/Ramil/Desktop/clean-architecture-dotnet-10/Services/Ordering/Ordering.Application/EventBusConsumer/PaymentFailedConsumer.cs)
- Payment Consumer: [OrderCreatedConsumer](file:///c:/Users/Ramil/Desktop/clean-architecture-dotnet-10/Services/Payment/Payment/EventBusConsumer/OrderCreatedConsumer.cs)
- Ordering Outbox: [OutboxMessageDispatcher](file:///c:/Users/Ramil/Desktop/clean-architecture-dotnet-10/Services/Ordering/Ordering.Infrastructure/Dispatcher/OutboxMessageDispatcher.cs)
- Service Defaults: [Extensions.cs](file:///c:/Users/Ramil/Desktop/clean-architecture-dotnet-10/Aspire/Ecommerce.ServiceDefaults/Extensions.cs)
