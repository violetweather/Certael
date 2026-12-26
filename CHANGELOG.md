# Changelog

All notable changes to Certael Core are documented here. Certael follows semantic versioning for public contracts; prerelease APIs may evolve only through explicit versioned contracts and feature flags.

## [Unreleased]

- Preserve platform Setup archives during final packaging and check for the executable at the root of each download. The [1.0.0 extraction guide](docs/suite-installer.md#extract-the-100-installer) covers the published Linux and macOS archives.

## [1.0.0] - 2026-12-26

[Upgrade from 0.5.0-alpha.1](docs/platform-upgrade.md) with no new automatic
database migrations. Read [deployment limitations](RELEASE-1.0.0.md) first.
Core and Agent keep their v1 protocols. The optional reward ledger uses
game-owned tables.

### Added

- [Relay](samples/arena/README.md), a two-player authoritative sample with Godot, Unity and Unreal clients, plus a protected Godot launch trial.
- [Development tools](docs/readiness.md) for local diagnostics, aggregate rule comparisons in the CLI and console, and a PostgreSQL and Redis promotion drill.
- Optional, version-pinned Vault Transit ticket signing with public-key verification and hybrid ticket support.
- Server-owned hit history with bounded rewind and historical collision checks. An optional game database ledger settles a single reward across concurrent sessions.

### Fixed

- PostgreSQL can record a rejected action without waiting for its own reservation or consuming a second pooled connection. Tentative changes roll back while the decision persists.
- Movement checks reject non-finite values. Action results and events must refer to the same action.
- Updated YamlDotNet to 18.1.2 for the SDK and installer.
- Updated Wasmtime to 36.0.25, rustix to 1.1.7 and pin-project-lite to 0.2.19.
- The Helm chart honors per-image SHA-256 pins and includes an optional Vault configuration overlay for source builds.

## [0.5.0-alpha.1] - 2026-12-14

### Upgrade to 0.5.0-alpha.1

Move directly from Core 0.4.0-alpha.4 and optional Agent 0.4.0-alpha.1.
The API advances schema 025 through 028. Keep existing credentials,
drain session writers and follow the [upgrade runbook](docs/platform-upgrade.md).

- Fixed concurrent backup verification, preserved database connection options and added a separate coordinator restore check. Restore refuses targets containing user tables.
- Added [client integrity](docs/client-integrity.md), Agent content health migration 028, hybrid Agent grants, optional TUF target signing, Godot pack profiles and case timeline playback.
- Added Android environment policy options and an Apple verifier with a sample PostgreSQL challenge and counter store. Mobile deployment requires device validation.
- Added an optional Rust prepared session verifier with [local measurements](benchmarks/README.md).

- Added a server-managed Godot visibility helper and a two-client replication
  test. Added ability, purchase and reward guards, movement path checks and
  a Google Play Integrity standard-request adapter for .NET.
- Updated behavior and relationship analysis for idle samples and repeated
  results. Quoted rule values keep their types. WASM tables have a size limit.
- Scoped coordinator data and certificate bindings to each tenant. Added
  control migration 003. Tightened tenant checks for profiles and alerts,
  ticket expiry checks, version withdrawals and console navigation.
- Added opt-in hybrid v2 suite signatures and private key file protections.
  Upgrade readers before changing trust stores.
- Compose now requires CERTAEL_CLICKHOUSE_PASSWORD. Development services
  bind published ports to loopback. Migrate saved settings before restarting.
- Drain existing TypeScript sessions before the atomic digest-chain upgrade.
  The API database needs migrations 026, 027 and 028. See the runbook for rollback.

### Added

- Standalone `certael-server-sdks-<tag>.tar.gz` release asset with a Java JAR, Python wheel, Go module and Rust workspace. CI runs the SDKs from a clean staging directory.
- Real Godot 4.8 Web export in Chromium plus Linux debug and release exports. Reading the web session public key repeatedly keeps the same signing key.
- Automated backup and restore trial on the migrated PostgreSQL schema, Alpine hybrid signature checks, and regression tests for optional global request limits.
- Operator console views for an overview dashboard, player reports, economy and relationship findings with a relationship graph, rule packs and protection profiles (approve, promote, retire, roll back), Agent policies and builds, session search and single-session revocation, a filterable audit log, privacy export and deletion, version status, tenancy, and notification deliveries. Webhook links open a case directly with `?case=`.
- Read APIs behind those views: `/v1/overview`, `/v1/economy/findings`, `/v1/relationships/findings`, `/v1/relationships/graph`, `/v1/admin/agent-policies`, `/v1/admin/agent-builds`, `/v1/admin/configurations`, `/v1/admin/sessions`, `/v1/admin/sessions/{id}/revoke`, `/v1/audit/page`, and `/v1/notifications/deliveries`, each with its own scope.
- Case notifications from the event worker to Discord, Slack, HMAC-signed webhooks, and email, with a durable delivery outbox, exponential retry, and metrics.
- Player reports relayed by game servers (`POST /v1/player-reports`), de-duplicated per reporter and match, with pseudonymous reporter digests, automatic manual-review escalation at a distinct-reporter threshold, console triage, retention, and privacy deletion.
- Tenant, game, and environment registry with optimistic versions, audit events, platform-tenant administration, and optional ticket-issuance enforcement (`Tenancy:EnforceRegistry`).
- Optional per-tenant and per-identity token-bucket rate limits on every authenticated request (`RateLimiting:TenantPermitsPerMinute`, `RateLimiting:IdentityPermitsPerMinute`). Both are off (`0`) by default, so an upgrade adds no new limit. A tenant bucket counts all game servers in the tenant together: size it for peak traffic before you turn it on. Buckets are kept per API replica, not shared across replicas.
- OpenAPI document at `/openapi/v1.json` (on in Development, opt-in elsewhere) and `scripts/export-openapi.sh`.
- Helm chart (`deploy/helm/certael`), Terraform modules for the Helm release and AWS data services, a production values example, and a production deployment guide.
- Prometheus alert rules, a Grafana dashboard, and an OpenTelemetry Collector configuration; the event and analytics workers now export metrics.
- PostgreSQL backup, restore, and restore-verification scripts, plus a Helm backup CronJob to a volume or S3.
- Server SDKs for Rust (`certael-server`, built on `certael-core`), Go, Java 21, and Python, with a shared cross-language protocol vector in `protocol/vectors/`.
- Xbox, PlayStation, and Nintendo identity packages and a dependency-free JWS validator with a JWKS key source.
- Netcode helpers for Mirror, Fish-Net, and Netcode for GameObjects, Unity server-side native verification, and an Unreal replication component.
- Android and iOS builds of the native runtime for Godot, Unity, and Unreal, with the Agent probe stubbed on mobile.
- A WebCrypto web runtime for Godot Web and Unity WebGL exports, with portable `_async` Godot calls.

### Changed

- The console shows the Certael seal (a gradient C with a check inside) in the navigation rail and as its browser tab icon, instead of the letter C.
- The API serializes enums as names (for example `"InReview"`), matching what the console already expected. Integer input is still accepted.
- The console delegates the new read scopes by default; mutating administration scopes stay opt-in.
- Console replicas can share a Data Protection key ring through `DataProtection:KeyDirectory`.
- The console uses Geist and Geist Mono (replacing IBM Plex) and the public website's neutral graphite tokens; the cyan interaction accent and status colors are unchanged.
- Console tables no longer split words: short values stay on one line, wide tables scroll in place, time windows show the date once, and evidence timestamps use a compact UTC form with the full time on hover.
- The operator console is rebuilt on BoardUI components (Tailwind CSS v4 and React Aria) with one token set. It adds a light theme that follows the system setting and remembers a manual choice, skeleton loading, and empty and error states on every view. `console/THIRD_PARTY_NOTICES.md` lists the MIT-licensed BoardUI source.
- The console loads views, case tabs, and dialogs on demand. Initial JavaScript is 65 kB gzip instead of 132 kB. Opening the overview needs about 147 kB gzip in total, which is about 11% more than the old single bundle.
- The console no longer refetches when the window regains focus, waits 300 ms after typing before it searches the queue, applies the other queue filters when the operator selects Apply, and polls notification deliveries every 60 seconds instead of every 30.
- The `?` shortcut no longer opens the shortcut list while the operator types in a field. On narrow screens a navigation drawer replaces the top rail.
- The console has Vitest unit tests (`pnpm run test`) and Playwright smoke and axe accessibility tests that run against the fixture server (`pnpm run test:e2e`). The fixture server can serve `dist/` with the console security headers.
- The console no longer depends on Radix UI or TanStack Table.
- The .NET action envelope codec writes into one exact-size buffer and reads from the request span. On the benchmark host, decoding, canonicalizing, and computing the session binding digest for one action takes 1,250 ns instead of 2,794 ns and allocates 1,144 bytes instead of 13,960. Encoded bytes, accepted inputs, and error messages are unchanged. `benchmarks/local-dotnet-codec-2026-11-14.json` records the run, and `tools/Certael.CodecBench` repeats it.
- The Rust envelope decoder checks for padded varints without allocating.
- CI caches Rust, NuGet, pnpm, Go, Maven, and pip downloads, cancels a superseded run on the same pull request, and gives every job a time limit. A pull request that only changes documentation skips the build jobs. The `ci` job reports one result for branch protection.
- CI builds and tests the operator console, validates the Helm chart, Compose files, and Terraform modules, and audits the console and TypeScript SDK dependencies.
- Dependabot also watches the container base images, Compose images, the console and TypeScript SDK packages, the Go, Java, and Python SDKs, and the Terraform modules.
- `.dockerignore` excludes `node_modules`, build output, and folders that no backend image uses, so a local `docker build` no longer copies host `node_modules` into the console build stage.

### Security

- Hybrid post-quantum signatures (ECDSA P-256 + ML-DSA-65, FIPS 204) for session bootstrap tickets, rule packs, protection profiles, WASM rule profiles, platform-proof policies, economy and relationship profiles, and region transfer grants. Each key id opts in with an ML-DSA key; a key id with one accepts only hybrid signatures, so the post-quantum half cannot be removed. `Signing:RequirePostQuantum`, `ConfigurationSigning:RequirePostQuantum`, and `Coordinator:RequirePostQuantum` make startup fail without the keys. See `docs/post-quantum.md`.
- `certaelctl pq-key generate` makes ML-DSA-65 key files, and `certaelctl rules sign` accepts an optional ML-DSA private key.
- Migration 027 raises the stored signed-configuration signature limit to 4,886 bytes. Older API replicas reject hybrid signatures: upgrade every replica before you add ML-DSA keys.
- Server container images now use Alpine 3.24 (OpenSSL 3.5) instead of Ubuntu 24.04 (OpenSSL 3.0). OpenSSL 3.5 provides ML-DSA for .NET and the hybrid `X25519MLKEM768` TLS key exchange.
- The Go server SDK requires TLS 1.3 and Go 1.24, which offers `X25519MLKEM768` by default.
- Signer constructors and static `Verify` methods for the artifacts above gained optional ML-DSA parameters. Source stays compatible; code compiled against the previous prerelease must be rebuilt.
- The operator console caches only content-hashed files under `/assets/` for a year; `favicon.svg` and other unhashed files are revalidated.
- The console BFF sends `Content-Security-Policy`, `X-Content-Type-Options`, `Referrer-Policy`, and `Permissions-Policy` on every response. The middleware ran after the static file middleware, so `index.html` and the script and style assets went out without these headers. Only API and fallback responses had them.

### Fixed

- The web runtime conformance step in CI runs `node --test "engines/web/*.test.mjs"`. Node 22 rejects a directory argument, so the previous command failed before it ran a test.
- The TypeScript SDK pins `pnpm@11.9.0` in `packageManager`, the same version as the console. Corepack no longer picks the newest pnpm at build time.
- The NuGet audit step in CI now fails when `dotnet list package --vulnerable` reports a vulnerable package. The command exits with 0 in that case, so the step passed before.
- The console fixture server port can be set with `CERTAEL_FIXTURE_PORT`, for machines where Windows reserves port 7184.

### Compatibility

- Drain active TypeScript Redis sessions before upgrading all writers. The new atomic admission operation checks the exact sequence and previous signed digest. Old records lack that digest. Custom stores must implement the [updated contract](docs/typescript-server-sdk.md#admissionstore).
- Database migration `026_operator_platform` adds tenancy, player report, and notification tables with forced row-level security. No protocol or ABI changes.

## [0.4.0-alpha.4] - 2026-12-12

### Added

- Godot 4.8 stable support with a shared 4.7-compatible GDExtension, an offline desktop sample, Windows runtime DLL export and headless Windows and Linux CI checks.

### Dependencies

- Updated Wasmtime to 36.0.24 and ed25519-dalek to 3.0.0 with curve25519-dalek 5.1.0. Session signing continues to use operating system randomness and protocol v1.

## [0.4.0-alpha.3] - 2026-10-12

### Fixed

- The Godot adapter now links the static C API archive on Linux and macOS, so the extension no longer depends on an unshipped `libcertael_c_api` shared library or a build-machine path (#77).

### Security

- Wasmtime is updated from 36.0.12 to 36.0.17, fixing RUSTSEC-2026-0269 (filesystem sandbox escape), RUSTSEC-2026-0222, and RUSTSEC-2026-0316 (#78).

### Compatibility

- No protocol, ABI, or database changes. The pinned Agent source commit is unchanged.

## [0.4.0-alpha.2] - 2026-07-18

### Added

- A managed suite installer foundation with a verbose CLI, signed suite definitions, resumable component installation, prerequisite and port diagnostics, rollback, support-bundle redaction, release Compose assembly, and a native desktop installer UI.
- Complete Unreal Engine Blueprint surfaces for protected actions, session state, Agent challenge/report flow, bounded errors, asynchronous nodes, and game-thread-safe delegates.
- Case metadata definitions and editable metadata values, game-scoped case categories, metadata-aware evidence/case search, rule and signal filtering, deterministic sorting, and cursor-backed case pagination.
- Console settings for case categories and metadata schemas, with permission checks, optimistic concurrency, mandatory audit reasons, loading/empty/error states, responsive layouts, and keyboard operation.
- Economy analysis workers and PostgreSQL/Redis/ClickHouse projections for signed profiles, exact finding receipts, relationship windows, and deterministic replay.
- A regional continuity supervisor that renews leases, stops protected admission on expiry, redeems single-use transfer grants, and rebinds fresh Core and Agent sessions.

### Changed

- Steam, EOS, PlayFab, and Agones adapters now use bounded provider telemetry, authoritative identity/server verification, normalized errors, and explicit outage behavior.
- `@certael/server` now includes platform provider adapters, PostgreSQL and Redis stores, native verifier loading, WASM execution, golden parity coverage, and typed lifecycle helpers.
- The evidence, economy, relationship, WASM, platform-proof, and regional APIs now expose deployable persistence and endpoint implementations rather than contract-only scaffolding.
- The authenticated console keeps dense investigation workflows finite and navigable while retaining the approved Impeccable forensic design system and WCAG 2.2 AA behavior.

### Security

- The coordinator requires mTLS, validates production client CAs, supports an emergency failover certificate allowlist, and preserves exclusive fenced ownership through PostgreSQL leases.
- Platform proof replay protection is shared through Redis, while identity assertions remain explicitly distinct from nonce-bound device attestation.
- Installer logs are verbose but redact credentials, tokens, private keys, and sensitive connection-string values from support bundles.

### Compatibility

- Action protocol v1 and existing engine clients remain valid.
- Database changes are additive through migration `025`; coordinator migrations remain isolated in its control database.
- Agent `v0.4.0-alpha.1` is the recommended compatible Agent release and is pinned by immutable source commit in release artifacts.

### Fixed

- Refreshed the immutable .NET 10 SDK, ASP.NET, and runtime container manifest pins so every multi-architecture release image resolves from Microsoft Container Registry.

## [0.4.0-alpha.1] - 2026-07-17

### Added

- Durable transactional event delivery with a lease-based PostgreSQL outbox, NATS JetStream deduplication, retry/dead-letter administration, tenant catalog authorization, replay, lag telemetry, and rebuildable ClickHouse projections.
- Normalized evidence, verdict, case, assignment, note, disposition, activity, bounded-action, privacy-export, and deletion-pseudonymization workflows under forced tenant RLS.
- A dark, WCAG 2.2 AA operator console and delegated OIDC/mTLS BFF for evidence investigation, case operations, relationship analysis, bounded decisions, and audit reconstruction.
- Canonical `EconomyEventV1` ledger and item-lineage events, PostgreSQL projections, signed staged profiles, deterministic conservation/duplication/lineage/reward/progression/velocity/cycle findings, and exact replay digests.
- Explainable 7/30/90-day relationship analysis for reciprocal transfers, cycles, shared beneficiaries, opponent imbalance, boosting/farming, and marketplace manipulation.
- Isolated Steam, Epic Online Services, PlayFab, and Agones integration packages with authoritative backend verification boundaries.
- Distinct platform identity and nonce-bound platform-attestation interfaces and signed required/optional policy evaluation. Steam/EOS login assertions are never labeled device attestation.
- `@certael/server` for Node 22+ ESM with atomic `handleAction()`, typed Core clients, store abstractions, replay digests, and a Rust Node-API verifier.
- Signed sandboxed WASM rule contracts and a Wasmtime runtime with no host imports/WASI, deterministic integer-only ABI v1, fuel/memory/I/O/deadline limits, and bounded indeterminate failure behavior.
- `Certael.Coordinator`, exclusive regional leases, monotonically increasing fencing epochs, signed single-use 60-second region-transfer grants, forced-failover auditing, and fresh-session rebinding requirements.

### Changed

- PostgreSQL remains authoritative; Redis is limited to real-time admission/windows, JetStream is replayable transport, and ClickHouse is a disposable analytics projection.
- New analytical protections default to signed shadow/canary rollout before enforcement.
- Default retention is bounded to 30 days for raw events, 90 days for derived economy analytics, and 180 days for retained case metadata.

### Compatibility

- Action protocol v1 and existing engine clients remain valid.
- Database changes are additive migrations `017` through `020`; the coordinator uses a separate control database.
- Agent `v0.3.0-alpha.3` remains the recommended compatible Agent release.

### Security boundary

- Certael still has no permanent-ban capability. Automated analysis creates explainable findings; signed policy thresholds open cases; operators approve only bounded actions. Game state, bans, appeals, and external moderation remain owned by the integrating game.

[0.4.0-alpha.4]: https://github.com/violetweather/Certael/compare/v0.4.0-alpha.3...v0.4.0-alpha.4
[0.4.0-alpha.3]: https://github.com/violetweather/Certael/compare/v0.4.0-alpha.2...v0.4.0-alpha.3
[0.4.0-alpha.2]: https://github.com/violetweather/Certael/compare/v0.4.0-alpha.1...v0.4.0-alpha.2
[0.4.0-alpha.1]: https://github.com/violetweather/Certael/compare/v0.3.0-alpha.2...v0.4.0-alpha.1
