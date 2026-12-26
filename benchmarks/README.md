# Certael benchmark evidence

These results predate 1.0.0. They cannot establish throughput or player capacity for the new release.

Benchmark files are immutable observations with the command, hardware, result,
and explicit exclusions. A local protocol run is useful for regression detection
but does not satisfy the production load gate by itself.

The 2026-07-13 Apple M4 run created 100,000 independent sessions and performed
1,000,000 canonical action sign/verify cycles at 30,108.82 actions per second.
It exceeded the protocol-throughput target locally. It did not exercise the API,
Redis, PostgreSQL, authoritative game callbacks, replicas, failover, or a 24-hour
soak; those remain separate acceptance evidence.

## Earlier platform measurement on Linux, 2026-12-14 UTC

This sandbox exposed four AMD EPYC logical processors. The [protocol
trial](local-protocol-2026-12-14.json) ran 1,000,000 sign/verify cycles across
100,000 synthetic sessions in 41.40 seconds. The result of 24,155 actions
per second was below the 25,000 target. The [Redis trial](local-redis-2026-12-14.json)
kept 100,000 session keys on one node and accepted three rounds of 100,000
admissions at 79,991, 80,417 and 87,498 per second. It supplied synthetic
digests and batched 256 requests at a time.

Run these commands at the Core root with Rust, Node 24, Corepack and Docker.

```bash
cargo run --release --locked -p certael-load -- --sessions 100000 --actions-per-session 10
(cd server-sdk/typescript && corepack pnpm install --frozen-lockfile && corepack pnpm run build)
npm ci --ignore-scripts --prefix tools/admission-load
node tools/admission-load/run.mjs 100000 3 256
```

These independent measurements cannot be added together. Neither measures
concurrent players, full-stack throughput, failover or a 24-hour soak.

## 0.5.0-alpha.1 on Linux, 2026-12-14 UTC

A fresh [default trial](integrity-default.json) reached 23,144 actions/s
in Boat on the four logical CPU host. The [prepared trial](integrity-prepared.json)
reached 26,958 actions/s. Each used one loop over 100,000 synthetic sessions,
ten actions each and 246,888,900 encoded bytes. Run the command above
with `--prepared-session` for the second mode. It prepares the Ed25519
verification key once per session and uses the runtime's canonical verifier
for every action, including the binding, protocol and digest. The original
mode parses a key per action with the load tool's proof checker. These are
two distinct code paths with one timing each. The prepared number does
not measure the complete Rust SDK handler, the Agent or a production fleet.
