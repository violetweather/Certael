# Integrating gameplay checks in 0.5.0-alpha.1

Use this checklist after [upgrading from 0.4.0-alpha.4](platform-upgrade.md#update-the-game). Keep existing admission rules during the first test match. The .NET
helpers are available in `Certael.Server.Protections`. Your game must wire them
into its own trusted simulation and transaction. Verify the envelope and
session first. Resolve the player from the authenticated session and read
the current actor and target from the same match. Persist state, action result
and event together. Apply normal concurrency control on the account row.

| Public concern | Integration point | Staging check |
|---|---|---|
| Visibility of hidden players | Godot `certael_visibility.gd` and server `FilterSnapshot` | Change the permitted viewer during play and check the next state update |
| Invalid movement | `AuthoritativeMovementGuard` and the reference game's swept segment check | A normal move passes, an obstructed path stops, and an authorized teleport remains separate |
| Ability timing and targets | `AuthoritativeAbilityGuard` | Test cooldown expiry, sufficient resources, range, eligible actor and recipient, and a clear path |
| Shop and inventory consistency | `AuthoritativePurchaseGuard` and `ReferenceGameRules.Buy` | Verify exact-balance purchases, item limits, stale revisions and a removed offer |
| Repeated rewards | `AuthoritativeRewardGuard` | Test the same grant in two sessions and at the end of a reward window |
| Automation and ranked manipulation | `BehavioralAnalyzer` and `RelationshipAnalyzer` | Review ordinary parties, idle periods, repeated result deliveries and known competitive outcomes |
| Android app and device signals | `PlayIntegrityVerifier` | Exercise a staging Google project alongside the local response fixtures |

## Replicate only visible entities in Godot

Attach `res://addons/certael/certael_visibility.gd` to a fresh server-owned
`MultiplayerSynchronizer` in the replicated scene. Leave Public Visibility
off before spawning. Configure the root path and the properties the game
will synchronize. On the server, supply a complete current viewer list for
each entity when visibility changes.

```gdscript
func update_viewers(peers_allowed_by_server: PackedInt32Array) -> void:
    if multiplayer.is_server():
        $Visibility.replace_viewers(peers_allowed_by_server)
```

Send an empty array to hide the entity from everyone. The game decides
line of sight, team and spectator rules. Apply the same policy to other
network messages and separately validate the target during action execution.
Test reveal effects, respawns, disconnects, reconnects and legitimate
spectators. The loopback test in `samples/godot/visibility_smoke.gd` runs via
`scripts/smoke-godot.py` with two clients and one server.

## Settle rewards once

Use a durable server-issued grant ID scoped to studio, game and player.
The input contains the ID. The server owns the amount, expiry, account
window and budget. In one database transaction, lock the grant and
account, call `AuthoritativeRewardGuard.Evaluate`, and persist both returned
rows, the event and the idempotent result. Enforce uniqueness in storage.
Do not create a fresh account window on reconnect. The guard computes the
decision in memory and cannot serialize competing writers by itself.

For abilities, resolve a trusted policy per ability slot. Pass server time,
an authoritative target lookup and a collision callback. Apply the resource,
cooldown and gameplay effect in the same transaction. For purchases, resolve
the offer from the current server catalog. See [the reference game](../samples/reference-game/ReferenceGame.cs).

## Google Play Integrity standard requests

Use the server's authenticated Google Play Integrity HTTP client, with
redirects disabled, to construct `PlayIntegrityVerifier`. Register it as an
attestation verifier with `PlatformProofService`. Keep Google credentials on
the server. This provider does not replace player login.

1. The server stores a unique 32-byte challenge with the package name,
   authenticated subject, exact pending action and server issue time.
2. Compute `PlayIntegrityVerifier.RequestHash(packageName, subject, challenge)`
   on the server. Send that hash to the Android app for a standard request.
3. Send the returned opaque token to the server. Use its UTF-8 bytes as the
   assertion. Reconstruct the expected values from the pending server record.
   Use provider `google-play-integrity`, the Android package ID and
   `PlatformProofKind.Attestation`. Apply a short maximum age.
4. Call `PlatformProofService.VerifyAsync` with a shared replay store across
   replicas. Consume the pending action once. The verifier checks Google's
   decoded request, timing, app recognition and device label. License checking
   is optional and activated with `requireLicense: true`.
5. Distinguish an unavailable provider, an advisory response and a verified
   result. An optional unavailable proof follows the existing optional policy.
   An advisory result does not satisfy a required proof. Preserve a review or
   retry path and never convert these outcomes into an automatic ban.

The local tests simulate Google responses. Exercise a real signed Android
build and Google test account before making this requirement mandatory.

## Calibrate before enforcement

Start with shadow evaluation. Review normal sessions across device classes,
server ticks, network conditions and accessibility setups. The behavior rules
measure action spacing, omit stationary movement steps and require measured
network timing for reaction analysis. Relationship rules count one result per
authoritative action and player pair. Supply one stable action ID per result.
Ordinary shared play without reward evidence does not trigger the coordinated
farming rule. Findings support review. They cannot establish intent by themselves.

### Public design references

- [Riot's description of server authority and fog of war](https://playvalorant.com/en-gb/news/dev/valorant-anti-cheat-what-why-and-how/)
- [Godot MultiplayerSynchronizer](https://docs.godotengine.org/en/stable/classes/class_multiplayersynchronizer.html)
- [Unity Boss Room server character on GitHub](https://github.com/Unity-Technologies/com.unity.multiplayer.samples.coop/blob/main/Assets/Scripts/Gameplay/GameplayObjects/Character/ServerCharacter.cs)
- [Epic's gameplay ability model](https://dev.epicgames.com/documentation/unreal-engine/using-gameplay-abilities-in-unreal-engine)
- [Google Play standard requests](https://developer.android.com/google/play/integrity/standard) and [verdicts](https://developer.android.com/google/play/integrity/verdicts)
- [Steam's public fair-play categories](https://help.steampowered.com/en/faqs/view/37C7-829B-5DE3-CC3B) and [Riot's ranked integrity policy](https://www.leagueoflegends.com/en-gb/news/dev/account-penalties-and-enforcement-faq/)
