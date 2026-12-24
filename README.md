# Sushi Marketplace Order API

ASP.NET Core 10 Web API demonstrating order state transitions, EF Core persistence, PostgreSQL, idempotency, append-only events, Problem Details, OpenAPI, Scalar, and a lightweight built-in web UI.

![Sushi Marketplace UI](docs/ui-preview.png)

## Requirements

- .NET 10 SDK
- Docker Compose (for local PostgreSQL)

## Run locally

Run the full stack (API + PostgreSQL) with Docker Compose:

```sh
docker compose up -d --build
```

The containerized API and web UI are available at `http://localhost:8080` (Scalar UI at `http://localhost:8080/scalar`, OpenAPI JSON at `http://localhost:8080/openapi/v1.json`). PostgreSQL is exposed on host port `5433`.

Or run the API directly on your machine with PostgreSQL in Docker:

```sh
docker compose up -d postgres
dotnet tool restore
dotnet ef database update
dotnet run
```

`dotnet run` prints the HTTP URL it binds to (the default `http` launch profile uses an ephemeral port, `http://127.0.0.1:0`). Open the printed URL for the Sushi Marketplace UI (`/`). In Development, OpenAPI JSON is served at `/openapi/v1.json` and the Scalar UI is at `/scalar`.

On startup, the app automatically applies pending EF Core migrations and seeds three sample products if the `Products` table is empty.

### Configuration

Set the PostgreSQL connection string with the `ConnectionStrings__Marketplace` environment variable (or `ConnectionStrings:Marketplace` in configuration). When unset, both runtime startup and `dotnet ef` fall back to the local Docker Compose database on port `5433`:

```text
Host=localhost;Port=5433;Database=marketplace;Username=marketplace;Password=marketplace
```

### Migrations

When the domain model changes, create and apply a migration from the repository root:

```sh
dotnet ef migrations add <Name>
dotnet ef database update
```

## Happy path

List seeded products with `GET /products`, then create an order:

```http
POST /orders
Content-Type: application/json

{
  "items": [
    { "productId": "11111111-1111-4111-8111-111111111111", "quantity": 1 },
    { "productId": "22222222-2222-4222-8222-222222222222", "quantity": 1 }
  ]
}
```

Use the returned order ID for each transition:

```http
POST /orders/{id}/pay
POST /orders/{id}/pack
POST /orders/{id}/ship
GET  /orders/{id}
```

You can also run these requests directly from [SushiMarketplace.Api.http](SushiMarketplace.Api.http) after updating `@baseUrl` and `@orderId`.

The order response includes its computed `total` and four append-only events in chronological order: `Received`, `pay`, `pack`, and `ship`.

## Idempotency and error handling

For retry-safe clients, send the `Idempotency-Key` header (at most 200 characters) on transition requests:

- Retrying the same transition with the same key returns HTTP `200` with `replayed: true` and the original `eventId`, without writing a second event.
- Reusing a key for a different transition returns HTTP `409 Conflict`.
- Repeating an action with a different key (or no key) after the order has already advanced returns HTTP `409 Conflict`.
- Transition updates lock the order row in PostgreSQL (`FOR UPDATE`) inside a transaction so concurrent requests cannot both advance the order.

All errors are returned as RFC 7807 Problem Details:

| Status | When |
| --- | --- |
| `400 Bad Request` | Empty items, non-positive quantity, quantity overflow, unknown/unavailable product, or `Idempotency-Key` longer than 200 characters |
| `404 Not Found` | Order ID does not exist |
| `409 Conflict` | Invalid state transition or `Idempotency-Key` reused for a different transition |

## Routes

| Method | Path | Description |
| --- | --- | --- |
| `GET` | `/health` | Health check |
| `GET` | `/products` | List seeded products |
| `POST` | `/orders` | Submit a new order |
| `GET` | `/orders/{id}` | Get an order and its replayable event history |
| `POST` | `/orders/{id}/pay` | Transition order `Received` -> `Paid` |
| `POST` | `/orders/{id}/pack` | Transition order `Paid` -> `Packed` |
| `POST` | `/orders/{id}/ship` | Transition order `Packed` -> `Shipped` |

## Project structure

- `Program.cs` — app startup, static files, OpenAPI/Scalar setup, and thin HTTP route adapters
- `Services/OrderLifecycle.cs` — order intake, state transitions, row locking, idempotency, and response projection
- `Data/` — `MarketplaceDbContext`, design-time factory, and `DatabaseBootstrap` (connection string, migrations, seeding)
- `Domain/Entities.cs` — `Product`, `Order`, `OrderLine`, `OrderEvent`, and `OrderStatus`
- `Contracts/Requests.cs` — typed request and response records
- `wwwroot/` — initial web UI (`index.html`, `styles.css`, `app.js`, and product images in `wwwroot/images/`)
- `docs/` — README assets (`ui-preview.png`)
- `Migrations/` — EF Core migrations
