# Production deployment

Rehearse [Core 0.4.0-alpha.4 to 0.5.0-alpha.1](platform-upgrade.md) on restored data. The chart version is `0.5.0-alpha.2` and the app version is `v0.5.0-alpha.1`. Check API migrations 026, 027 and 028 and separate control migration 003. Supply coordinator certificate bindings when enabled. This release has outstanding [acceptance checks](acceptance-status.md).

This guide replaces the development Compose file with a production layout. It
uses the Helm chart in [`deploy/helm/certael`](../deploy/helm/certael) and,
optionally, the Terraform modules in [`deploy/terraform`](../deploy/terraform).
Read [Production operations](operations.md) and the
[Security model](security-model.md) first.

## Topology

```text
Game servers ──mTLS + cert-bound OAuth──▶ L4 load balancer ──▶ certael-api (3+ pods, Kestrel mTLS)
Operators ──OIDC──▶ ingress (TLS) ──▶ certael-console (BFF) ──mTLS + token exchange──▶ certael-api

certael-api ───────────────▶ PostgreSQL 17 (HA, PITR)   ◀── event worker, analytics worker
certael-api ───────────────▶ Redis 7 (TLS, failover)     ◀── analytics worker
event worker ──────────────▶ NATS JetStream (3 nodes)   ──▶ analytics worker ──▶ ClickHouse
every service ─────────────▶ OTLP collector ──▶ Prometheus / Grafana / your log backend
event worker ──────────────▶ webhooks and SMTP (case notifications)
```

## Requirements

| Component | Requirement |
|---|---|
| Kubernetes | 1.29 or newer, NetworkPolicy support, restricted Pod Security |
| PostgreSQL | 17, Multi-AZ or equivalent HA, point-in-time recovery, TLS enforced |
| Redis | 7, automatic failover, TLS, authentication |
| NATS | JetStream with three nodes and persistent storage |
| ClickHouse | Managed service or operator; rebuildable from PostgreSQL and JetStream |
| Identity provider | OIDC for operators; OAuth 2.0 token exchange (RFC 8693) and certificate-bound access tokens (RFC 8705 `cnf.x5t#S256`) for workloads |
| PKI | A private CA that issues game-server and console client certificates |

## 1. Create the data services

With AWS, `deploy/terraform/modules/aws-data` creates RDS PostgreSQL, ElastiCache
Redis, a KMS key, and an encrypted backup bucket. On other clouds, create the
equivalents with the same properties: encryption at rest, TLS in transit, private
networking, automated backups, and deletion protection.

## 2. Create the runtime database role

Certael applies its migrations at API startup and relies on forced row-level
security. Run it as a dedicated role that owns its tables but can never bypass
row-level security:

```sql
CREATE ROLE certael_app LOGIN PASSWORD :'password' NOSUPERUSER NOBYPASSRLS NOCREATEROLE NOCREATEDB;
GRANT CONNECT, CREATE, TEMPORARY ON DATABASE certael TO certael_app;
GRANT USAGE, CREATE ON SCHEMA public TO certael_app;
```

Put that role's connection string in the `certael-connection-strings` Secret.
Never use a superuser or a `BYPASSRLS` role for Certael workloads.

## 3. Create the secrets

Create these from your secret manager. The chart only references them by name.

| Secret | Keys | Used by |
|---|---|---|
| `certael-connection-strings` | `postgres`, `redis` | API, workers |
| `certael-api-tls` | `tls.crt`, `tls.key` (kubernetes.io/tls) | API Kestrel. Cover the public name and `certael-api.<namespace>.svc`. |
| `certael-api-keys` | `ticket-signing.pem`, `agent-ed25519.key`, `rules-public.pem`, `compatibility.pb`, `compatibility-trust-store.json` | API |
| `certael-trust` | One or more `*.crt` | Every workload. Your client-certificate root and database CA. |
| `certael-console` | `oidc-client-secret`, `exchange-client-secret`, `workload.pfx`, optional `workload-password` | Console |
| `certael-notifications` | Webhook URL files, HMAC secrets, SMTP credentials | Event worker |
| `certael-clickhouse` | `username`, `password` | Analytics worker |
| `certael-backup` | `postgres-url` | Backup CronJob (filesystem mode) |

For the production values also supply the configured `ticket-signing-mldsa.pem`
and `rules-public-mldsa.pem` files. Check the [hybrid key guide](post-quantum.md).

### Optional source deployment

Use the [Vault overlay](../deploy/production/values-vault.example.yaml) after
the production values only with a reviewed source build that includes the
[Transit provider](readiness.md#use-vault-transit-for-ticket-signing). The
published alpha image lacks this provider. The overlay selects a separate
Secret. Preserve the rule, Agent and compatibility files. Replace the old
ticket key files with the pinned public ECDSA key, local ML-DSA seed and
a short-lived token file refreshed by your secret manager. Verify the Vault
CA, egress and workload access before switching traffic.

Set `global.imageDigests` to a map from each Certael image name, such as
`certael-api`, to its independently verified `sha256:` digest. A configured
digest takes precedence over the tag. Inspect every rendered workload,
including unlisted images that retain the default tag. Keep the previous
reviewed digest and trust configuration for planned rollback.

## 4. Configure the identity provider

Issue one workload identity per game, environment, and workload. Tokens carry
`tenant_id`, `environment_id`, the `certael-api` audience, and only the scopes the
workload needs.

| Workload | Scopes |
|---|---|
| Authoritative game server | `sessions:issue`, `sessions:renew`, `sessions:revoke`, `agents:*` as needed, `player-reports:submit` |
| Console (read, delegated) | `evidence:read`, `cases:read`, `overview:read`, `economy:read`, `agent-policies:read`, `agent-builds:read`, `configurations:read`, `sessions:read`, `audit:read`, `notifications:read`, `player-reports:read`, `tenancy:read`, `compatibility:read` |
| Console (write, delegated, opt-in) | `cases:write`, `cases:act`, `player-reports:triage`, `configurations:approve/promote/retire/rollback`, `agent-policies:approve/promote/retire`, `agent-builds:revoke`, `sessions:revoke:operator`, `privacy:export`, `privacy:delete`, `tenancy:write` |
| Release automation | `configurations:write`, `agent-builds:register`, `agent-policies:create` |
| Platform operator | `platform:tenants` with `tenant_id` equal to `Tenancy:PlatformTenantId` |
| Emergency operator | `sessions:revoke:bulk` |

## 5. Install

```bash
helm upgrade --install certael deploy/helm/certael \
  --namespace certael --create-namespace \
  -f deploy/production/values-production.yaml
kubectl -n certael rollout status deployment/certael-api
```

Or use Terraform: `deploy/terraform/examples/aws-eks`.

The API Service is `type: LoadBalancer` with `externalTrafficPolicy: Local`
because Kestrel terminates mTLS itself. Do not put a TLS-terminating ingress in
front of the API. The console sits behind a normal TLS ingress.

## 6. Register tenants, games, and environments

1. A platform operator registers the tenant: `PUT /v1/platform/tenants/{tenantId}`.
2. A tenant operator registers games, environments, and bindings in the console
   (**Versions, tenancy, and notifications → Games and environments**) or with
   `PUT /v1/admin/tenancy/...`.
3. Set `Tenancy:EnforceRegistry=true`. Ticket issuance now refuses any game and
   environment pair that is not registered and enabled.

## 7. Observe

Set `otel.endpoint`, run the collector in
[`deploy/observability`](../deploy/observability), and enable the PrometheusRule
and Grafana dashboard in the chart.

## 8. Back up and rehearse restore

Enable `backup` in the chart and schedule
`scripts/backup/certael-verify-backup.sh`. See
[Backup and restore](backup-and-restore.md).

## Readiness checklist

- [ ] Runtime database role is `NOBYPASSRLS` and not a superuser
- [ ] API reachable only through the L4 load balancer and allowed source ranges
- [ ] Client certificates chain to `certael-trust`; tokens are certificate bound
- [ ] Signing keys live in a KMS/HSM or an access-controlled Secret, never in Terraform state
- [ ] `Tenancy:EnforceRegistry` is on and every production game is registered
- [ ] OpenAPI is disabled (`OpenApi:Enabled=false`) or reachable only internally
- [ ] Alerts route to an on-call rotation; the dashboard shows live data
- [ ] A backup restore has been verified in the last 30 days
- [ ] Rate limits are sized for peak traffic (`RateLimiting:*`)
- [ ] Console write scopes are granted only to the operators who need them
