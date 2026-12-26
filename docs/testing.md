# Verification guide

Start with the [install and rollback checks](platform-upgrade.md). Record the exact revision, runtime, database versions and skipped cases. Use the [gameplay checklist](gameplay-checks.md) for game-owned behavior.

For source changes also run the [two-player Relay checks](../samples/arena/README.md)
and [disposable promotion drill](readiness.md#rehearse-failover).

Run `./scripts/verify-local.sh` for the complete local Rust, .NET, TypeScript SDK,
and console suite. Set `CERTAEL_VERIFY_BROWSER=1` to add the console browser tests. When
Docker is available it also creates disposable PostgreSQL 17 and Redis 8
instances, runs the real persistence/RLS/concurrency tests, and removes them.

## Direct upgrade rehearsal

Use the [upgrade steps](platform-upgrade.md) against a restored
0.4.0-alpha.4 database. Confirm 025 before starting Core 0.5.0-alpha.1.
Check one known test record before and after migration. Restart the API and
workers. Verify the same record, no duplicate journal entries and 028 as
the newest migration. For protected desktop play, upgrade the original
0.4.0-alpha.1 Agent prefix and verify rollback to that exact version.

## Client trial evidence

For each supported build and mode, follow the [integrity guide](client-integrity.md).
Record the device, OS, game build, adapter, Agent and server revisions alongside
the rollout policy. Verify voluntary repair and a rollback with the game closed.
Use the case timeline to review the timestamps and outcomes. Never collect
raw challenges, player screen captures or private keys for these checks.

| Measurement | Required evidence |
|---|---|
| Normal play | Independent participant and session counts, played hours, unexplained denials, appeals, reversals and unknown signals by platform |
| Compatibility | Screen readers, remapping, overlays, streaming and Wine/Proton tested explicitly with representative players |
| Performance | Compare matched runs with and without the Agent, including p95 and p99 frame times, CPU, disk traffic and time to a completed inventory |
| Recovery | Count incomplete and successful repairs, verified new sessions, reinstalls and rollbacks |
| Mobile | Physical devices, signed app versions, development versus production environments, challenge and counter persistence and provider outage handling |

Define acceptable rates before collecting observations. Report counts and
confidence intervals with the rate. A zero observed count from a small test
group is insufficient evidence. Keep review-only policy until the operator
signs off on the measured tradeoffs.

## Fast local checks

```bash
cargo fmt --all --check
cargo clippy --workspace --all-targets -- -D warnings
cargo test --workspace
cargo build --locked --release -p certael-c-api
dotnet test Certael.slnx --warnaserror
```

Build the release native library and C ABI smoke test on the host platform before
changing engine adapters. The nightly workflow fuzzes the strict action-envelope
decoder. Deterministic .NET malformed-input corpora exercise both action and
ticket decoders and fail if an unexpected exception type escapes. Corpus files
that reproduce a bug must be retained as permanent regression tests.

## Godot desktop smoke

Install Rust via rustup, Python 3, SCons 4.10.1 and the host C++ toolchain.
Use a standard [Godot stable editor](https://godotengine.org/download/archive/).
From the Core root on Windows x86-64 with MSVC, run

```powershell
.\scripts\build.ps1 godot -Configuration Release
python scripts/smoke-godot.py C:\Godot\Godot_v4.8-stable_win64_console.exe --version 4.8
```

On Linux x86-64, run

```bash
./scripts/build.sh godot
python3 scripts/smoke-godot.py ~/Godot_v4.8-stable_linux.x86_64 --version 4.8
```

For the 0.5.0-alpha.1 upgrade, check the packaged `addons/certael` for the
probe matching the approved Agent source revision. A source build of the extension alone does not copy that
probe. If the desktop companion is required, build the matching Agent release
workspace and place `libcertael_agent_probe.so` in `addons/certael/bin/`.
Use the actual probe source revision when preparing package metadata.

Repeat the smoke command with the 4.7 editor and `--version 4.7` against the
same build. CI checks these two stable releases on both hosts. The runner
imports a fresh copy of [the sample](../samples/godot/), loads the editor
plugin and runs the autoload against the native runtime. It checks the exact
stable version, exit status, error output and the sample's success marker.
The import uses `--frame-delay 1000` to allow documentation generation to
finish before shutdown. An immediate first headless import can crash on
Windows ([Godot issue 111048](https://github.com/godotengine/godot/issues/111048)).

For a local packaging check, install matching standard export templates and
append `--export`. This runs both debug and release players from separate
output directories. A source build without the optional Agent probe emits
an export warning. The sample uses offline data and makes no Agent or server calls.

For Godot 4.8, add `--web` to run the Web export on a loopback server in
Chromium. Install the matching export templates and run
`corepack pnpm install --frozen-lockfile` and
`corepack pnpm exec playwright install chromium` in `console/` first.
The Linux job runs both `--web` and `--export`.

Run `scripts/backup/smoke.sh` to test migrations, backup, restore and scratch
database cleanup in a disposable PostgreSQL container. No host database is used.

## Protocol load harness

```bash
cargo run --release -p certael-load -- --sessions 100000 --actions-per-session 10
```

This measures local canonical encode/decode/sign/verify throughput only. It does
not satisfy the distributed 100,000-player acceptance gate. Production evidence
must also include PostgreSQL, Redis, API replicas, network latency, failover,
30-minute sustained load, a 2x burst, and a 24-hour soak with published topology.

For 0.5.0-alpha.1, run the same dimensions with and without
`--prepared-session`. The [Linux observations](../benchmarks/README.md) were
23,144 actions/s on the default path and 26,958 with a prepared verification
key. Preserve both timings. The default path remains below the local goal.
These runs measure one process on a synthetic workload.

For historical comparison, on 2026-07-13 an Apple
M4 with 16 GiB RAM processed ten signed/verified actions for each of 100,000
generated sessions: 1,000,000 actions in 33.212864 seconds (30,108.82 actions per
second). The machine-readable observation is in
`benchmarks/local-protocol-2026-07-13.json`. This run had no network, API replicas,
PostgreSQL, Redis, game callbacks, sustained window, burst, failover, or soak, so
the distributed production gate remains **not verified**.

## .NET server codec benchmark

```bash
dotnet run -c Release --project tools/Certael.CodecBench
```

This measures one thread of the .NET server path for one action: strict decode,
session binding digest, Ed25519 proof verification, and the action digest. It
prints time and allocated bytes per action. Ed25519 verification takes most of
the time, so codec changes show up mainly in the allocation figure. The latest
observation is in `benchmarks/local-dotnet-codec-2026-11-14.json`. Like the load
harness, it does not exercise the API, Redis, PostgreSQL, or game callbacks.

## Continuous integration

`.github/workflows/ci.yml` runs on pull requests, on pushes to `main`, and in the
merge queue. The `changes` job reads the changed paths and turns job groups on:

| Group | Paths | Jobs |
| --- | --- | --- |
| native | Rust, .NET, engine adapters, protocol files, and any path not listed below | `format`, `build-test`, `godot-windows-msvc`, `godot-linux`, `protocol-conformance`, `persistence-integration`, `sbom` |
| web | `console/`, `server-sdk/typescript/`, `engines/web/` | `typescript-sdk`, `console` |
| sdks | `server-sdk/go/`, `server-sdk/java/`, `server-sdk/python/`, `server-sdk/rust/`, core runtime, workspace manifests, SDK packaging, `protocol/` | `server-sdks` |
| deploy | `deploy/`, `scripts/backup/`, Dockerfiles | `deploy-validate` |

Changes to the TypeScript SDK or WebCrypto runtime also run the native
build. Its Linux job executes `node scripts/smoke-sdk-chain.mjs` with the
compiled TypeScript package, Node addon and an isolated Redis container.

Documentation-only changes turn no group on. A change to a workflow file turns
every group on. Pushes to `main` always run every job. The `ci` job passes when
every job that ran passed, so branch protection needs only that one check.

Rust build output, NuGet packages, and package manager downloads are cached.
Only `main` writes the Rust cache, and pull requests read it. The release
workflow uses no cache, so release artifacts never contain cached build output.

## Persistence integration

Set `CERTAEL_TEST_POSTGRES` and `CERTAEL_TEST_REDIS`, then run tests with
`Category=Integration`. Use disposable infrastructure. Tests must cover multiple
API replicas, ticket single-use, tenant RLS, action idempotency, rollback, and
outbox delivery.

On 2026-07-12, the three current integration tests passed locally against
disposable PostgreSQL 17 and Redis 8 containers. The RLS test switches to a
`NOSUPERUSER NOBYPASSRLS` role and verifies both hidden cross-tenant reads and a
denied cross-tenant write. This is useful implementation evidence, but it is not
a substitute for protected CI, failover, or multi-replica testing.

## Engine conformance

Each certified engine build must bootstrap a session, match the shared protocol
vector, send a valid action, reject a tampered action, expire/revoke a session,
package a player build, and fail clearly when its real native library is absent.
