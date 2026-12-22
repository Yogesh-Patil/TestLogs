# Commerce Observability

A small, runnable home-utilities storefront built to show how traces, metrics and logs line up across services. It uses ASP.NET Core 11 minimal APIs, YARP, React + TypeScript, SQL Server, OpenTelemetry, Prometheus, Tempo, Loki and Grafana.

The storefront is intentionally narrow: browse a catalogue, add items to a cart, place a demo order, inspect orders and inject deterministic faults from the Scenario Lab. There is no authentication, payment, shipping, messaging or stock decrement.

Everything runs natively on a Windows host with PowerShell 7. Docker is not required.

## Architecture

```text
Browser (React + OpenTelemetry Web SDK)
  |
  v
Vite dev server :8081 ---- /api/* ----> Gateway (YARP) :5000
  |                                        |       |         |
  |                                        v       v         v
  |                                      Users  Products   Orders
  |                                      :5101   :5102     :5103
  |                                        |       |         |
  |                                        +-------+---------+--> SQL Server :1433
  |                                                                (separate databases, Windows auth)
  |
  |  Gateway / services ---> OTel Collector :4317/:4318
  |                               |        |          |
  |                               v        v          v
  |                            Tempo   Prometheus    Loki
  |                            :3200     :9090      :3100
  |                               \        |          /
  |                                +-------+---------+
  |                                        v
  +---- /otlp/* (proxied) ------------> Grafana :3000
```

- `src/Services/Users` - users, `/api/users` and `/internal/users/lookup`.
- `src/Services/Products` - 38 home-utility products, `/api/products` and `/internal/products/lookup`.
- `src/Services/Orders` - checkout and order history, `/api/orders`; calls Users and Products over HTTP.
- `src/Gateway` - YARP reverse proxy, correlation/request-id handling and scenario-header forwarding.
- `src/Web` - Stockroom storefront, Vite dev server, browser OTLP traces; proxies `/api/` to the gateway and `/otlp/` to the collector.
- `src/BuildingBlocks/Commerce.ServiceDefaults` - OpenTelemetry, correlation, ProblemDetails, validation and demo-fault plumbing.
- `src/Contracts/Commerce.Contracts` - inter-service contracts, deterministic `DemoIds`, catalogue fixtures and scenario names.
- `infra` - collector, Prometheus, Tempo, Loki and Grafana provisioning plus dashboards. The local configuration files are rendered into `.local/config` by the setup script.
- `scripts` - PowerShell 7 scripts to set up, start, stop, inspect and reset the local Windows stack, plus scenario and alert helpers.
- `tests/Commerce.Tests` - unit and EF model metadata tests.
- `tests/k6/checkout.js` - checkout load and scenario harness.

Each service owns its database schema and has no foreign key into another service's database. `Orders.OrderItems` stores price snapshots so order history remains stable if catalogue data changes.

## Local Windows quick start

### Prerequisites

- Windows 10/11 with PowerShell 7 (`pwsh`).
- .NET 11 SDK.
- Node.js 22+ with npm.
- SQL Server listening on `localhost:1433` and reachable with Windows authentication. The signed-in Windows user must be able to create databases (the demo creates `CommerceUsers`, `CommerceProducts` and `CommerceOrders` through EF Core migrations). The default connection strings use `Integrated Security=True`.
- Internet access for the first setup so the pinned tools can be downloaded into `.local/tools` (OpenTelemetry Collector Contrib 0.167.0, Prometheus 3.17.0, Tempo 2.10.11, Loki 3.7.11, Grafana 12.4.17, k6 1.8.3).
- Free host ports: `1433` (SQL Server, already used by your SQL instance), `3000`, `3100`, `3200`, `4317`, `4318`, `5000`, `5101`, `5102`, `5103`, `8081`, `8888`, `9090`, `13133`, `14317`, `14318`, `9095`, `9096`.

### Step 1 - run setup once

From the repository root:

```powershell
Set-Location D:\YogeshWork_new01\OpenCode\TestLogs
Set-ExecutionPolicy -Scope Process Bypass
.\scripts\setup-local.ps1
```

If your execution policy allows local scripts, the `Set-ExecutionPolicy` line is optional.

`setup-local.ps1`:

1. Verifies `dotnet` (11.x SDK), `node` (22+), `npm`, `tar.exe`, `curl.exe` and SQL Server connectivity with Windows authentication.
2. Downloads and extracts the pinned observability and k6 Windows binaries into `.local/tools`.
3. Renders local runtime configs into `.local/config` from the files under `infra/`, replacing paths with absolute Windows paths.
4. Runs `npm install` in `src/Web` if `node_modules` is missing.
5. Creates the `.local/data`, `.local/logs` and `.local/pids` folders.

Re-run `setup-local.ps1` after editing any config under `infra/` so `.local/config` is refreshed. Use `-SkipDownload` or `-SkipSqlCheck` if needed.

### Step 2 - start the entire app

```powershell
.\scripts\start-local.ps1
```

The script builds `CommerceObservability.slnx`, then starts these native processes and waits for each health endpoint:

| Process | Binary | Default URL / port |
| --- | --- | --- |
| Tempo | `.local/tools/tempo/.../tempo.exe` | <http://localhost:3200> (OTLP receiver on `14317`/`14318`) |
| Loki | `.local/tools/loki/.../loki-windows-amd64.exe` | <http://localhost:3100> |
| Prometheus | `.local/tools/prometheus/.../prometheus.exe` | <http://localhost:9090> |
| OTel Collector | `.local/tools/otel-collector/.../otelcol-contrib.exe` | `localhost:4317` (gRPC), `localhost:4318` (HTTP), metrics `localhost:8888`, health `localhost:13133` |
| Users | `src/Services/Users/.../Commerce.Users.Api.exe` | <http://localhost:5101> |
| Products | `src/Services/Products/.../Commerce.Products.Api.exe` | <http://localhost:5102> |
| Orders | `src/Services/Orders/.../Commerce.Orders.Api.exe` | <http://localhost:5103> |
| Gateway | `src/Gateway/.../Commerce.Gateway.exe` | <http://localhost:5000> |
| Grafana | `.local/tools/grafana/.../bin/grafana.exe` | <http://localhost:3000> |
| Web (Vite) | `node` + `node_modules/vite/bin/vite.js` | <http://localhost:8081> |
| SQL Server | existing Windows service | `localhost:1433` |

`start-local.ps1` sets `ASPNETCORE_ENVIRONMENT=Development`, `Seed__Enabled=true`, `Demo__Enabled=true`, `Observability__Enabled=true`, `Observability__OtlpEndpoint=http://localhost:4317`, `Observability__Environment=local-windows` and `OTEL_METRIC_EXPORT_INTERVAL=15000` for the services. It is idempotent: components that are already running are skipped, so it can also restart a single stopped component. Use `-SkipBuild` to skip the .NET build or `-NoWeb` to skip Vite.

Runtime files stay out of git under `.local/`:

- Tools: `.local/tools`
- Rendered configs: `.local/config`
- Data: `.local/data`
- Logs: `.local/logs` (`<name>.out.log`, `<name>.err.log`, `grafana/grafana.log`)

### Step 3 - check status and smoke test

```powershell
.\scripts\status-local.ps1
```

Expected: every component shows `ok`, SQL Server is reachable, and the alert rules are provisioned.

```powershell
Invoke-RestMethod http://localhost:5000/health/ready
Invoke-RestMethod 'http://localhost:5000/api/products?pageSize=5'
Invoke-RestMethod http://localhost:5000/api/users?limit=5
Invoke-RestMethod 'http://localhost:5000/api/orders?pageSize=5'
Invoke-RestMethod 'http://localhost:8081/api/products?pageSize=5'
```

Open the storefront at <http://localhost:8081>.

### URLs and ports

| Host URL | Component | Notes |
| --- | --- | --- |
| <http://localhost:8081> | Web storefront | Vite dev server; proxies `/api/` to the gateway and `/otlp/` to the collector |
| <http://localhost:5000> | Gateway | Direct API access; `/api/users`, `/api/products`, `/api/orders` |
| <http://localhost:5101> / `5102` / `5103` | Users / Products / Orders | Direct service endpoints, including `/internal/**` |
| <http://localhost:3000> | Grafana | Anonymous Viewer; sign in as `admin` for alert rule editing |
| <http://localhost:9090> | Prometheus | Metrics, targets and query UI |
| <http://localhost:3200> | Tempo | Trace query API |
| <http://localhost:3100> | Loki | Log query API |
| `localhost:4317` / `localhost:4318` | OTel Collector | OTLP gRPC / HTTP ingest |
| `localhost:8888` | OTel Collector metrics | Internal collector metrics scraped by Prometheus |
| `localhost:13133` | OTel Collector health | Returns `Server is running` |
| `localhost:1433` | SQL Server | Windows authentication (`Integrated Security=True`) |
| `localhost:5000/health/ready` | Gateway readiness | Also `/health/live` |

The services also expose `/health/live` and `/health/ready` on `5101`, `5102` and `5103`. Tempo uses `14317`/`14318` for its OTLP receiver because the Collector owns `4317`/`4318` on the host; the rendered collector config forwards traces to `127.0.0.1:14317`.

Grafana admin credentials default to `admin` / `admin` (anonymous Viewer access is enabled). Set `GRAFANA_ADMIN_PASSWORD` in your PowerShell session before `start-local.ps1` to change the password. These are local-only demo defaults.

On first start, when a database is empty and `Seed__Enabled=true`, the services create and seed:

- 25 shoppers (`Seed__Enabled` on Users).
- 38 products in `DemoCatalog` (`Seed__Enabled` on Products).
- 120 historical orders across those users and products (`Seed__Enabled` on Orders), including stored item prices.

Seed is deterministic; identifiers use `DemoIds.User(n)` and `DemoIds.Product(n)`. Seeding only runs when a table is empty.

## Everyday commands

```powershell
.\scripts\start-local.ps1                              # build if needed and start anything not running
.\scripts\status-local.ps1                             # process, health and SQL checks
.\scripts\stop-local.ps1                               # stop all local processes
.\scripts\stop-local.ps1 -Name loki                    # stop one component
.\scripts\setup-local.ps1                              # re-download missing tools and re-render configs
.\scripts\reset-local.ps1                              # stop all, purge telemetry data, drop Commerce databases
.\scripts\reset-local.ps1 -KeepDatabases               # stop and purge telemetry only
.\scripts\reset-local.ps1 -KeepTelemetry               # stop and drop databases only
```

Stopping one component and running `start-local.ps1` again restarts only what is missing. For example, to exercise the telemetry-target-down alert:

```powershell
.\scripts\stop-local.ps1 -Name loki
# wait for the alert to evaluate, then restore
.\scripts\start-local.ps1
```

To run a single service in the foreground for debugging, stop it first, then use `dotnet run`. For example:

```powershell
.\scripts\stop-local.ps1 -Name products
dotnet run --project src/Services/Products/Commerce.Products.Api
```

Local `appsettings.json` / `appsettings.Development.json` defaults already point to `http://localhost:5101`, `5102`, `5103`, gateway `5000`, OTLP `http://localhost:4317`, and SQL Server `localhost,1433` with Windows authentication. The Development settings enable `Seed` and `Demo`.

## API overview

The gateway exposes only `/api/users/**`, `/api/products/**` and `/api/orders/**`. Orders calls Users and Products through their `/internal/**` endpoints (`http://localhost:5101` and `http://localhost:5102` by default).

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

Fault injection is gated by `Demo:Enabled`. `appsettings.Development.json` enables it and `scripts/start-local.ps1` also sets `Demo__Enabled=true` for the gateway and services. The gateway strips `X-Demo-Scenario` unless demo mode is enabled and the value is one of the four known scenarios; empty values pass through as normal traffic.

| `SCENARIO` / `X-Demo-Scenario` | Where it applies | Effect | Typical observation |
| --- | --- | --- | --- |
| empty / `clean` | nowhere | Normal checkout | `201`, normal latency, no injected fault tags. `clean` is a k6/harness label; no `X-Demo-Scenario` header (or an empty value) is sent |
| `slow-order` | Orders service, `/api/orders` | Adds 1,500 ms middleware delay before the endpoint/handler | Server P95 rises; handler creation-duration P95 stays normal (the deliberate alert blind spot) |
| `slow-product` | Products routes (`/internal/products` and `/api/products` under an active scenario) | Adds 1,500 ms middleware delay | Orders waits on Products inside its handler; both server P95 and order creation P95 rise |
| `product-error` | Products routes under an active scenario | Returns `503 demo_injected_fault` with a ProblemDetails body | Orders maps the failed lookup to `503 dependency_unavailable`; 5xx and dependency-failure alerts fire |
| `order-error` | Orders service, `/api/orders` | Returns `503 demo_injected_fault` before endpoint validation/handler | 5xx alerts fire; no order is stored and the Orders business rejection metric is not incremented because the handler never runs |

The Scenario Lab in `src/Web` lets you choose a scenario before checkout. Only `POST /api/orders` from the frontend carries the chosen scenario header. The header is reset on page reload and only affects requests where the target service and path match the table above.

## Telemetry pipeline

The Collector receives OTLP on `4317` (gRPC) and `4318` (HTTP) and fans out:

- Traces to Tempo OTLP gRPC (`127.0.0.1:14317`).
- Metrics to Prometheus via remote write (`http://127.0.0.1:9090/api/v1/write`); Prometheus is started with `--web.enable-remote-write-receiver`.
- Logs to Loki's native OTLP endpoint (`http://127.0.0.1:3100/otlp`).

Prometheus also scrapes the Collector's internal metrics (`127.0.0.1:8888`), Prometheus itself, Tempo and Loki. Grafana is provisioned with datasource UIDs `prometheus`, `tempo` and `loki`:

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

The local `start-local.ps1` sets `OTEL_METRIC_EXPORT_INTERVAL=15000`, so services export metrics every 15 seconds. If you run a service manually with `dotnet run`, the OpenTelemetry SDK default is 60 seconds. The Prometheus datasource declares a 30-second scrape interval (`timeInterval: 30s`), which keeps Grafana's `$__rate_interval` at 2 minutes or more so dashboard rate and histogram queries stay populated at either export cadence.

Example checks:

```powershell
(Invoke-RestMethod 'http://localhost:9090/api/v1/query?query=up').data.result |
  Select-Object -ExpandProperty metric

(Invoke-RestMethod 'http://localhost:9090/api/v1/targets').data.activeTargets |
  Select-Object job, health, scrapeUrl

(Invoke-RestMethod 'http://localhost:3200/api/search?tags=service.name%3Dorders&limit=5').traces

$headers = @{ Authorization = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('admin:admin')) }
(Invoke-RestMethod 'http://localhost:3000/api/prometheus/grafana/api/v1/rules' -Headers $headers).data.groups |
  ForEach-Object { $_.rules } | Select-Object name, state, health
```

## Grafana dashboards

Both dashboards are provisioned from `infra/grafana/dashboards` and refresh every 10 seconds. Grafana's default home dashboard points to `commerce-overview.json`.

The dashboards show live telemetry, not seeded database rows. Immediately after a reset with no browser or API traffic, request-rate panels can show 0 and latency/order panels can be empty; open the storefront or run a scenario and allow one export interval (~15 seconds) for the panels to populate. The Telemetry scrape targets panel remains populated while Prometheus is up. The Prometheus datasource uses `timeInterval: 30s`, so `$__rate_interval` is at least 2 minutes and rate panels do not go empty between metric exports.

- **Commerce Overview — RED & Orders**: <http://localhost:3000/d/commerce-overview>
  - Template variables: Service (multi + All), Route (multi + All), Environment (multi + All).
  - Request rate, 5xx ratio, P95, P99; latency P50/P95/P99 by service; latency/error ratios by route; Orders created/rejected per minute and rejection ratio; order creation P95 by outcome; outbound HTTP P95; telemetry scrape target health.
  - Use the dashboard link to jump to the drilldown dashboard with variables preserved.
- **Commerce Drilldown & Alert Quality**: <http://localhost:3000/d/commerce-drilldown>
  - Focuses on one selected service (defaults to `orders`) with route/environment filters.
  - Compares server P95 against the Orders handler-creation P95 with a 0.75 s threshold line, and 5xx ratio against the 5% tuned threshold.
  - Loki logs panel filtered by `service_name` and valid for both All and a selected service; click a linked `trace_id` derived field to open Tempo.
  - Alert list for `Commerce Observability` alerts.

## Alert quality lab

The alert rules live in `infra/grafana/provisioning/alerting/alert-rules.yaml` under the folder `Commerce Observability`, with a 10-second evaluation interval. Tuned SLO rules add a minimum-traffic guard and a hold period so quiet-hour noise does not page; one deliberately noisy training rule is included for comparison. The runbook annotations on the provisioned rules link to this section.

| UID | Tuned signal | Condition and guard | Hold | Truth label / how to exercise it |
| --- | --- | --- | --- | --- |
| `commerce-api-p95-high` | Server HTTP P95 latency | `histogram_quantile(0.95, ...)` per service `> 0.75 s`, only when that service handles `> 0.2 req/s` | 2m | True positive: sustained `slow-order` or `slow-product` load |
| `commerce-api-5xx-ratio` | Server 5xx ratio | 5xx / total `> 5%`, only when total traffic `> 0.1 req/s` | 1m | True positive: sustained `order-error` or `product-error` load |
| `commerce-dependency-failures` | Orders rejected for dependency failure | `sum(rate(commerce_orders_rejected_total{failure_reason="dependency_unavailable"}[2m])) > 0.05/s` (more than 3/min) | 1m | True positive: `product-error` load. Client errors such as `user_not_found` are excluded |
| `commerce-order-duration-p95` | Orders handler creation P95 | `histogram_quantile(0.95, commerce.orders.creation.duration{order_outcome="created"}) > 0.75 s`, guarded by creation rate `> 0.1/s` | 2m | True positive: `slow-product`; false negative: `slow-order` because the delay is middleware before the handler and before this histogram is recorded |
| `commerce-telemetry-target-down` | Scrape targets | `min(up{job=~"prometheus|otel-collector|tempo|loki"}) < 1` | 2m | True positive: stop Loki/Tempo/the Collector (`.\scripts\stop-local.ps1 -Name loki`, wait, then `.\scripts\start-local.ps1`) |
| `commerce-noisy-any-5xx` | Any 5xx, no guard | `sum by (service_name) (increase(http_server_request_duration_seconds_count{http_response_status_code=~"5.."}[2m])) > 0` | 0s | Intentionally noisy training rule (`severity=info`, `alert_quality=false-positive-demo`); a single failed request can fire it for up to the 2-minute increase window |

### Step-by-step scenario evaluation

Start from a clean state before a controlled evaluation:

```powershell
.\scripts\reset-local.ps1
.\scripts\start-local.ps1
```

Wait about 20 seconds for the first OTel metric export (the local stack exports every 15 seconds), then confirm the baseline:

```powershell
.\scripts\check-alerts.ps1
```

All six rules should be `inactive`. Then run each scenario and watch the alert states:

1. **Clean baseline / true negative**: run clean checkout for at least 3 minutes.

   ```powershell
   .\scripts\run-scenario.ps1 -Scenario clean -Duration 3m
   .\scripts\check-alerts.ps1
   ```

   Expect HTTP `201`, `http_req_failed < 1%`, `http_req_duration p(95) < 1 s`, and all tuned alerts inactive. The noisy rule stays inactive because there are no 5xx responses.

2. **Slow-order middleware / blind spot**: run for at least 3 minutes.

   ```powershell
   .\scripts\run-scenario.ps1 -Scenario slow-order -Duration 3m
   .\scripts\check-alerts.ps1 -Watch -Seconds 180
   ```

   Expect `commerce-api-p95-high` to fire for `gateway` and `orders` after the 2-minute hold, while `commerce-order-duration-p95` stays normal because the 1.5 s delay happens before the handler's creation histogram. Compare "Server P95 vs Orders handler P95" in the drilldown dashboard.

3. **Slow-product inside checkout**: run for at least 3 minutes.

   ```powershell
   .\scripts\run-scenario.ps1 -Scenario slow-product -Duration 3m
   .\scripts\check-alerts.ps1 -Watch -Seconds 180
   ```

   Expect both `commerce-api-p95-high` (gateway/orders/products) and `commerce-order-duration-p95` to fire.

4. **Product error / dependency failures**: run for at least 2 minutes.

   ```powershell
   .\scripts\run-scenario.ps1 -Scenario product-error -Duration 2m
   .\scripts\check-alerts.ps1 -Watch -Seconds 180
   ```

   Expect `commerce-api-5xx-ratio` and `commerce-dependency-failures` to fire, plus the noisy training rule. Orders maps Products' injected `503 demo_injected_fault` to `503 dependency_unavailable` and increments `commerce_orders_rejected_total{failure_reason="dependency_unavailable"}`.

5. **Order error / handler bypass**: run for at least 2 minutes.

   ```powershell
   .\scripts\run-scenario.ps1 -Scenario order-error -Duration 2m
   .\scripts\check-alerts.ps1 -Watch -Seconds 180
   ```

   Expect `commerce-api-5xx-ratio` (gateway and orders) and `commerce-noisy-any-5xx` to fire, while `commerce-dependency-failures` stays normal because the fault runs before the Orders handler and its rejection counter is not incremented.

6. **Noisy control**: with the stack otherwise quiet and tuned rules healthy, send one failing request:

   ```powershell
   $body = '{"userId":"00000000-0000-4000-8000-409600000001","items":[{"productId":"00000000-0000-4000-8000-819200000001","quantity":1}]}'
   curl.exe -i -X POST http://localhost:5000/api/orders `
     -H "Content-Type: application/json" `
     -H "Idempotency-Key: noisy-demo-1" `
     -H "X-Demo-Scenario: order-error" `
     -d $body
   ```

   `commerce-noisy-any-5xx` should fire on the next evaluation after the metric export because an error appeared in the 2-minute window. The tuned 5xx ratio rule should stay green because a single request is far below its rate guard and threshold. Wait for the 2-minute window to pass (or reset) before the next clean assertion.

Expected alert matrix:

| Scenario | Tuned alerts expected | Noisy rule |
| --- | --- | --- |
| `clean` | None | Inactive |
| `slow-order` | `commerce-api-p95-high` (gateway/orders); `commerce-order-duration-p95` stays normal | Inactive |
| `slow-product` | `commerce-api-p95-high`; `commerce-order-duration-p95` | Inactive |
| `product-error` | `commerce-api-5xx-ratio`; `commerce-dependency-failures` | Firing |
| `order-error` | `commerce-api-5xx-ratio`; dependency rule stays normal | Firing |

Timing caveats:

- The local stack exports OTel metrics every 15 seconds, so new samples reach Prometheus within roughly 15-30 seconds. A manually run service without `OTEL_METRIC_EXPORT_INTERVAL` uses the 60-second default; the dashboards stay valid because `$__rate_interval` is at least 2 minutes.
- Tuned rules use 1-2 minute `for` holds; poll after the load ends rather than checking immediately.
- Rates use 2-minute to 5-minute windows, so previous scenarios can overlap. Reset (`.\scripts\reset-local.ps1` + `.\scripts\start-local.ps1`) between controlled runs if you need a quiet baseline.
- The metrics use `deployment.environment.name=local-windows` for services and `demo` for browser spans; both appear in the Environment dashboard variable.

### Alert checks in Grafana

- Anonymous Viewer access can view folders, dashboards and alerts. Sign in as `admin` / `GRAFANA_ADMIN_PASSWORD` (default `admin`) to edit rules.
- Open **Alerting -> Alert rules -> Commerce Observability**, or use the drilldown dashboard's alert list panel.
- `check-alerts.ps1` queries Grafana's `/api/prometheus/grafana/api/v1/rules` endpoint and prints each rule's `state`, `health` and firing/pending series labels. Use `-Watch -Seconds 180` to poll every 10 seconds.
- For ad-hoc checks, Prometheus UI is at <http://localhost:9090>; the rules' PromQL can be pasted there against the `prometheus` datasource. Tempo and Loki are reachable through Grafana Explore using the provisioned datasources.

## k6 checkout load harness

`tests/k6/checkout.js` runs a constant-arrival-rate checkout load through the storefront Vite proxy. It discovers seeded users and products in `setup()`, then creates orders with unique `Idempotency-Key` and `X-Request-ID` headers. The script validates expected status and ProblemDetails codes for fault scenarios instead of treating expected 503s as failures.

Use the wrapper script so the downloaded k6 binary and arguments are handled for you:

```powershell
.\scripts\run-scenario.ps1 -Scenario clean -Duration 3m -Rate 5
```

Parameters of `run-scenario.ps1`:

| Parameter | Default | Purpose |
| --- | --- | --- |
| `-Scenario` | `clean` | `clean`, `slow-order`, `slow-product`, `product-error`, or `order-error` |
| `-Duration` | `3m` | Arrival-rate duration; use at least 3 minutes for the 2-minute alert holds |
| `-Rate` | `5` | Checkout iterations per second |
| `-BaseUrl` | `http://localhost:8081` | Web/Vite URL (proxies `/api` to the gateway) |
| `-TestId` | generated | Metric tag and summary file name to identify a run |

The underlying k6 environment variables are `BASE_URL`, `SCENARIO`, `DURATION`, `RATE`, `VUS` / `MAX_VUS` (default `20` / `60`) and `TEST_ID`. Each run exports a summary to `.local/logs/k6-<TestId>.json`.

Suggested sequence for the lab:

```powershell
# Clean baseline: expect 201 responses and no tuned alerts.
.\scripts\run-scenario.ps1 -Scenario clean -Duration 3m

# Slow-order middleware: server P95 fires, handler-duration rule is a blind spot.
.\scripts\run-scenario.ps1 -Scenario slow-order -Duration 3m

# Slow-product lookup inside checkout: both server and handler P95 rise.
.\scripts\run-scenario.ps1 -Scenario slow-product -Duration 3m

# Product error: 503 dependency_unavailable; 5xx and dependency alerts fire.
.\scripts\run-scenario.ps1 -Scenario product-error -Duration 2m

# Order error: 503 demo_injected_fault; 5xx fires, handler rejection metric does not increment.
.\scripts\run-scenario.ps1 -Scenario order-error -Duration 2m

# Evaluate alert state while/after a run.
.\scripts\check-alerts.ps1 -Watch -Seconds 180
```

The clean scenario enforces `http_req_failed < 1%` and `http_req_duration p(95) < 1 s` thresholds; all scenarios require check success above 99%. Slow and error scenarios intentionally avoid a failed-request threshold because their expected outcomes are slow or 503. Successful clean/slow iterations create real rows in the Orders database; use `.\scripts\reset-local.ps1` to drop the Commerce databases and purge telemetry data, then `.\scripts\start-local.ps1` to reseed.

## Tests and validation

Stop the local stack first (`.\scripts\stop-local.ps1`) before running `dotnet test`: the running service executables lock the Debug assemblies that the test build replaces.

```powershell
.\scripts\stop-local.ps1
dotnet test CommerceObservability.slnx --nologo
```

The test project covers deterministic fixtures, order request fingerprinting, FluentValidation rules, ProblemDetails/correlation behavior, scenario forwarding/fault middleware, downstream request-id propagation, and EF Core model metadata (no live SQL connection required).

```powershell
Set-Location src/Web
npm run lint
npm run build
Set-Location ../..
```

Optional local validation:

```powershell
Get-ChildItem scripts\*.ps1 | ForEach-Object { [void][System.Management.Automation.Language.Parser]::ParseFile($_.FullName, [ref]$null, [ref]$null) }

$promtool = Get-ChildItem .local\tools -Recurse -Filter promtool.exe | Select-Object -First 1 -ExpandProperty FullName
& $promtool check config .local\config\prometheus.yml
```

## Troubleshooting

- **Scripts cannot run because of execution policy:** run `Set-ExecutionPolicy -Scope Process Bypass` in the same PowerShell session, then rerun the script.
- **SQL Server login or connection failure:** verify the SQL Server service is running (`Get-Service MSSQLSERVER`, or your named instance), test with `sqlcmd -S localhost,1433 -E -C -Q "SELECT 1"`, and make sure your Windows user can sign in and create databases. If your SQL Server uses a different instance or port, update `ConnectionStrings__UsersDb`, `ConnectionStrings__ProductsDb` and `ConnectionStrings__OrdersDb` in the three `appsettings.json` files (or set them as environment variables). If you use SQL authentication instead of Windows authentication, set `User Id=...;Password=...` in those connection strings and rerun `.\scripts\setup-local.ps1 -SkipSqlCheck` if `sqlcmd` Windows auth is unavailable.
- **Port already in use:** ports `3000`, `3100`, `3200`, `4317`, `4318`, `5000`, `5101`, `5102`, `5103`, `8081`, `8888`, `9090`, `13133`, `14317`, `14318`, `9095`, `9096` must be free. Run `.\scripts\status-local.ps1`, stop conflicting processes, or change the host port in the corresponding config plus `scripts/start-local.ps1` and `scripts/setup-local.ps1` tokens. Note that port `8080` is not used by the local stack.
- **Tool download failed:** rerun `.\scripts\setup-local.ps1`. Incomplete archives are kept in `.local\downloads`; delete the failed archive and retry. Already-installed tools are skipped.
- **No traces, metrics or logs after startup:** run `.\scripts\status-local.ps1` and inspect `.local\logs\*.out.log` / `*.err.log` plus `.local\logs\grafana\grafana.log`. Confirm Prometheus targets are `up` (`http://localhost:9090/targets`) and wait up to 20 seconds for the first metric export. A one-off Loki `empty ring` message during startup is harmless.
- **Grafana dashboard or alert provisioning issues:** inspect `.local\logs\grafana\grafana.log`; dashboards live under `infra/grafana/dashboards`, and datasource/dashboard/alert templates live under `infra/grafana/provisioning`. Re-run `.\scripts\setup-local.ps1` after editing them, then `.\scripts\start-local.ps1`.
- **Frontend proxy errors:** make sure the gateway is healthy on `http://localhost:5000/health/ready` and Vite is running on `8081`; restart the web process with `.\scripts\stop-local.ps1 -Name web` followed by `.\scripts\start-local.ps1`.
- **Reset everything:** `.\scripts\reset-local.ps1` stops all processes, removes `.local\data` and `.local\logs`, drops `CommerceUsers`, `CommerceProducts` and `CommerceOrders`, and leaves downloaded tools and rendered configs in place. The next `start-local.ps1` runs fresh migrations, seeds and Grafana provisioning.

## Notes and constraints

- Demo faults are deterministic and development-oriented; never enable `Demo__Enabled` on an untrusted deployment.
- Grafana credentials are local-only defaults; change `GRAFANA_ADMIN_PASSWORD` before exposing the stack. SQL Server access uses Windows authentication.
- The gateway does not map `/internal/**` routes; those endpoints are exposed directly on the service ports for service-to-service calls.
- Browser traces are exported from the storefront through same-origin `/otlp/` to the collector; the browser sends no business identifiers as metric labels.
- No payment is taken, no inventory is decremented, and all order data is synthetic.
