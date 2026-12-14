# Terraform

For Core 0.5.0-alpha.1 retain existing state, database identities and volumes. Before applying a plan, follow the [deployment guide](../../docs/production-deployment.md) and rehearse the [database upgrade](../../docs/platform-upgrade.md) in staging. Review any proposed data-store replacement before proceeding.

| Module | Creates |
|---|---|
| [`modules/certael-helm`](modules/certael-helm) | Namespace (restricted Pod Security), connection-string Secret, optional trust bundle, optional NATS JetStream cluster, and the Certael Helm release. Cloud neutral. |
| [`modules/aws-data`](modules/aws-data) | KMS key, Multi-AZ RDS PostgreSQL 17 (forced TLS, PITR, deletion protection), Multi-AZ ElastiCache Redis (TLS, auth token), and an encrypted, versioned S3 backup bucket. |
| [`examples/aws-eks`](examples/aws-eks) | Wires both modules onto an existing EKS cluster with an NLB for the mTLS API. |

## What stays outside Terraform

- **Signing keys and TLS material.** Create `certael-api-tls`, `certael-api-keys`,
  `certael-console`, and `certael-notifications` from your secret manager (for
  example External Secrets Operator). Terraform state must never hold private keys.
- **ClickHouse.** Use a managed ClickHouse service or the Altinity operator, then
  pass `clickhouse_url`.
- **The runtime database role.** The `aws-data` module outputs an admin connection
  string so the first deployment can run migrations. Afterward, create a
  least-privilege role without `BYPASSRLS` and switch the Secret to it. See
  [Production deployment](../../docs/production-deployment.md).

## State

Terraform state contains the generated database and Redis passwords. Use an
encrypted remote backend with locking (for example S3 with a KMS key and
DynamoDB or S3 native locking) and restrict who can read it.
