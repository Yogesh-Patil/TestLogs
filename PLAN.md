# Remaining Plan — Commerce Observability Demo (Native Windows)

Updated: 2026-12-22

Docker has been removed from the local workflow. The stack runs natively on Windows with PowerShell 7 and the pinned tools under `.local/tools`; `README.md` is the primary runbook. This file tracks remaining optional work and the last verification baseline.

## Current Baseline

- Fresh local reset and start (`.\scripts\reset-local.ps1` then `.\scripts\start-local.ps1`): all 10 local processes healthy (Tempo, Loki, Prometheus, OTel Collector, Users, Products, Orders, Gateway, Grafana, Web), SQL Server reachable on `localhost:1433` with Windows authentication.
- Seeded data on fresh databases: 25 users, 38 products, 120 historical orders.
- Storefront: `http://localhost:8081`; gateway: `http://localhost:5000`; Grafana: `http://localhost:3000` (`admin` / `admin`, anonymous Viewer).
- Prometheus: `http://localhost:9090` (targets `prometheus`, `otel-collector`, `tempo`, `loki` all `up`); Collector metrics: `http://localhost:8888`; Tempo: `http://localhost:3200`; Loki: `http://localhost:3100`.
- Collector config migrated off deprecated components: exporters `otlp_grpc/tempo` and `otlp_http/loki`, batching via `queue_batch` processor. Startup logs show no deprecation warnings.
- Traces, logs and metrics verified after migration: an order request produced a Tempo trace spanning gateway/orders/products/users, Loki order logs, and Prometheus HTTP histograms.
- Grafana provisioning verified: datasources `prometheus`/`tempo`/`loki`, dashboards `commerce-overview`/`commerce-drilldown`, six alert rules.

### Verification Results

- `dotnet test CommerceObservability.slnx --nologo` (with the local stack stopped): 61 passed.
- `npm run lint` and `npm run build` in `src/Web`: passed.
- All `scripts/*.ps1` parse cleanly; `promtool check config .local\config\prometheus.yml` succeeds.
- Clean alert baseline after fresh start: 6 rules, 0 firing/pending.
- Final clean reset after scenario validation: all 10 processes healthy, fresh seed counts restored (25 users / 38 products / 120 orders), 6 rules inactive, 0 firing/pending.
- Full 3-minute `slow-order` k6 run (`-Rate 5`): 901 iterations, 903 HTTP requests, 0 HTTP failures, 100% checks, P95 ~1.53 s.
  - Server P95 (`gateway`/`orders`) ~2.45 s; `commerce-api-p95-high` fired for `gateway`/`orders` after its hold; `commerce-order-duration-p95` stayed inactive (expected middleware blind spot).
  - Metrics: server P95 ~2.45 s for gateway/orders; order creation P95 ~22 ms.
- Earlier short native smoke runs of all five scenarios passed 100% k6 checks and produced the expected alert families; full-duration native runs for `slow-product`, `product-error` and `order-error` are optional.
- Grafana data-visibility fix verified: Prometheus datasource `timeInterval=30s` (`$__rate_interval` at least 2 minutes) and local metric export every 15 s (4 samples/min); a 40 s clean k6 smoke at 5 iters/s passed 201 iterations with 100% checks, 0 HTTP failures and 0 firing/pending rules. Overview and drilldown dashboards populated in headless Chrome, and the drilldown logs panel works with Service=All after adding a non-empty Loki matcher.

## Pending / Optional Tasks

### P1 (Optional) — Full-duration native scenario confirmation

- Run `slow-product`, `product-error`, and `order-error` for their full durations (3m for `slow-product`, 2m for the error scenarios) from a clean reset if a complete native-host alert matrix record is desired.
- Expected matrix is documented in `README.md#alert-quality-lab`; use `.\scripts\check-alerts.ps1 -Watch -Seconds 180`.

### P2 (Optional) — Clean final state

- After any fault validation, restore the quiet baseline:
  - `.\scripts\reset-local.ps1`
  - `.\scripts\start-local.ps1`
  - Wait ~20 s, then `.\scripts\check-alerts.ps1` should report 0 firing/pending.

## Runbook and Cautions

- Start/stop/inspect: `.\scripts\start-local.ps1`, `.\scripts\stop-local.ps1`, `.\scripts\status-local.ps1`.
- Restart one component: `.\scripts\stop-local.ps1 -Name <component>` then `.\scripts\start-local.ps1`.
- Run a scenario: `.\scripts\run-scenario.ps1 -Scenario <scenario> -Duration <duration> -Rate <rate>`.
- Alert watch: `.\scripts\check-alerts.ps1 -Watch -Seconds 180`.
- Stop the stack before `dotnet test`; running service executables lock the Debug assemblies.
- The local stack exports OTel metrics every 15 s (`OTEL_METRIC_EXPORT_INTERVAL=15000`); a manually run service defaults to 60 s. The Grafana Prometheus datasource uses `timeInterval: 30s` so `$__rate_interval` is at least 2 minutes and rate/histogram panels remain populated at either cadence. Tuned rules use 1-2 minute holds; rate windows are 2-5 minutes, so previous scenarios can overlap unless reset.
- Host port `8080` is occupied by an unrelated service and returns HTTP 403; the local storefront uses `http://localhost:8081`.
- Do not kill the user's interactive browser window titled `Stockroom`; it can add small manual traffic/5xx noise. Reset before controlled alert assertions.
- Do not commit changes unless explicitly requested.

## Historical Notes

- Earlier Docker-based validation (before the Windows migration) completed the same alert matrix: clean baseline, `slow-order` blind spot, `slow-product` double latency alerts, `order-error` tuned 5xx + noisy rule, `product-error` dependency failures, and single-request noisy contrast.
- Old temporary helper scripts/logs under `C:\Users\Patil\AppData\Local\Temp\opencode\` are not required for the native workflow.
