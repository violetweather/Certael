# Observability

During the [0.5.0-alpha.1 upgrade](../../docs/platform-upgrade.md), track API readiness, event backlog, worker restarts and ClickHouse projection lag separately. Confirm a test transaction reaches the projection.

Certael services push OpenTelemetry (OTLP) metrics, traces, and logs when
`OTEL_EXPORTER_OTLP_ENDPOINT` is set. Nothing is exported without it.

| Service | Meters |
|---|---|
| API | `Certael.Server` (sessions, compatibility), ASP.NET Core, .NET runtime |
| Event worker | `Certael.EventWorker` (outbox), `Certael.EventWorker.Notifications`, .NET runtime |
| Analytics worker | `Certael.AnalyticsWorker` (findings, case escalations), .NET runtime |
| Your game server | `Certael.Server` (`certael.actions`, `certael.action.duration`) when it enables OTLP |

## Files

| File | Use |
|---|---|
| [`otel-collector.yaml`](otel-collector.yaml) | Collector that receives OTLP and exposes Prometheus metrics on `:8889`. |
| [`../helm/certael/files/prometheus/certael-alerts.rules.yaml`](../helm/certael/files/prometheus/certael-alerts.rules.yaml) | Alert rules. Load as a Prometheus rules file, or set `observability.prometheusRule.enabled=true` in the Helm chart. |
| [`../helm/certael/files/grafana/certael-overview.json`](../helm/certael/files/grafana/certael-overview.json) | Grafana dashboard. Import it, or set `observability.grafanaDashboards.enabled=true` for the dashboard sidecar. |

## Quick start

1. Run the collector:

   ```bash
   docker run --rm -p 4317:4317 -p 8889:8889 \
     -v "$PWD/deploy/observability/otel-collector.yaml:/etc/otelcol-contrib/config.yaml:ro" \
     otel/opentelemetry-collector-contrib:0.128.0
   ```

2. Set `OTEL_EXPORTER_OTLP_ENDPOINT=http://<collector>:4317` on the API and
   both workers (`otel.endpoint` in the Helm chart).
3. Scrape `<collector>:8889` from Prometheus. The `job` label equals the service
   name (`certael-api`, `certael-event-worker`, `certael-analytics-worker`).
4. Load the alert rules and import the dashboard.

## Label rules

- Labels carry tenant, game, environment, build, action type, outcome, and public
  reason. They never carry player identifiers. The collector drops
  `certael.player*` attributes as a second line of defense.
- Tenant and game labels are bounded by your registry. Build labels grow with
  every release; drop old builds in Prometheus relabeling if cardinality matters.

## Alerts at a glance

| Alert | Meaning |
|---|---|
| `CertaelApiDown` | No API request metrics for 10 minutes. |
| `CertaelApiServerErrors` | More than 2% of API requests return 5xx. |
| `CertaelTicketRedemptionFailures` | More than 20% of redemptions fail (replay, skew, or key rotation). |
| `CertaelActionsIndeterminate` | Actions fail closed; check PostgreSQL and Redis. |
| `CertaelActionRejectionSpike` | Rejections are 3x yesterday's baseline (possible new exploit). |
| `CertaelEventsDeadLettered` | Outbox events exhausted their retries. |
| `CertaelNotificationsFailing` | A webhook or email endpoint failed permanently. |
| `CertaelCaseEscalationSpike` | Analytics opened 5x more cases than yesterday. |
