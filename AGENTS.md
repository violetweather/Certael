# Working on Certael Core

## Upgrade from the published 0.5.0-alpha.1 builds

Use [the direct runbook](docs/platform-upgrade.md). Core `0.5.0-alpha.1`
moves to `1.0.0`. For desktop protection the companion moves from
Agent `0.5.0-alpha.1` to `1.0.0`. Skip desktop steps for Web and mobile.

- Read the actual installation inventory, project name and migration journal.
  Existing deployments keep their credentials and volumes. Never run the
  fresh setup commands to upgrade. If 028 and the target are already present,
  verify the deployment instead of reinstalling.
- For the 1.0.0 Linux and macOS Setup downloads, [unpack each archive layer into a separate folder](docs/suite-installer.md#extract-the-100-installer). Use the Windows ZIP directly.
- For a Setup-managed root inspect the inventory and use
  [suite update](docs/suite-installer.md#update-from-core-050-alpha1).
  For source deployments use the reviewed target revision. Stop if the
  required tag, package, signature or backup is missing. Never relabel assets.
- Confirm the existing schema ends at 028 before and after rollout.
  No Core migration is added. Keep coordinator 003 separate. Confirm the API, both
  workers, a fresh game session and any required Agent launch before rollout.
- Keep existing key formats during rollout. Follow [client integrity](docs/client-integrity.md)
  for optional features. On failure use [rollback](docs/platform-upgrade.md#roll-back)
  and record the restored versions and remaining checks.

## Source and deployment checklist

1. Record `git status --short --branch` and `git rev-parse HEAD` in each checkout.
   Read the Unreleased changelog and check the operator's current versions.
   When using Boat, work inside the sandbox and save the handoff before stopping it.
2. Confirm .NET 10, Rust 1.97, the platform C toolchain and Compose v2.
   Build `cargo build --release --locked -p certael-c-api` before
   `dotnet test tests/Certael.Server.Tests -c Release`. The C library must
   match the .NET runtime, including musl versus glibc. Use a dedicated
   disposable database for tests. The integration suite resets its fixtures.
3. For upgrades, verify backup restoration, pause admissions, drain old
   TypeScript sessions, coordinate all writers, and verify the API journal
   remains at 028. Configure tenant bindings and control migration 003 if
   multi-region is enabled. Never mix control and game databases.
4. Follow [engine support](docs/engine-support.md) for native libraries and
   [SDK packaging](docs/server-sdks.md) for server integrations. Install
   whole packages. Preserve game-owned configuration. Reissue the build
   manifest for the exported game. Refresh compatibility policy dates and
   revision using the actual release inventory.
5. Verify readiness and a real server-owned transaction before reopening
   traffic. For rollback, follow the runbook. Record failures and skipped
   targets, do not infer a native platform pass from a cross-compile.

## Development and release checks

- Read [the release limitations](RELEASE-1.0.0.md). Keep enforced native
  signatures and update trust intact. Use a compliant version if required.
  Never treat a version number as evidence of a platform or security audit.

- For 1.0.0 builds use [the readiness guide](docs/readiness.md).
  Run the source CLI's doctor, the [two-player trial](samples/arena/README.md)
  and the disposable failover drill after admission or persistence changes.
  Keep local trust fixtures isolated. Preserve public version and Agent pins
  until a reviewed release changes them.
- Run rule comparisons on de-identified events. Limit summaries to the
  operator's tenant and environment. Keep approval and promotion separate.

- Run [the verification guide](docs/testing.md) and the relevant browser,
  engine and database tests. Use an ML-DSA capable runtime for hybrid tests.
  Protect credentials and keep private keys outside source and logs.
- Keep [gameplay decisions](docs/gameplay-checks.md) in the authoritative
  transaction. Client observations alone cannot justify a punishment.
- When changing protocols, update canonical vectors and every consumer in
  the same compatibility plan. Keep version pins, changelogs and guides aligned.
- Verify the Agent probe source pin against a reachable reviewed commit
  before tagging Core. Compare `compatibility/core-agent-v1.json`,
  `.github/workflows/release.yml` and the packaged AGENT_SOURCE_COMMIT.
  Publish the Agent commit before selecting it for remote checkout.
- Keep release actions distinct from local tests. Use the actual
  release assets when updating public links. Record hashes, trial results,
  untested platforms and operator actions in the handoff.
