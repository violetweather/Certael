# Acceptance status

The [1.0.0 upgrade](platform-upgrade.md) from Core 0.5.0-alpha.1 includes a [client integrity trial](client-integrity.md) in staging. Hardware trials, independent review and legitimate-player impact measurements remain open.

Local 0.5.0-alpha.1 evidence includes the [Godot visibility trial](gameplay-checks.md),
Linux package tests and [component measurements](../benchmarks/README.md).
The default local path fell below 25,000 actions per second. An optional prepared-session run reached 26,958 on this host. Distributed
load, the 24-hour soak, independent review and platform approvals remain open.

The [development handoff](readiness.md#development-handoff) covers the
new source builds and local trials. These results do not certify a release. An item is complete only when the
listed verification exists and passes in CI on every supported platform.

| Criterion | Status | Current evidence | Remaining evidence |
|---|---|---|---|
| Client cannot create authoritative state | In progress | Typed intent API, transactional .NET handler and [Relay](../samples/arena/README.md) with two protected Godot players and a native Unity adapter test | Exported Unity and Unreal gameplay, adversarial E2E coverage across targets |
| Canonical protocol v1 | In progress | Strict canonical action codec in Rust/.NET, deterministic binary ticket claims, versioned C ABI, native verifier, golden vector and negative tests | Complete engine conformance and external protocol review |
| Request/validate/commit/record lifecycle | In progress | Transactional handler plus a local disposable PostgreSQL run proving game mutation, action result, and outbox event commit or roll back together | [Local failover drill](readiness.md#rehearse-failover) needs protected CI and production topology validation |
| Secure ticket lifecycle | In progress | 60-second canonical binary tickets, key proof, durable tenant-isolated PostgreSQL single-use redemption, absolute lifetime, individual/bulk revocation, overlapping signing-key ring and pinned Vault Transit provider, local issuance and overlapping-key revocation tests | Real key custody and witnessed production rotation |
| Signed version lifecycle | In progress | Cross-language canonical compatibility policy, offline Ed25519 trust ring, rollback floor, support/deprecation/update/revocation decisions, Core admission gate, build/SDK binding, Agent TUF staging, status API/CLI/metrics, and migration guide | Exercise offline production key ceremony, rotation, expiry outage, withdrawal, and platform update approval in protected CI |
| Replay, reorder, duplicate, cross-binding rejection | In progress | Local proof substitution, cross-match/build/profile binding, concurrent duplicate, atomic Redis sequence+digest-chain+rate admission, and PostgreSQL rollback tests | Protected CI and production replication tests beyond local PostgreSQL and Redis promotion |
| Equivalent Godot, Unity, Unreal SDKs | In progress | Typed binary adapters, versioned C ABI, native verifier, Godot/Unity Agent lifecycle relays, Blueprint-accessible Unreal subsystem, typed Unreal results/events, non-blocking Agent challenge node, Unity .NET Standard compatibility build, local Godot 4.7-compatible macOS arm64 native build, [Godot 4.8, 4.7.2 and 4.7 desktop smoke](testing.md#godot-desktop-smoke) on Windows and Linux x86-64 (WSL) including debug and release exports, installer detection, and packaging workflow | Godot 4.8 on other targets, pinned-editor Unreal 5.8 and Unity IL2CPP execution, Blueprint-first gameplay, verification of staged Relay projects and cross-platform Agent relay E2E |
| Declarative rules and trusted callbacks | Complete | Hardened structured-YAML parser, deterministic bounded AST evaluator, signed immutable packs, trusted callbacks, timeout/failure tests | — |
| Explainable and replayable verdicts | Complete | Evidence bundles, deterministic replay digest, verdict recomputation, tenant-isolated store, tamper tests | — |
| Integrity evidence cannot cause permanent ban | Complete | Verdict API has no permanent-ban outcome; tests cap client/environment signals to manual review regardless of aggregate risk | — |
| Baseline cheat protection modules | In progress | Bounded hit rewind, shared-wallet reward claims, authoritative movement/economy/visibility guards, advisory behavioral analysis, user-mode build integrity, durable tenant-isolated approved/revoked Agent build registry, platform attestation interface, adversarial unit tests | Per-game calibration, official platform verifier adapters, executable sample-game integration |
| Rule/profile shadow/canary/approval/rollback | In progress | Agent policies, signed rule packs, and protection profiles have immutable tenant binding, durable PostgreSQL storage, tenant RLS, digest-bound distinct approvals, shadow/canary/enforced stages, authenticated administration, audit linkage, retirement, and rollback exercised against disposable PostgreSQL | Multi-replica failure and operator usability testing |
| Tenant isolation and authorization | In progress | Tenant-scoped store APIs, forced RLS for sessions/results/outbox/evidence/audit/Agent policies/configurations/approvals, explicit certificate-chain plus token binding, environment-scoped privacy deletion, and a local `NOBYPASSRLS` integration test | Protected CI and production-role review |
| 100,000 concurrent players | Not verified | Local protocol load harness exists | Distributed 100k-session/25k admission load, burst, failover, and 24-hour soak results |
| Signed artifacts, SBOM, provenance | In progress | Pinned release workflow for native/engine/NuGet/container packages, nonempty SBOM, checksums, attestations, and local packaging verification | Independently verify a release, platform signing/notarization, and complete the SLSA assessment |
| Secure integration under 30 minutes | Not verified | Prebuilt guide, two-player sample and source build diagnostics for Core and Agent | Release-package usability run and timed external developer test |
| No unresolved critical/high audit findings | Not verified | Threat model started | Independent security review after feature completion |

The [1.0.0 product release](../RELEASE-1.0.0.md) leaves the open rows unverified. Do not assert independent certification or assurance until the listed checks pass.
