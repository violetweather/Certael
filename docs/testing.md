# Verification guide

Run `./scripts/verify-local.sh` for the complete local Rust/.NET suite. When
Docker is available it also creates disposable PostgreSQL 17 and Redis 8
instances, runs the real persistence/RLS/concurrency tests, and removes them.

## Fast local checks

```bash
cargo fmt --all --check
cargo clippy --workspace --all-targets -- -D warnings
cargo test --workspace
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

## Protocol load harness

```bash
cargo run --release -p certael-load -- --sessions 100000 --actions-per-session 10
```

This measures local canonical encode/decode/sign/verify throughput only. It does
not satisfy the distributed 100,000-player acceptance gate. Production evidence
must also include PostgreSQL, Redis, API replicas, network latency, failover,
30-minute sustained load, a 2x burst, and a 24-hour soak with published topology.

Latest local result (not a production acceptance result): on 2026-07-13 an Apple
M4 with 16 GiB RAM processed ten signed/verified actions for each of 100,000
generated sessions: 1,000,000 actions in 33.212864 seconds (30,108.82 actions per
second). The machine-readable observation is in
`benchmarks/local-protocol-2026-07-13.json`. This run had no network, API replicas,
PostgreSQL, Redis, game callbacks, sustained window, burst, failover, or soak, so
the distributed production gate remains **not verified**.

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
