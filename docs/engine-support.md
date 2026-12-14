# Godot 4.8 and 4.7, Unity 6000.3.16f1, and Unreal 5.8 integration

[Upgrade Core 0.4.0-alpha.4 to 0.5.0-alpha.1](platform-upgrade.md) before
starting new sessions. Preserve generated bindings and project settings.
Replace the entire adapter and its matching runtime and probe. Re-export,
sign the resulting build and verify the editor and player separately.
For protected desktop modes upgrade Agent 0.4.0-alpha.1 to 0.5.0-alpha.1.

All adapters wrap the same Rust runtime through its stable C ABI. They create
signed request envelopes; they never authorize gameplay state. Keep the envelope
on the game's authenticated client-to-server channel rather than sending it
directly to a gameplay database or trusting it locally.

> **Current release status:** verified `v0.*` packages are development previews,
> not certified 1.0 artifacts. Follow the [prebuilt installation guide](installing-prebuilt.md)
> and never download native libraries from an unofficial mirror.

## Common lifecycle

Regardless of engine:

1. create one runtime per active player session;
2. send its 32-byte public key to the authenticated game server;
3. sign the server's random redemption challenge;
4. activate the binding returned after successful redemption;
5. serialize a typed, versioned request and authorize it;
6. send the envelope to the authoritative game server;
7. apply only the authoritative response;
8. destroy the runtime when the session ends.

Do not serialize engine objects, arbitrary dictionaries, or user-authored JSON as
game requests. Generate a stable binary payload from a schema and validate it on
the server.

<a id="godot-47"></a>

## Godot 4.8 and 4.7

[Godot 4.8 stable](https://godotengine.org/download/archive/4.8-stable/) is the
primary target. The pinned [godot-cpp revision](https://github.com/godotengine/godot-cpp/commit/7d69bf214ce5f4bd2a75ce9047f606bdd536e679)
includes the 4.8 stable API. The shared build uses `api_version=4.7` and
`compatibility_minimum = "4.7"` so it loads on both minor versions.
Editors, debug players and release players use the same per-platform
`template_release` library. Windows exports also need `certael_c_api.dll`,
which Godot copies alongside the extension.

The 0.5.0-alpha.1 checks cover Linux x64 with Godot 4.7 and 4.8, plus a
4.8 Web export in Chromium. See [smoke tests](testing.md#godot-desktop-smoke)
for scope. Verify every shipping target separately.

### Install

1. Verify `certael-godot-4.8-v0.5.0-alpha.1.zip` and unpack it separately.
   Close the editor. Replace `addons/certael` in a test copy of the game
   and regenerate your bindings. The 4.7 archive is an alias.
2. Confirm `res://addons/certael` contains the platform binaries; do not compile
   Rust, C++, SCons, or `godot-cpp` for a normal installation.
3. Enable Certael under **Project Settings → Plugins**.
4. Export every supported target and confirm the extension loads outside the
   editor. Missing platform binaries must fail the export preflight.

To build from the target Core source, use
`./scripts/build.sh godot --configuration Release` or
`.\scripts\build.ps1 godot -Configuration Release`. The scripts pin and fetch
`godot-cpp`, select MSVC on Windows, and fail if the real native library is absent.
Copy `engines/godot/addons/certael` into the project's `addons/` directory.
Source builds omit the optional Agent probe.

For [approved content packs](client-integrity.md#godot-47-and-48-on-desktop),
generate the index before signing the new build. Verify
[server visibility](gameplay-checks.md#replicate-only-visible-entities-in-godot)
in a test match.

### Use

```gdscript
var certael := preload("res://addons/certael/certael_client.gd").new()

func _ready() -> void:
    add_child(certael)
    if not certael.initialize():
        push_error("Certael runtime unavailable")
        return
    var public_key: PackedByteArray = certael.create_session_public_key()
    game_network.request_certael_ticket(public_key)

func on_redemption_challenge(ticket_id: PackedByteArray, challenge: PackedByteArray) -> void:
    var proof := certael.sign_redemption(ticket_id, challenge)
    game_network.redeem_certael_ticket(ticket_id, challenge, proof)

func on_certael_session(binding: Dictionary) -> void:
    if not certael.activate_session(binding):
        push_error("Certael session activation failed")

func request_craft(payload: PackedByteArray) -> void:
    var envelope := certael.authorize_action(
        "inventory.craft", "example.Craft.v1", 1, payload)
    game_network.send_authoritative_action(envelope)
```

The named `game_network` methods are integration placeholders for the project's
existing authenticated multiplayer transport, not methods supplied by Certael.

### Optional Agent lifecycle

The prebuilt Godot archive contains the matching Agent probe. The companion
Agent application is installed separately, and the game is added with a signed
per-game registration plus public trust and update roots; private signing keys
never belong in the project. Set `certael/agent/required` to `true`
only for exports that must refuse protected play when the probe is absent.
The export plugin stages the probe as a native shared object rather than packing
it into the PCK; test the exported player, not only the editor.

The Agent must launch the game so the probe inherits a private channel. Connect
once after `Certael.initialize()`, then send the validated hello to trusted
server bootstrap code:

```gdscript
func begin_protected_mode() -> void:
    if not Certael.connect_agent():
        push_error(Certael.agent_last_error())
        return
    var hello := Certael.agent_hello()
    assert(hello.agent_public_key.size() == 32)
    assert(hello.executable_sha256.size() == 32)
    game_network.begin_agent_session(hello)

func on_agent_launch_material(policy: PackedByteArray, grant: PackedByteArray) -> void:
    if not Certael.bind_agent_launch(policy, grant, signed_build_manifest):
        protected_mode_failed(Certael.agent_last_error())
```

For each canonical challenge returned by the server, use a worker task because
the local challenge/report exchange blocks while the Agent gathers its bounded
observations:

```gdscript
func relay_agent_challenge(challenge: PackedByteArray) -> void:
    WorkerThreadPool.add_task(func() -> void:
        var report := Certael.exchange_agent_challenge(challenge)
        call_deferred("_submit_agent_report", report))

func _submit_agent_report(report: PackedByteArray) -> void:
    if report.is_empty():
        protected_mode_failed(Certael.agent_last_error())
    else:
        game_network.submit_agent_report(report)
```

Call `Certael.shutdown_agent()` at logout or final game exit. On a server
migration, revoke the old Agent session, disconnect, and bootstrap a newly bound
grant. The adapter exposes `agent_state()` (`disconnected`, `ready`, `lost`, or
`update_required`) plus `agent_last_error()` and the `agent_health_changed`
signal. Local health is diagnostic; the signed server policy decides required,
optional, grace, and restriction behavior.

## Unity 6000.3.16f1

### Install

1. Download and verify `certael-unity-6000.3-vX.Y.Z.tgz`.
2. In Package Manager, choose **Add package from tarball**. Native libraries and
   import layout are included; a normal install needs no native compiler.
3. Test Editor/Mono and player/IL2CPP builds. Include AOT and stripping checks.

For [approved content packs](client-integrity.md#godot-47-and-48-on-desktop),
generate the index before signing the new build. Verify
[server visibility](gameplay-checks.md#replicate-only-visible-entities-in-godot)
in a test match.

### Use

```csharp
using Certael.Unity;

public sealed class SecureGameSession : IDisposable
{
    private readonly CertaelClient certael = new();
    private readonly IGameNetwork network;

    public SecureGameSession(IGameNetwork network) => this.network = network;

    public void Begin() => network.RequestCertaelTicket(certael.CreateSessionPublicKey());

    public void AnswerChallenge(Guid ticketId, byte[] challenge) =>
        network.RedeemCertaelTicket(ticketId, challenge, certael.SignRedemption(ticketId, challenge));

    public void Activate(CertaelSessionBinding verifiedBinding) =>
        certael.ActivateSession(verifiedBinding);

    public void RequestCraft(byte[] typedPayload) =>
        network.SendAuthoritativeAction(
            certael.AuthorizeAction(
                "inventory.craft", "example.Craft.v1", 1, typedPayload));

    public void Dispose() => certael.Dispose();
}
```

`IGameNetwork` is illustrative. Keep the `CertaelClient` out of prefabs that can
be duplicated and dispose it on logout or match transition.

For protected modes launched by Certael Agent, create one
`CertaelAgentConnection` on a worker thread. `ConnectToInheritedAgent()` reads
and strictly validates the canonical hello. Send `GetAgentHello()` to trusted
server bootstrap code; its build ID and copied ephemeral public key are inputs
to the authenticated Agent launch API. Relay the returned signed components
with `BindAgentLaunchBundle(signedPolicy, signedGrant, signedBuildManifest)`,
then call `ExchangeChallenge` for each canonical
server challenge and forward the returned signed report unchanged. The exchange
blocks, so it must not run on Unity's render thread. Call `ShutdownAgent` at
ordinary process exit. At logout, match exit, or server migration, first call
`RevokeSession` with the signed revocation returned by Core.

The Unity adapter does not mint policies or grants and does not interpret a
report as gameplay authorization. A channel error moves local health to `Lost`;
the server applies the signed required/optional grace policy.

## Unreal Engine 5.8

### Install

1. Download and verify `certael-unreal-5.8-vX.Y.Z.zip` and extract `Certael` into
   the project's `Plugins` directory. The archive includes native headers and
   runtime libraries; Blueprint users do not compile Rust. Stable 1.0 artifacts
   additionally require platform code signing.
2. Regenerate project files, compile the normal Unreal game target, and enable
   the plugin.
3. Package every target configuration; editor success alone does not validate
   staged runtime dependencies.

For [approved content packs](client-integrity.md#godot-47-and-48-on-desktop),
generate the index before signing the new build. Verify
[server visibility](gameplay-checks.md#replicate-only-visible-entities-in-godot)
in a test match.

### Use from C++

```cpp
UCertaelSubsystem* Certael = GetGameInstance()->GetSubsystem<UCertaelSubsystem>();
TArray<uint8> PublicKey = Certael->CreateSessionPublicKey();
GameNetwork->RequestCertaelTicket(PublicKey);

TArray<uint8> Proof = Certael->SignRedemption(TicketIdBytes, Challenge);
GameNetwork->RedeemCertaelTicket(TicketIdBytes, Challenge, Proof);

if (!Certael->ActivateSession(VerifiedBinding))
{
    // Abort protected play and surface a safe reconnect path.
}

FCertaelAuthorizedAction Action =
    Certael->AuthorizeAction(
        TEXT("inventory.craft"), TEXT("example.Craft.v1"), 1, TypedPayload);
GameNetwork->SendAuthoritativeAction(Action.Envelope);
```

For [approved content packs](client-integrity.md#godot-47-and-48-on-desktop),
generate the index before signing the new build. Verify
[server visibility](gameplay-checks.md#replicate-only-visible-entities-in-godot)
in a test match.

### Use from Blueprints

Use **Get Certael Subsystem** and use the `Try` nodes for the
same lifecycle. They expose separate success/failure execution pins and return
an `FCertaelOperationResult` containing a stable `ECertaelBlueprintError` plus a
safe public reason. Bind to the subsystem's session, action, and Agent delegates
when an event-driven graph is clearer than a direct chain.

For Agent evidence collection, use **Exchange Certael Agent Challenge (Async)**.
It performs the blocking native exchange on a worker thread and returns to the
game thread through typed success/failure pins. The blocking C++ method is
deliberately not Blueprint-callable, so a graph cannot accidentally freeze the
game thread while Agent evidence is collected.

Build payload bytes from typed C++ or generated schema structures; session
activation is typed and Blueprint users do not hand-author security-critical
JSON. A successful action node means only that an envelope was created. The
authoritative game server still decides and commits the gameplay result.

## Mobile (Android and iOS)

Release packages include the native runtime for mobile:

| Engine | Android | iOS |
|---|---|---|
| Godot 4.8 and 4.7 (mobile unverified) | `arm64` and `x86_64` extension libraries | `libcertael.ios.template_release.xcframework` |
| Unity 6000.3 | `Runtime/Plugins/Android/libs/{arm64-v8a,armeabi-v7a,x86_64}` | `Runtime/Plugins/iOS/libcertael_c_api.a` (static, `__Internal`) |
| Unreal 5.8 | `Native/Android/arm64-v8a/libcertael_c_api.a` | `Native/IOS/libcertael_c_api.a` |

What changes on mobile:

- **There is no Certael Agent.** Unity throws `PlatformNotSupportedException`
  from `ConnectToInheritedAgent`, Unreal reports the Agent as disconnected, and
  Godot's `connect_agent()` returns `false`. Set the Agent policy to `Optional` or
  `Disabled` for mobile builds, never `Required`.
- **Everything server-side still applies:** tickets, session binding, action
  proofs, sequence and replay protection, rules, economy and relationship
  analysis, and player reports.
- Mobile clients are easy to modify. Treat every mobile request exactly like a
  desktop request: validate it against server-owned state.

Build the runtime yourself with `scripts/build-mobile.sh android` (Android NDK
and `cargo-ndk`) or `scripts/build-mobile.sh ios` (macOS with Xcode). Android
builds target API level 24 and newer.

## Web exports (Godot Web and Unity WebGL)

Browsers run the Certael **web runtime** ([`engines/web/certael-web.js`](../engines/web/certael-web.js))
instead of the native library. It builds byte-identical canonical envelopes (CI
checks it against the protocol vector) and signs them with WebCrypto Ed25519.
The private key is a non-extractable `CryptoKey`. WebCrypto is asynchronous, so
web calls are too.

Browser requirements: WebCrypto Ed25519 (current Chrome, Edge, Firefox, and
Safari) on a secure origin (HTTPS or `localhost`).

### Godot Web

1. In the web export preset, add `addons/certael/web/*.js` to
   **Resources → Filters to export non-resource files**.
2. Use the `_async` calls, which also work on desktop and mobile:

```gdscript
func _ready() -> void:
    if not Certael.initialize():
        return
    var key := await Certael.create_session_public_key_async()
    game_network.request_certael_ticket(key)

func on_ticket_challenge(ticket_id: PackedByteArray, challenge: PackedByteArray) -> void:
    var proof := await Certael.sign_redemption_async(ticket_id, challenge)
    game_network.redeem_certael_ticket(ticket_id, challenge, proof)

func request_craft(craft_request: PackedByteArray) -> void:
    var envelope := await Certael.authorize_action_async(
        "inventory.craft", "mygame.Craft.v1", 1, craft_request)
    game_network.send_authoritative_action(envelope)
```

`activate_session` stays synchronous. On web, the synchronous key, redemption,
and authorize calls log an error and return empty arrays.

### Unity WebGL

Add a `CertaelWebClient` component to a GameObject and keep it alive:

```csharp
CertaelWebClient web = certaelObject.AddComponent<CertaelWebClient>();
byte[] key = await web.CreateSessionPublicKeyAsync();
byte[] proof = await web.SignRedemptionAsync(ticketId, challenge);
web.ActivateSession(binding);
byte[] envelope = await web.AuthorizeActionAsync("inventory.craft", "mygame.Craft.v1", 1, craftRequest);
```

The package ships `Runtime/Plugins/WebGL/Certael.jslib` and
`certael-web.jspre`; Unity links them automatically in WebGL builds.

### What changes on the web

- There is no Certael Agent in a browser.
- Anyone can read and change the page's JavaScript. As on every platform, the
  envelope proves only who sent a request; your server decides what happens.

## Netcode integrations

Certael does not replace your networking. These helpers carry envelopes over the
netcode you already use and run the server-side checks on a dedicated server.

The server flow is the same everywhere: resolve the connection's redeemed session,
verify the envelope with the native runtime, admit it once (no duplicate action
IDs, strictly increasing sequence), then call your handler, which validates the
request against trusted state and commits it.

| Netcode | Location | Compiles when | Transport |
|---|---|---|---|
| Mirror | `engines/unity/Runtime/Netcode/Mirror` | `MIRROR` is defined (Mirror adds it) | `NetworkMessage`, reliable channel, authenticated connections only |
| Fish-Net 4 | `engines/unity/Runtime/Netcode/FishNet` | `FISHNET` is defined (Fish-Net adds it) | Broadcasts, reliable channel, authenticated connections only |
| Netcode for GameObjects 2.x | `engines/unity/Runtime/Netcode/Ngo` | `com.unity.netcode.gameobjects` 2.0.0+ is installed | Named messages, `ReliableFragmentedSequenced` |
| Unreal replication | `UCertaelReplicationComponent` | Always | Reliable server RPC with validation, reliable client RPC |

### Unity server

```csharp
public sealed class Sessions : ICertaelSessionResolver
{
    // Fill this map when your server redeems a player's ticket.
    public readonly Dictionary<ulong, CertaelServerSession> ByConnection = new();
    public bool TryGetSession(ulong connectionId, out CertaelServerSession session) =>
        ByConnection.TryGetValue(connectionId, out session);
}

public sealed class Crafting : ICertaelServerActionHandler
{
    public CertaelActionResponse Handle(ulong connectionId, CertaelVerifiedAction action)
    {
        // Decode action.Payload, check trusted inventory, commit, then answer.
        return CertaelActionResponse.Accept(responseBytes);
    }
}

var router = new CertaelServerRouter(sessions, new Crafting());
CertaelMirror.RegisterServer(router);          // or CertaelFishNet / CertaelNgo
```

### Unity client

```csharp
var netcode = new CertaelNetcodeClient(certaelClient);
netcode.ResultReceived += (requestId, response) => Debug.Log(response.PublicReason);
CertaelMirror.RegisterClient(netcode);
CertaelMirror.Send(netcode, "inventory.craft", "mygame.Craft.v1", 1, craftRequest);
```

`CertaelActionGuard` keeps admission state in the server process. Use it only when
one dedicated server owns a session for its whole life. If sessions move between
processes, admit through a durable store with a server SDK instead.

### Unreal

Add `UCertaelReplicationComponent` to your PlayerController.

- **Client:** call `SubmitAction` with your intent. Bind `OnActionResult` for the outcome.
- **Server:** call `SetServerSession` after redemption. Then either bind the C++
  `ServerActionHandler` delegate, or handle `OnServerActionVerified` in Blueprint
  and answer with `RespondToAction`.

Envelopes above `MaximumPayloadBytes` (32 KiB by default) are refused, and the RPC
validation disconnects clients that send empty or oversized envelopes.

## Platform and release checklist

- Build the Rust runtime and adapter for every OS/architecture/configuration.
- Sign libraries with the platform's normal code-signing mechanism.
- Generate a build manifest with `certaelctl manifest generate`.
- Confirm native dependencies are present in packaged builds.
- Run session and action test vectors through every adapter.
- Test suspend/resume, clock changes, reconnect, server migration, and logout.
- Treat missing or failed Certael initialization according to an explicit policy;
  competitive queues should fail closed, while offline play may disable protected
  features with a visible degraded mode.
