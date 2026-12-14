# Client integrity trial for 0.5.0-alpha.1

Use this guide after [upgrading Core 0.4.0-alpha.4 and Agent 0.4.0-alpha.1](platform-upgrade.md) to 0.5.0-alpha.1. The Agent runs
in user space. The game server still validates actions and computes outcomes.
Use a separate environment, account population and key set for this trial.

## Rollout order

1. Back up the game and Core databases, versioned game exports, registrations
   and trust files. Verify you can restore them. Drain matches and deploy
   through API migration 028. Move all API instances and workers together.
   Check readiness before enabling any new key ID.
2. Install the matching Agent and replace the entire desktop adapter. Keep the
   old version slot. Verify legacy launch and an end-to-end test match first.
3. Rebuild the game content inventory, issue a new approved build and policy,
   and update the publisher-signed registration. Use one isolated profile per
   mode and test cohort. Enforce the selected build on the game server.
4. Verify optional hybrid grants and Agent updates separately. Check one
   successful launch, revocation, disconnect, recovery and failed admission.
   Do not rotate keys and game content together on a live fleet.
5. For rollback, close admission and restore the last consistent set of
   builds, policies, key stores and registrations. Older clients cannot read
   the new grant signatures. Restrict shared updates if the previous Agent
   predates supplemental key enforcement. Reopen on a fresh session only.

## Godot 4.7 and 4.8 on desktop

Put approved additional packs in a flat `content/` folder under an immutable
export. Create the folder even when empty. Pack names use ASCII letters,
digits, hyphens and underscores, start with a letter or digit, and end in
`.pck`. Keep at most 128, with unique case-insensitive names. A `mod-` prefix
is reserved for the casual profile. All profiles require an exact inventory.
Choose the actual version of each adapter and SDK in the request.

```bash
certaelctl godot-content ./export ranked
certaelctl agent-build request ./export studio arena staging arena-r17 godot \
  0.5.0-alpha.1 0.5.0-alpha.1 "$EXPIRY_UTC" "Ranked staging" ./request.json
```

Set `EXPIRY_UTC` to a future ISO 8601 UTC timestamp. Keep the request outside
the export. Submit the request to your build approval workflow. Confirm
`certael-content.json` and every pack are included in the signed build
manifest. Store the printed SHA-256 and selected profile with the approved
build on the game server. Deliver them over an authenticated connection
after confirming the session and build. Never accept a digest chosen by the client.

Call the included helper before any scene needs the extra packs.

```gdscript
const Packs := preload("res://addons/certael/certael_content.gd")

func enter_match(profile: String, approved_digest: String) -> Error:
    var root := OS.get_executable_path().get_base_dir()
    var result := Packs.mount_approved(root, profile, approved_digest)
    if result != OK:
        return result
    return get_tree().change_scene_to_file("res://match.tscn")
```

Pass the actual export directory when the executable sits in an app bundle.
The helper checks the full inventory before mounting without path replacement.
Use a fresh process to switch profiles or recover from a partial mount.
Route every optional pack through this helper. It cannot police other loaders,
validate the semantics of scripts inside a pack, or change the engine's initial
boot pack. Keep the [gameplay checks](gameplay-checks.md) enabled.

## Hybrid Agent signing

The local signing provider is for staging on a .NET 10 host with ML-DSA-65
support. Follow [the key guide](post-quantum.md). Use separate key pairs for
Agent grants and software updates, kept apart from ticket and rules keys.

```bash
umask 077
certaelctl pq-key generate grants.pem grants.pub.pem
certaelctl pq-key generate updates.pem updates.pub.pem
```

On the Agent, configure a fresh key ID and both public keys using the
companion guide `docs/CLIENT-INTEGRITY.md`. Distribute the approved trust
store and reissue its hash-bound registration before switching signers.
Never send the private PEMs to a client. With Helm place the settings below
under `api.appsettings` and mount key files via `api.keysSecret`.

```yaml
Agent:
  SigningKeyId: staging-agent-hybrid-01
  SigningPrivateKeyPath: /run/secrets/certael/agent-ed25519.key
  PostQuantumPrivateKeyPath: /run/secrets/certael/grants.pem
  RequireHybridGrants: true
```

Supplying both paths activates signing. The required flag prevents startup
with a missing path. It does not update stored signatures. Reissue policies
and manifests under new IDs, and measure the encoded launch bundle against
the 64 KiB limit. Switch the Agent trust store to required mode after legacy
grants expire. A pinned key always requires both signatures. This covers
policy, approved manifest, launch grant and revocation. Reports, game
registration, compatibility and per-action signatures remain classical.
Use an independently reviewed key service before live signing.

The additional Agent **update** signature uses another key and a different
message. Sign the final immutable file after platform signing, then include
the generated JSON object in the target's TUF `custom` field before signing
the repository metadata. The basename must match the TUF target name.

```bash
certaelctl agent-update sign "$TARGET" "$VERSION" "$CHANNEL" "$PLATFORM" updates.pem custom.json
```

Use the Agent guide to install the independently verified public update key.
Upgrading the software does not configure a hosted repository, enable a signing service
or distribute any private material.

## Mobile game server

- Android uses [Play Integrity verdicts](https://developer.android.com/google/play/integrity/verdicts).
  Prepare a provider with [CertaelPlay.kt](../samples/mobile/CertaelPlay.kt)
  and the linked Cloud project number. Compute `PlayIntegrityVerifier.RequestHash`
  server-side with the package, authenticated subject and fresh challenge.
  Send the returned hash to the device. Decode the returned token on the
  server using a Google-authenticated client with redirects disabled.
  `PlayEnvironmentPolicy` can request Play Protect, absence of controlling
  apps and strong integrity. Enable the corresponding Play Console signals
  first. Start with defaults. Recording alone is never a controlling-app verdict.
- Apple uses [App Attest](https://developer.apple.com/documentation/devicecheck/validating-apps-that-connect-to-your-server).
  Enable the entitlement and use [CertaelAttest.swift](../samples/mobile/CertaelAttest.swift).
  Configure `AppleAppAttestVerifier` with the correct App ID prefix plus bundle
  ID, independently trusted Apple App Attest root, bundle version and expected
  validation category. Keep development and production separate. Require
  signed extensions by default. Test older OS support before opting into
  `allowLegacyWithoutExtensions`. Use a fresh 32-byte challenge for enrollment.
  Consume the enrollment challenge once for the authenticated subject. Reject
  malformed enrollment or any verification exception. `VerifyEnrollment` returns
  a candidate record. **Validate the Apple receipt separately before registration.**
  Receipt validation and device provisioning are integration tasks.
- The [PostgreSQL example](../samples/mobile/PostgresAppAttestStore.cs) uses
  Npgsql 10.0.3. Apply `Schema` once to a dedicated game database per studio.
  This is separate from Core migration 028. Call `RegisterVerifiedAsync` only
  after approval. Call `IssueAsync` per action and associate the challenge,
  account, key and action with an authenticated request. An assertion attempt
  consumes its matching pending row, even if the signature fails. Reissue
  after a retry. Schedule `PurgeExpiredAsync` and delete each subject's key
  rows on revocation or erasure. Pending rows cascade. No receipt is persisted.
- For both, use `PlatformProofService` with shared replay storage and
  server-recorded issue times. The application owns challenge binding,
  provider credentials and fallback policy. Test on physical devices first.

## Review and acceptance

A signed report can indicate a changed file or an incomplete check. Core
keeps `AGENT_CONTENT_CHANGED` for the session and can clear
`AGENT_CONTENT_UNAVAILABLE` after a successful retry. Legacy reports without
the observation keep their previous health semantics. Healthy alone does
not prove the inventory was checked. Ask for repair and a new session before
considering enforcement. Never issue an automatic ban from these signals.

Open a case in the console. Review retained events with the time slider,
previous and next controls, or playback. Bookmarks belong to the open case.
Playback steps through evidence and case activity at a fixed interval.
It records no screens, audio or input. Timestamps and available digests
remain visible for comparison.

Before wider rollout, record frame-time and disk overhead, challenge latency,
repair outcomes, unknown signals, legitimate denials and appeal results by
platform and build. Include low-end disks, screen readers, remapped controllers,
assistive inputs, overlays, streaming and Wine/Proton in the test population.
Use review-only mode until separate acceptance thresholds have been agreed
with the game operator and measured. Require signed platform packages, real
device results, an independent assessment, load, failover and soak evidence.
No local test count is an anti-cheat effectiveness score.
