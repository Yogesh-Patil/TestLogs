# Remaining Plan — Commerce Observability Demo

Updated: 2026-12-21

Required implementation and validation work is complete. The only remaining item is optional cleanup of OpenTelemetry Collector deprecation warnings, followed by a regression check. Keep this plan updated if new issues are found.

## Current Baseline

- Stack is running from a fresh reset (`docker compose down -v` then `docker compose up -d`); all 11 services are up and SQL Server is healthy.
- Storefront: `http://localhost:8081`
- API gateway: `http://localhost:5000`
- Grafana: `http://localhost:3000` (`admin` / `admin`, anonymous Viewer enabled)
- Prometheus: `http://localhost:9090`; Collector metrics: `http://localhost:8888/metrics`
- Tempo: `http://localhost:3200`; Loki: `http://localhost:3100`
- Alert baseline: all six Grafana alert rules are normal/inactive; active Alertmanager alerts = 0.
- Static verification passed:
  - `dotnet test CommerceObservability.slnx --nologo` -> 61 passed
  - `npm run lint && npm run build` in `src/Web` -> passed
  - `docker compose config --quiet` -> passed
  - All Compose/Collector/Prometheus/Tempo/Loki/Grafana YAML and dashboard JSON parse successfully.
- k6 and alert validation passed:
  - Clean baseline: 901 iterations, 100% checks, 0 failures, P95 ~30 ms, tuned alerts normal.
  - `slow-order`: server P95 fired for `gateway` and `orders`; `commerce-order-duration-p95` stayed normal (expected blind spot).
  - `slow-product`: server P95 fired for `gateway`/`orders`/`products`; `commerce-order-duration-p95` fired.
  - `order-error`: 5xx-ratio and noisy rules fired for `gateway`/`orders`; dependency-failure rule stayed normal.
  - `product-error`: 5xx-ratio fired for all three services; dependency-failure rule fired (~5/s dependency rejections).
  - Single-request noisy contrast: noisy rule fired for `gateway`/`orders`, all tuned rules stayed normal, and noisy auto-resolved after its 2m window.
- Repository working tree was clean before adding this plan file.

## Pending Tasks

### P1 (Optional) — Remove OpenTelemetry Collector deprecation warnings

Collector version `0.167.0` currently logs these warnings:

- `"otlp" alias is deprecated; use "otlp_grpc" instead` (exporter `otlp/tempo`)
- `"otlphttp" alias is deprecated; use "otlp_http" instead` (exporter `otlphttp/loki`)
- `The batch processor is deprecated. Use exporter-level batching or the queue_batch processor.` Follow `https://opentelemetry.io/blog/2026/collector-batching-migration/`

File: `infra/otel/otel-collector.yaml`

Steps:

1. Rename exporters and all pipeline references:
   - `otlp/tempo` -> `otlp_grpc/tempo` (keep `endpoint: tempo:4317` and `tls.insecure: true`)
   - `otlphttp/loki` -> `otlp_http/loki` (keep `endpoint: http://loki:3100/otlp`)
2. Migrate batching away from the deprecated `batch` processor using the linked migration guide:
   - Preserve equivalent batching behavior (`timeout: 2s`, `send_batch_size: 1024`) via exporter-level batching or `queue_batch`.
   - Preserve `memory_limiter` behavior and keep traces/metrics/logs pipelines intact.
   - Do not remove the Prometheus remote-write exporter queue/retry settings.
3. Validate and recreate Collector:
   - `docker compose config --quiet`
   - `docker compose up -d --force-recreate otel-collector` (or full reset if required)
   - Verify Collector config has no deprecated components left.
4. Check logs:
   - `docker compose logs --no-color otel-collector` should show no deprecation warnings and no new errors.
   - Collector health port `13133` is not published to the host; do not probe `localhost:13133`.
5. Regression verification:
   - Wait at least 60 seconds for the default OTel metric export interval, then verify Prometheus targets `otel-collector`, `tempo`, `prometheus`, and `loki` are all `up`.
   - Confirm metrics families are present: `http_server_request_duration_seconds_*`, `commerce_orders_*`, `dotnet_*`.
   - Send/load a request and confirm a Tempo trace contains gateway, Orders, Products, and SQL spans; confirm its trace ID links logs in Loki.
   - Run a clean k6 baseline for 3 minutes and confirm 100% checks, 0 failures, normal latency, and all tuned alerts normal.
6. Final static checks and clean state:
   - `dotnet test CommerceObservability.slnx --nologo` (expect 61 passed)
   - `npm run lint && npm run build` in `src/Web`
   - `docker compose config --quiet`
   - Reset to clean baseline if any fault scenario was run: `docker compose down -v; docker compose up -d`, then verify readiness and 0 active alerts.

### P2 (Optional) — Preserve notes and logs

- k6 run logs are in `C:\Users\Patil\AppData\Local\Temp\opencode\k6-*.log`.
- Helper scripts are in `C:\Users\Patil\AppData\Local\Temp\opencode\`:
  - `alert_state.py`, `metrics_snapshot.py`, `wait_ready.py`, `runtime_verify.py`, `check_grafana_config.py`, `validate_configs.py`
- `wait_ready.py` was updated to exclude the unpublished Collector host health check.
- `api_smoke.py` contains known invalid `totalCount` assertions (`items`/`total` schema is correct); do not treat those failures as API bugs.
- Do not commit changes unless explicitly requested.

## Runbook and Cautions

- Run a k6 scenario with:

  ```powershell
  docker run --rm --network commerce-observability_default `
    -e BASE_URL=http://web:8080 -e SCENARIO=<scenario> -e DURATION=<duration> -e K6_NO_COLOR=true `
    -v "D:\YogeshWork_new01\OpenCode\TestLogs\tests\k6:/scripts:ro" `
    grafana/k6:1.8.3 run /scripts/checkout.js
  ```

- Scenarios: `clean`, `slow-order`, `slow-product`, `order-error`, `product-error`.
- Alert behavior matrix:
  - Clean: all rules normal/inactive.
  - `slow-order`: `commerce-api-p95-high` fires (`gateway`/`orders`); `commerce-order-duration-p95` stays normal.
  - `slow-product`: `commerce-api-p95-high` and `commerce-order-duration-p95` fire.
  - `order-error`: `commerce-api-5xx-ratio` and `commerce-noisy-any-5xx` fire (`gateway`/`orders`); `commerce-dependency-failures` stays normal.
  - `product-error`: `commerce-api-5xx-ratio` fires for `gateway`/`orders`/`products`; `commerce-dependency-failures` fires.
- Alert timing caveats:
  - OTel default metric export interval is 60s; allow time for samples before evaluating dashboards/alerts.
  - Tuned rules use 2-minute `for` holds; poll alert state after load ends instead of checking immediately.
  - `commerce-api-5xx-ratio` has a rate guard; isolated error requests (e.g. one `order-error`) should fire only the noisy rule, not tuned rules.
- Do not kill the user's interactive Chrome window titled `Stockroom`; it can add small manual traffic/5xx noise. Account for it or reset volumes before controlled alert assertions.
- Host port `8080` is occupied by an unrelated service and returns HTTP 403; use `http://localhost:8081` for the storefront.
- Reset clean state after fault tests: `docker compose down -v` then `docker compose up -d`; verify readiness and zero active alerts.
