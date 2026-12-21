# Commerce Observability

A small, runnable home-utilities storefront built to show how traces, metrics and logs line up across services. It uses ASP.NET Core 11 minimal APIs, YARP, React + TypeScript, SQL Server, OpenTelemetry, Prometheus, Tempo, Loki and Grafana.

The storefront is intentionally narrow: browse a catalogue, add items to a cart, place a demo order, inspect orders and inject deterministic faults from the Scenario Lab. There is no authentication, payment, shipping, messaging or stock decrement.

## Architecture

```text
Browser (React + OpenTelemetry Web SDK)
  |
  v
Nginx :8080  ---- /api/* ----> Gateway (YARP) :5000 -> internal :8080
  |                              |     |     |
  |                              v     v     v
  |                            Users Products Orders
  |                            :5101  :5102   :5103
  |                              |     |       |
  |                              +-----+-------+--> SQL Server :1433
  |                                    |           (separate databases)
  |                                    +--> OTel Collector :4317/:4318
  |                                           |      |       |
  v                                           v      v       v
  +----- /otlp/* ------------------------> Prometheus Tempo  Loki
                                                |      |       |
                                                +------+-------+
                                                       v
                                                   Grafana :3000
```

- `src/Services/Users` - users, `/api/users` and `/internal/users/lookup`.
- `src/Services/Products` - 38 home-utility products, `/api/products` and `/internal/products/lookup`.
- `src/Services/Orders` - checkout and order history, `/api/orders`; calls Users and Products over HTTP.
- `src/Gateway` - YARP reverse proxy, correlation/request-id handling and scenario-header forwarding.
- `src/Web` - Stockroom storefront, Vite build and browser OTLP traces; Nginx serves the SPA and proxies `/api/` and `/otlp/`.
- `src/BuildingBlocks/Commerce.ServiceDefaults` - OpenTelemetry, correlation, ProblemDetails, validation and demo-fault plumbing.
- `src/Contracts/Commerce.Contracts` - inter-service contracts, deterministic `DemoIds`, catalogue fixtures and scenario names.
- `infra` - collector, Prometheus, Tempo, Loki and Grafana provisioning plus dashboards.
- `tests/Commerce.Tests` - unit and EF model metadata tests.
- `tests/k6/checkout.js` - checkout load and scenario harness.

Each service owns its database schema and has no foreign key into another service's database. `Orders.OrderItems` stores price snapshots so order history remains stable if catalogue data changes.

## Quick start with Docker Compose

Requirements: Docker Desktop with Compose v2 and enough memory for SQL Server, three .NET services, the gateway and the observability stack. First start can take several minutes while images build and pull.

```powershell
Copy-Item .env.example .env
docker compose up --build -d
docker compose ps
```

`.env` is optional for a local demo because Compose supplies the same defaults. Both defaults are local-only credentials and must be changed before exposing the stack:

- SQL Server `sa` password: `LocalOnly_Commerce_2026!`
- Grafana admin: `admin` / `admin` (anonymous Viewer access is also enabled)

Wait for the SQL Server healthcheck and service startup logs:

```powershell
docker compose logs -f sqlserver users products orders gateway web
```

### URLs and ports

| Host URL | Component | Notes |
| --- | --- | --- |
| <http://localhost:8081> | Web storefront | Host port defaults to `WEB_PORT=8081`; Nginx serves the SPA and proxies `/api/` to the gateway and `/otlp/` to the collector |
| <http://localhost:5000> | Gateway | Direct API access; `/api/users`, `/api/products`, `/api/orders` |
| <http://localhost:3000> | Grafana | Anonymous Viewer; sign in as `admin` for alert rule editing |
| <http://localhost:9090> | Prometheus | Metrics, targets and query UI |
| <http://localhost:3200> | Tempo | Trace query API |
| <http://localhost:3100> | Loki | Log query API |
| `localhost:4317` / `localhost:4318` | OTel Collector | OTLP gRPC / HTTP ingest |
| `localhost:1433` | SQL Server | `sa` / value of `SQL_SA_PASSWORD` |
| `localhost:8081/healthz` | Nginx health | Returns `ok` |
| `localhost:5000/health/ready` | Gateway readiness | Also `/health/live` |

Inside Compose, .NET services and Nginx listen on `http://+:8080`; their local non-Docker ports (`5101`, `5102`, `5103`) are in `appsettings.json`, while Compose overrides connection strings and service URLs. The storefront is published on host port `8081` by default (`WEB_PORT` in `.env`; set it to `8080` if that port is free). The gateway host port is `5000`, but inside the network it is `gateway:8080`; the storefront container is `web:8080` internally.

### Smoke checks

```powershell
Invoke-RestMethod http://localhost:8081/healthz
Invoke-RestMethod http://localhost:5000/health/ready
Invoke-RestMethod 'http://localhost:5000/api/products?pageSize=5'
Invoke-RestMethod http://localhost:5000/api/users?limit=5
Invoke-RestMethod 'http://localhost:5000/api/orders?pageSize=5'
```

Compose seeds, when a database is empty and `Seed__Enabled=true`:

- 25 shoppers (`Seed__Enabled` on Users).
- 38 products in `DemoCatalog` (`Seed__Enabled` on Products).
- 120 historical orders across those users and products (`Seed__Enabled` on Orders), including stored item prices.

Seed is deterministic; identifiers use `DemoIds.User(n)` and `DemoIds.Product(n)`. Seeding only runs when a table is empty.

## API overview

The gateway exposes only `/api/users/**`, `/api/products/**` and `/api/orders/**`. Orders calls Users and Products through their `/internal/**` routes on the Compose network.

| Method and path | Purpose | Notes |
| --- | --- | --- |
| `GET /api/users?limit=50` | List shoppers | `limit` clamped 1-200 |
| `GET /api/users/{id:guid}` | Get user | `404` ProblemDetails when missing |
| `POST /api/users` | Create user | FluentValidation; duplicate email returns `409 email_already_exists` |
| `GET /api/products?category=&search=&page=1&pageSize=24` | Catalogue page | Only active products; `pageSize` clamped 1-100 |
| `GET /api/products/categories` | Distinct active categories | Sorted |
| `GET /api/products/{id:guid}` | Get product | `404 product_not_found` when missing/inactive |
| `GET /api/orders?userId=&page=1&pageSize=20` | Order history | Optional shopper filter |
| `GET /api/orders/{id:guid}` | Order detail | Includes captured line items |
| `POST /api/orders` | Place order | Requires `Idempotency-Key`; see below |

`POST /api/orders` requires `Content-Type: application/json`, `Idempotency-Key`, and a body like:

```json
{
  "userId": "00000000-0000-4000-8000-409600000001",
  "items": [
    { "productId": "00000000-0000-4000-8000-819200000001", "quantity": 2 }
  ]
}
```

Validation accepts 1-20 items, unique product ids, and quantities from 1 to 99. Responses:

- `201 Created` with the priced order for a new order.
- `200 OK` with the existing order for an idempotent replay with the same payload.
- `400 validation_failed` with lower-camel JSON error paths.
- `404 user_not_found`, `409 idempotency_conflict`, `422 product_unavailable`, `503 dependency_unavailable` or `503 demo_injected_fault` as applicable.

Errors use RFC 9457 `application/problem+json` with `code`, `traceId`, `requestId`, and optional `errors` extensions.

### Correlation and identifiers

- `X-Request-ID` is validated, generated as a UUIDv7 when absent/invalid, echoed on responses, and carried in baggage/log scope.
- `X-Trace-ID` is echoed when a trace is active.
- The gateway rejects untrusted incoming baggage and forwards a sanitized request id downstream.
- Allowlisted baggage keys (`app.request.id`, `app.user.id`, `app.order.id`, `app.product.id`, `demo.scenario`) are copied to spans and logs.
- Identifiers stay in span/log attributes and baggage; they are not metric labels.

## Demo scenarios

Fault injection is gated by `Demo:Enabled` and is `false` in local `appsettings.json`. Compose sets `Demo__Enabled=true`. The gateway strips `X-Demo-Scenario` unless demo mode is enabled and the value is one of the known scenarios; valid values are forwarded downstream.

| `SCENARIO` / `X-Demo-Scenario` | Where it applies | Effect | Typical observation |
| --- | --- | --- | --- |
| empty / `clean` | nowhere | Normal checkout | `201`, normal latency, no injected fault tags |
| `slow-order` | Orders service, `/api/orders` | Adds 1,500 ms middleware delay before the endpoint/handler | Server P95 rises; handler creation-duration P95 stays normal (the deliberate alert blind spot) |
| `slow-product` | Products routes (`/internal/products` and `/api/products` under an active scenario) | Adds 1,500 ms middleware delay | Orders waits on Products inside its handler; both server P95 and order creation P95 rise |
| `product-error` | Products routes under an active scenario | Returns `503 demo_injected_fault` with a ProblemDetails body | Orders maps the failed lookup to `503 dependency_unavailable`; 5xx and dependency-failure alerts fire |
| `order-error` | Orders service, `/api/orders` | Returns `503 demo_injected_fault` before endpoint validation/handler | 5xx alerts fire; no order is stored and the Orders business rejection metric is not incremented because the handler never runs |

The Scenario Lab in `src/Web` lets you choose a scenario before checkout. Only `POST /api/orders` from the frontend carries the chosen scenario header. The header is reset on page reload and only affects requests where the target service and path match the table above.

## Telemetry pipeline

The Collector receives OTLP on `4317` (gRPC) and `4318` (HTTP) and fans out:

- Traces to Tempo (`tempo:4317`).
- Metrics to Prometheus via remote write (`http://prometheus:9090/api/v1/write`); Prometheus is started with `--web.enable-remote-write-receiver`.
- Logs to Loki's native OTLP endpoint (`http://loki:3100/otlp`).

Prometheus also scrapes the Collector's internal metrics (`otel-collector:8888`), Prometheus itself, Tempo and Loki. Grafana is provisioned with datasource UIDs `prometheus`, `tempo` and `loki`:

- Prometheus exemplar links map both `traceID` and `trace_id` to Tempo.
- Tempo trace-to-logs uses the Loki query `{${__tags}} | trace_id = "${__span.traceId}"` and maps `service.name` to `service_name`.
- Tempo trace-to-metrics maps `service.name` and `http.route` to `service_name` and `http_route`.
- Loki has a derived `trace_id` match linked to Tempo (`${__value.raw}`).

Expected Prometheus metric names and key labels after the Collector translation (verify with Prometheus UI or the API if you change instrumentation):

| Metric | Kind | Labels of interest |
| --- | --- | --- |
| `http_server_request_duration_seconds_bucket` / `_count` | Histogram | `service_name`, `http_route`, `http_response_status_code`, `deployment_environment_name` |
| `http_client_request_duration_seconds_bucket` | Histogram | `service_name`, `server_address` |
| `commerce_orders_created_total` | Counter (`Commerce.Orders` meter) | `service_name` |
| `commerce_orders_rejected_total` | Counter | `service_name`, `failure_reason` |
| `commerce_orders_creation_duration_seconds_bucket` / `_count` | Histogram | `service_name`, `order_outcome` |

The latency histograms use explicit buckets at 5 ms, 10 ms, 25 ms, 50 ms, 100 ms, 250 ms, 500 ms, 750 ms, 1 s, 1.5 s, 2.5 s, 5 s and 10 s, so P50/P95/P99 panels are computed from histograms rather than averaged durations. Logs are sent to Loki with `service_name` indexed and the configured structured metadata fields; the dashboards do not parse or assume a specific log-line text format.

## Grafana dashboards

Both dashboards are provisioned from `infra/grafana/dashboards` and refresh every 10 seconds. Grafana's default home dashboard points to `commerce-overview.json`.

- **Commerce Overview — RED & Orders**: <http://localhost:3000/d/commerce-overview>
  - Template variables: Service (multi + All), Route (multi + All), Environment (multi + All).
  - Request rate, 5xx ratio, P95, P99; latency P50/P95/P99 by service; latency/error ratios by route; Orders created/rejected per minute and rejection ratio; order creation P95 by outcome; outbound HTTP P95; telemetry scrape target health.
  - Use the dashboard link to jump to the drilldown dashboard with variables preserved.
- **Commerce Drilldown & Alert Quality**: <http://localhost:3000/d/commerce-drilldown>
  - Focuses on one selected service (defaults to `orders`) with route/environment filters.
  - Compares server P95 against the Orders handler-creation P95 with a 0.75 s threshold line, and 5xx ratio against the 5% tuned threshold.
  - Loki logs panel filtered by `service_name`; click a linked `trace_id` derived field to open Tempo.
  - Alert list for `Commerce Observability` alerts.

Example Prometheus API check:

```powershell
(Invoke-RestMethod 'http://localhost:9090/api/v1/query?query=up').data.result |
  Select-Object -ExpandProperty metric
```

## Alert quality lab

The alert rules live in `infra/grafana/provisioning/alerting/alert-rules.yaml` under the folder `Commerce Observability`, with a 10-second evaluation interval. Tuned SLO rules add a minimum-traffic guard and a hold period so quiet-hour noise does not page; one deliberately noisy training rule is included for comparison. The runbook annotations on the provisioned rules link to this section.

| UID | Tuned signal | Condition and guard | Hold | Truth label / how to exercise it |
| --- | --- | --- | --- | --- |
| `commerce-api-p95-high` | Server HTTP P95 latency | `histogram_quantile(0.95, ...)` per service `> 0.75 s`, only when that service handles `> 0.2 req/s` | 2m | True positive: sustained `slow-order` or `slow-product` load |
| `commerce-api-5xx-ratio` | Server 5xx ratio | 5xx / total `> 5%`, only when total traffic `> 0.1 req/s` | 1m | True positive: sustained `order-error` or `product-error` load |
| `commerce-dependency-failures` | Orders rejected for dependency failure | `sum(rate(commerce_orders_rejected_total{failure_reason="dependency_unavailable"}[2m])) > 0.05/s` (more than 3/min) | 1m | True positive: `product-error` load. Client errors such as `user_not_found` are excluded |
| `commerce-order-duration-p95` | Orders handler creation P95 | `histogram_quantile(0.95, commerce.orders.creation.duration{order_outcome="created"}) > 0.75 s`, guarded by creation rate `> 0.1/s` | 2m | True positive: `slow-product`; false negative: `slow-order` because the delay is middleware before the handler and before this histogram is recorded |
| `commerce-telemetry-target-down` | Scrape targets | `min(up{job=~"prometheus|otel-collector|tempo|loki"}) < 1` | 2m | True positive: stop Loki/Tempo/the Collector (`docker compose stop loki`, then wait; `docker compose start loki`) |
| `commerce-noisy-any-5xx` | Any 5xx, no guard | `sum by (service_name) (increase(http_server_request_duration_seconds_count{http_response_status_code=~"5.."}[2m])) > 0` | 0s | Intentionally noisy training rule (`severity=info`, `alert_quality=false-positive-demo`); a single failed request can fire it for up to the 2-minute increase window |

Things to observe:

1. **True negative:** Run the clean k6 checkout load for at least 3 minutes. The tuned SLO alerts should stay normal, while Grafana shows steady latency and zero errors in the overview.
2. **True positive and blind spot:** Run `SCENARIO=slow-order` for at least 3 minutes. Server P95 (`commerce-api-p95-high`) should fire, but `commerce-order-duration-p95` should stay green because the injected delay runs before the handler's creation-duration histogram. Compare the two lines in the drilldown dashboard's "Server P95 vs Orders handler P95" panel.
3. **True positive inside the handler:** Run `SCENARIO=slow-product` for at least 3 minutes. Both server P95 and order creation P95 should rise above 0.75 s, so the handler-duration rule should also fire.
4. **Error and dependency alerts:** Run `SCENARIO=product-error` for at least 2 minutes. Orders returns `503 dependency_unavailable`, incrementing `commerce_orders_rejected_total{failure_reason="dependency_unavailable"}`, so both the 5xx ratio and dependency-failure rules should fire. Compare with `SCENARIO=order-error`, which exercises the 5xx rule but bypasses the Orders handler and its rejection counter.
5. **Noisy control:** With the stack otherwise quiet, send one failing request:

```bash
curl -i -X POST http://localhost:5000/api/orders \
  -H "Content-Type: application/json" \
  -H "Idempotency-Key: noisy-demo-1" \
  -H "X-Demo-Scenario: order-error" \
  -d '{"userId":"00000000-0000-4000-8000-409600000001","items":[{"productId":"00000000-0000-4000-8000-819200000001","quantity":1}]}'
```

`commerce-noisy-any-5xx` should fire on the next 10-second evaluation (for `0s`) because an error appeared in the 2-minute window. The tuned 5xx ratio rule should stay green because there is not enough sustained traffic/volume to satisfy its rate guard and threshold. This is the false-positive/noise contrast that motivates volume guards, thresholds and `for` durations.

### Alert checks in Grafana

- Anonymous Viewer access can view folders, dashboards and alerts. Sign in as `admin` / `GRAFANA_ADMIN_PASSWORD` (default `admin`) to edit rules.
- Open **Alerting -> Alert rules -> Commerce Observability**, or use the drilldown dashboard's alert list panel.
- For ad-hoc checks, Prometheus UI is at <http://localhost:9090>; the rules' PromQL can be pasted there against the `prometheus` datasource. Tempo and Loki are reachable through Grafana Explore using the provisioned datasources.

## k6 checkout load harness

`tests/k6/checkout.js` runs a constant-arrival-rate checkout load through the storefront Nginx proxy. It discovers seeded users and products in `setup()`, then creates orders with unique `Idempotency-Key` and `X-Request-ID` headers. The script validates expected status and ProblemDetails codes for fault scenarios instead of treating expected 503s as failures.

Parameters:

| Environment variable | Default | Purpose |
| --- | --- | --- |
| `BASE_URL` | `http://localhost:8081` | Web/Nginx URL; use `http://web:8080` inside the Compose network |
| `SCENARIO` | empty (`clean`) | `clean`, `slow-order`, `slow-product`, `product-error`, or `order-error` |
| `DURATION` | `3m` | Arrival-rate duration; use at least 3 minutes for the 2-minute alert holds |
| `RATE` | `5` | Checkout iterations per second |
| `VUS` / `MAX_VUS` | `20` / `60` | Constant-arrival-rate VU pool sizing |
| `TEST_ID` | generated | Metric tag to identify a run |

The script uses the image `grafana/k6:1.8.3`. With the Compose stack up, run it on the Compose network so no host networking setup is needed:

PowerShell:

```powershell
docker run --rm --network commerce-observability_default `
  -e BASE_URL=http://web:8080 `
  -e SCENARIO=slow-order `
  -e DURATION=3m `
  -v "${PWD}/tests/k6:/scripts:ro" `
  grafana/k6:1.8.3 run /scripts/checkout.js
```

Bash:

```bash
docker run --rm --network commerce-observability_default \
  -e BASE_URL=http://web:8080 \
  -e SCENARIO=slow-order \
  -e DURATION=3m \
  -v "$PWD/tests/k6:/scripts:ro" \
  grafana/k6:1.8.3 run /scripts/checkout.js
```

Suggested sequence for the lab:

```powershell
# Clean baseline: expect 201 responses and no tuned alerts.
docker run --rm --network commerce-observability_default -e BASE_URL=http://web:8080 -e SCENARIO=clean -e DURATION=3m -v "${PWD}/tests/k6:/scripts:ro" grafana/k6:1.8.3 run /scripts/checkout.js

# Slow-order middleware: server P95 fires, handler-duration rule is a blind spot.
docker run --rm --network commerce-observability_default -e BASE_URL=http://web:8080 -e SCENARIO=slow-order -e DURATION=3m -v "${PWD}/tests/k6:/scripts:ro" grafana/k6:1.8.3 run /scripts/checkout.js

# Slow-product lookup inside checkout: both server and handler P95 rise.
docker run --rm --network commerce-observability_default -e BASE_URL=http://web:8080 -e SCENARIO=slow-product -e DURATION=3m -v "${PWD}/tests/k6:/scripts:ro" grafana/k6:1.8.3 run /scripts/checkout.js

# Product error: 503 dependency_unavailable; 5xx and dependency alerts fire.
docker run --rm --network commerce-observability_default -e BASE_URL=http://web:8080 -e SCENARIO=product-error -e DURATION=2m -v "${PWD}/tests/k6:/scripts:ro" grafana/k6:1.8.3 run /scripts/checkout.js

# Order error: 503 demo_injected_fault; 5xx fires, handler rejection metric does not increment.
docker run --rm --network commerce-observability_default -e BASE_URL=http://web:8080 -e SCENARIO=order-error -e DURATION=2m -v "${PWD}/tests/k6:/scripts:ro" grafana/k6:1.8.3 run /scripts/checkout.js
```

The clean scenario enforces `http_req_failed < 1%` and `http_req_duration p(95) < 1 s` thresholds; all scenarios require check success above 99%. Slow and error scenarios intentionally avoid a failed-request threshold because their expected outcomes are slow or 503. Successful clean/slow iterations create real rows in the Orders database; use `docker compose down -v` to reset all demo data and telemetry volumes.

## Local development without full Compose

You can run the observability stack and SQL Server in Docker, then run services locally for faster edit/restart cycles. Local appsettings use `http://localhost:5101`, `5102`, `5103`, gateway `5000`, OTLP `http://localhost:4317`, and SQL `localhost:1433`.

```powershell
docker compose up -d sqlserver otel-collector prometheus tempo loki grafana
```

Then in separate terminals:

```powershell
dotnet run --project src/Services/Users/Commerce.Users.Api
dotnet run --project src/Services/Products/Commerce.Products.Api
dotnet run --project src/Services/Orders/Commerce.Orders.Api
dotnet run --project src/Gateway/Commerce.Gateway
```

For the frontend (Node 22+; the Vite dev server is on port 8081 and proxies `/api` to `localhost:5000` and `/otlp` to `localhost:4318`):

```powershell
Set-Location src/Web
npm install
npm run dev
```

`Seed` and `Demo` are disabled by default in local `appsettings.json`. Enable them with environment variables when running services directly, for example `$env:Seed__Enabled='true'` and `$env:Demo__Enabled='true'` for Users, Products and Orders; the gateway only needs `$env:Demo__Enabled='true'` to forward scenarios. Local SQL connection strings already use the local-only default password; keep that in sync with `SQL_SA_PASSWORD` if you change it.

## Tests and validation

```powershell
dotnet test CommerceObservability.slnx
```

The test project covers deterministic fixtures, order request fingerprinting, FluentValidation rules, ProblemDetails/correlation behavior, scenario forwarding/fault middleware, downstream request-id propagation, and EF Core model metadata (no live SQL connection required).

```powershell
Set-Location src/Web
npm run lint
npm run build
```

```powershell
docker compose config --quiet
```

## Troubleshooting

- **`dockerDesktopLinuxEngine` pipe not found / cannot connect to Docker daemon:** start Docker Desktop and wait for the Linux engine to become ready before running Compose.
- **SQL Server healthcheck fails or services restart during first boot:** SQL Server takes time to initialize; check `docker compose logs sqlserver`, wait for the Compose healthcheck, then inspect `users`, `products` and `orders`. If you changed `SQL_SA_PASSWORD` after the `mssql-data` volume was created, either reuse the old password or reset the volume with `docker compose down -v`.
- **Port already in use:** host ports `1433`, `3000`, `3100`, `3200`, `4317`, `4318`, `5000`, `8081` (`WEB_PORT`), `9090` are mapped by Compose. Stop the conflicting process or change the host side of the mapping; for the storefront set `WEB_PORT` in `.env` to a free port.
- **No traces/metrics/logs after startup:** check `docker compose ps` and `docker compose logs otel-collector tempo loki prometheus grafana`; confirm the collector config and image tags accepted their configuration, then verify scrape targets in Prometheus.
- **Grafana dashboard/alert provisioning issues:** inspect `docker compose logs grafana` for provisioning errors; dashboards live under `infra/grafana/dashboards`, and datasource/dashboard/alert provisioning under `infra/grafana/provisioning`.
- **Reset everything:** `docker compose down -v` removes SQL, Prometheus, Tempo, Loki and Grafana volumes, forcing fresh migrations, seeds and re-provisioning on the next `up`.

## Notes and constraints

- Demo faults are deterministic and development-oriented; never enable `Demo__Enabled` on an untrusted deployment.
- The supplied credentials are local-only. Change `.env` values before exposing the stack.
- The gateway does not map `/internal/**` routes; those endpoints are for service-to-service calls on the Compose network.
- Browser traces are exported from the storefront through same-origin `/otlp/` to the collector; the browser sends no business identifiers as metric labels.
- No payment is taken, no inventory is decremented, and all order data is synthetic.
