# Preparing Certael for 1.0

This development branch builds on [0.5.0-alpha.1](platform-upgrade.md).
The public packages and protocol pins are unchanged. Use source builds
for the new commands. The [acceptance register](acceptance-status.md)
tracks outstanding evidence.

## Check a development install

Build from the Core root using the .NET 10 SDK. Run the resulting binary
directly to keep build messages out of redirected JSON.

```sh
dotnet build cli/Certael.Cli -c Release
ctl=cli/Certael.Cli/bin/Release/net10.0/certaelctl
"$ctl" doctor
"$ctl" doctor --root "$SUITE_ROOT" --api "$API_ORIGIN"
```

The first call checks a valid action, invalid proof and replay. The second
also checks the installed file inventory and the API's `/readyz` response.
Pass the suite root and an HTTPS origin without a path. Development also
supports loopback HTTP. Skipped checks leave dependencies unverified.
Check ML-DSA availability separately if required. Always issue and redeem
a staging ticket through the authenticated flow to test the actual signer.

Build the [Agent development branch](https://github.com/violetweather/Certael-Agent/tree/work/one)
with `cargo build --release --workspace --locked` and run the new binary.

```sh
target/release/certael-agent doctor --install-root "$AGENT_ROOT"
target/release/certael-agent doctor --install-root "$AGENT_ROOT" --registration-id "$GAME"
```

This inspects installed slots and optionally the registered game inventory.
Resolve pending operations through installer recovery. Preserve registration
and update trust. Keep private keys out of logs.

Run [Relay](../samples/arena/README.md) with the published Godot package
for the protected Linux trial. Unity and Unreal use the same turn contract.
Validate each editor and exported player separately.

## Compare rules before promotion

Use reviewed, de-identified requests and authoritative states from the same
tenant, game and environment as the packs. Keep the same pack ID. Start
with [synthetic examples](../rules/examples/inventory.events.json).
The following change deliberately rejects a legitimate request.

```sh
work=$(mktemp -d)
sed 's/constant: 100/constant: 5/' rules/examples/inventory.yaml > "$work/candidate.yaml"
"$ctl" rules compare rules/examples/inventory.yaml "$work/candidate.yaml" \
  rules/examples/inventory.events.json > "$work/summary.json"
```

Open **Economy and relationships → Rule comparison** in the matching tenant
and environment. Select the summary locally. One legitimate request should
change to rejected. Inspect unresolved evaluations and both pack digests.
Label unreviewed cases `unknown`. Inputs are limited to 8 MiB and 10,000
events. The console reads grouped counts and identifiers without raw event
payloads. Comparison leaves deployments unchanged. Retain the existing
approvals, shadow rollout and rollback procedures.

## Integrate server protections

Keep one [HitHistory](../server-sdk/Certael.Server/Protections/HitHistory.cs)
per tracked shooter and target life pair. Record chronological simulation
frames. Pass server-measured RTT, receipt time, normalized aim and weapon
range. Resolve line of sight against the recorded collision revision. Return
false if the world history is missing. Reset on respawn, teleport, ownership
change or map change. The rewind limit applies even between ticks.

Review the optional game-owned SQL in
[PostgresRewardLedger](../backend/Certael.Persistence/Postgres/PostgresRewardLedger.cs).
Apply it separately through a game migration with a runtime role that cannot
bypass RLS. The host provisions accounts, grants, budgets and windows, then
loads the account revision into the action transaction. Call `ClaimAsync`
after reservation with the authenticated session and server time. Return the
decision through the handler so settlement, result and outbox commit together.
Include game-owned tables in account export and erasure. See the
[concurrent example](../tests/Certael.Server.Tests/ReplicaTests.cs).

## Use Vault Transit for ticket signing

Opt in to keep the ECDSA P-256 ticket key in Vault. Omitting the entire
`Signing:Vault` section preserves local signing. [Hybrid tickets](post-quantum.md)
still use a separate local ML-DSA key. Other signature types keep their
own settings.

1. Provision a non-exportable `ecdsa-p256` key in the default `transit` mount.
   Verify the public fingerprint independently and mount the selected version's
   public PEM read-only. Trust the Vault HTTPS CA in the API container.
2. Grant just `update` on `transit/sign/certael-tickets` to the service.
   Refresh the workload token in a private file at an absolute path.
   The signer rereads it per request. Never use a root token.
3. Configure these settings together. Replace the example origin, ID, dates,
   scope, paths and version. Keep the existing `Signing__RequirePostQuantum`
   policy and provide `Signing__Keys__0__PostQuantumPemPath` when hybrid.
   Every ECDSA ring entry must use a public PEM when Vault is configured.

```dotenv
Signing__ActiveKeyId=tickets-v3
Signing__Keys__0__KeyId=tickets-v3
Signing__Keys__0__PemPath=/run/keys/tickets-v3-public.pem
Signing__Keys__0__NotBefore=2026-12-01T00:00:00Z
Signing__Keys__0__NotAfter=2027-03-01T00:00:00Z
Signing__Keys__0__TenantId=example-tenant
Signing__Keys__0__EnvironmentId=staging
Signing__Vault__Address=https://vault.example.invalid:8200
Signing__Vault__Name=certael-tickets
Signing__Vault__Version=3
Signing__Vault__TokenPath=/run/secrets/vault-token
```

4. Install the next verifier on every replica before switching active ID and
   Transit version together. Exercise canary issuance, redemption, wrong-version
   failure and old-key overlap. The provider verifies each returned signature
   locally. Unavailable signing returns HTTP 503. Redirects and silent fallback
   are disabled.
5. Keep the old verifier through the ticket lifetime plus clock tolerance.
   For planned rollback restore the previous active ID and matching version
   while both remain trusted. For compromise revoke the key and affected
   sessions and distribute fresh trust. Never roll back to a compromised key.

Rehearse [Agent root rotation](https://github.com/violetweather/Certael-Agent/blob/work/one/docs/TUF-CEREMONY.md)
separately. A disposable rehearsal cannot establish production custody.

## Rehearse failover

With Linux Docker, Python 3.10+ and .NET 10 run
`python3 scripts/rehearse-failover.py`. It creates a fresh network and
four containers with random credentials and loopback ports. It ignores
application connection strings. It waits for synchronous PostgreSQL and
acknowledged Redis replication, stops both disposable writers and promotes
the replicas. A new process checks that the old ticket, sequence and action
cannot be reused, the single outbox event and revocation survived, and
new writes succeed. It removes the containers and network on exit.

This covers acknowledged writes under controlled promotion. It cannot
ensure retention of unacknowledged Redis updates or test production
orchestration. In an incident fence old writers, verify authoritative
state, then revoke and reissue affected sessions if sequence continuity
is uncertain. Never infer a fresh session from missing state after data loss.

## Development handoff

The Linux run used .NET 10, OpenSSL 3.5, PostgreSQL 17, Redis 8, and a
disposable Vault 1.21 Transit key with a local TLS fixture. The 240 .NET tests passed without skips. The 13 Alpine hybrid
tests and the 15 fresh database tests are repeat runs of subsets. The 18
Core Rust tests, 47 Agent Rust tests, 41 console unit tests and 8 Chromium
tests passed. So did the promotion drill, Helm rendering checks, shared
installation trial and signed update rehearsal. The updater refused expired, withdrawn, altered and insufficiently
signed fixtures before activation and rollback trials.

The protected Godot 4.8 and 4.7 trials passed. The native Unity adapter
played a full match on the .NET test host, including cooldowns, shield
spending, blocked moves and final score enforcement. Unity and Unreal
projects staged from the published packages. Editor builds, IL2CPP,
Blueprint execution, other devices and live platform verifiers still need
validation.

The Core Rust dependency audit passed with warnings denied.
The Agent's Linux accessibility dependencies retain three maintenance
warnings (RUSTSEC-2026-0370, RUSTSEC-2026-0371 and RUSTSEC-2026-0372).
The normal Agent audit passed. The strict stable audit still fails.
Resolve those warnings before stable release. Independent assessments, production key
custody, game-specific tuning and protected deployment checks remain open.

| Published 0.5.0-alpha.1 fixture | SHA-256 of archive used |
|---|---|
| Godot 4.8 add-on | `afca3e062f50b20bf170b3a4707aff004d6fbcce38943b49b8a3836a878b85fe` |
| Linux x86-64 Agent | `9862d28abc66d63ce38aa74899ed735a67afa8fc92b3196e89f4603f18a288fd` |
| Unity 6000.3 | `b5f5527bababb7421f1c0c559c2f98ae16713b2a0c59bfdd0780da965eff2836` |
| Unreal 5.8 | `bfba9a866deaeb612bc97f160a9263dacd56d0b8df893dbf3f8b4f2f0c7fa2fb` |

Verify [release checksums and attestations](installing-prebuilt.md) independently.
