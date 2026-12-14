# Server SDKs

For an upgrade from Core 0.4.0-alpha.4, refresh the API through migration
028 and drain old session writers. Install only SDKs for 0.5.0-alpha.1.
Check `SOURCE_COMMIT` against the reviewed tag. The Core source guide
`docs/platform-upgrade.md` describes service order and rollback.

Every Certael server SDK does the same four things on the authoritative game
server:

1. **Recompute the session binding digest** from your stored session and compare
   it in constant time.
2. **Verify the action envelope**: strict canonical decoding, session and digest
   binding, protocol range, and the Ed25519 possession proof over
   `"certael.action.v1\0" || signed bytes`.
3. **Admit once**: check the sequence range, then reserve `(session, action)` and
   the sequence in your durable admission store. Duplicates and replays are rejected.
4. **Commit atomically**: run your trusted mutation inside your transaction, stage
   the canonical events and the result, and commit them together. Any failure
   rolls back and returns `INDETERMINATE`.

| Language | Package | Location | Verifier |
|---|---|---|---|
| .NET | `Certael.Server` | `server-sdk/Certael.Server` in Core | Managed |
| TypeScript / Node.js | `@certael/server` | `server-sdk/typescript` in Core | Native Rust addon |
| Rust | `certael-server` | [`server-sdk/rust`](../server-sdk/rust) | `certael-core` (same code as the native runtime) |
| Go | `github.com/violetweather/Certael/server-sdk/go` | [`server-sdk/go`](../server-sdk/go) | Pure Go (`crypto/ed25519`) |
| Java 21+ | `io.github.violetweather:certael-server` | [`server-sdk/java`](../server-sdk/java) | JDK Ed25519 |
| Python 3.10+ | `certael-server` | [`server-sdk/python`](../server-sdk/python) | `cryptography` Ed25519 |

## Installing from the release bundle

For Rust, Go, Java and Python use the standalone
`certael-server-sdks-v0.5.0-alpha.1.tar.gz` asset. Verify its checksum and provenance
before extracting it. The bundle is separate from the desktop suite installer.

- **Rust** uses a path dependency on `server-sdk/rust`. Keep the root workspace,
  lockfile and `runtime/certael-core` together.
- **Go 1.24+** uses the module in `server-sdk/go`. Point a local `go mod edit -replace`
  at that directory when using the extracted bundle.
- **Java 21** includes a JAR and POM in `server-sdk/java`. Follow its README to
  install the artifact in a local Maven repository.
- **Python 3.10+** includes a wheel in `server-sdk/python`. Run
  `python -m pip install server-sdk/python/*.whl` in your virtual environment.

From a Linux source checkout, `python3 scripts/package-server-sdks.py artifacts/server-sdks`
creates a fresh bundle and runs the SDK tests in isolation. It requires Git,
Rust, Go, Java, Maven and Python 3.11+ with pip and venv.

## Cross-language conformance

The canonical envelope is pinned by
[`protocol/vectors/action-envelope-v1.txt`](../protocol/vectors/action-envelope-v1.txt).
CI checks that the Rust reference encoder still produces it, and the Go, Java,
and Python test suites encode the same envelope and compare it byte for byte.
Each SDK also signs and verifies a fresh envelope, rejects tampered proofs,
rejects non-minimal varints and trailing fields, and rejects duplicate admission.

## What you implement

| Interface | Your implementation must |
|---|---|
| Session store | Return the server-owned binding saved at redemption. Never trust client fields. |
| Admission store | Reserve `(session, action)` and the sequence atomically and durably (Redis script or unique row). Fail closed. |
| Transaction factory | Begin a transaction over your game state that commits state, result, and events together. |
| Execute | Validate the request against trusted state and return the response plus the canonical event. Throw to abort. |

Encode business rejections ("not enough gold") in your response type. Throwing
from execute means "something broke", and the outcome becomes `INDETERMINATE`.

## Atomic admission

For the Rust, Java, Python and Go SDKs, keep a per-session head containing
the last accepted sequence and the SHA-256 digest of its signed bytes. Scope
the store to the tenant and environment. Use a single transaction or compare
and swap for each reservation.

1. Return duplicate if the action ID is already reserved.
2. Compare the stored head to the SDK's expected head. An absent expected
   head requires a new session with no previous record. Otherwise both the
   sequence and digest must match. Return replay without changing state if
   either comparison fails.
3. Reserve the ID and save the supplied next head together. Keep the record
   through session expiry. Propagate storage errors to the SDK.

The initial sequence comes from the trusted binding and may be nonzero.
The SDK checks for a zero previous digest on that action. Subsequent actions
expect the immediately preceding sequence. The wire format remains v1.
See the TypeScript storage contract in Core `docs/typescript-server-sdk.md`
for the bundled Redis implementation and upgrade steps.

## Control-plane clients

The Go, Java, and Python packages include an mTLS client for session tickets,
redemption, renewal, revocation, player reports, and Agent routes. The Rust crate
defines typed requests and a `Transport` trait so you can use your own HTTP stack.
All clients refuse redirects and cap responses at 1 MiB. Generate clients for
the administrative routes from the OpenAPI document described in Core `docs/openapi.md`.

## Quick examples

Go:

```go
result := certael.HandleAction[GameState, CraftResponse](ctx, envelope, sessionID,
    sessions, admission, transactions, certael.HandleOptions{},
    func(ctx context.Context, action *certael.VerifiedAction, state GameState) (certael.Executed[CraftResponse], error) {
        request, err := decodeCraft(action.Payload)
        if err != nil { return certael.Executed[CraftResponse]{}, err }
        return craft(state, request) // validates against trusted inventory
    })
```

Python:

```python
result = await handle_action(envelope, session_id, sessions=sessions, admission=admission,
                             transactions=transactions, execute=craft)
if isinstance(result, Accepted):
    send_to_client(result.response)
else:
    send_rejection(result.public_reason)
```

Java:

```java
var result = ActionHandler.handle(envelope, sessionId, sessions, admission, transactions,
        Clock.systemUTC(), (action, state) -> craft(state, decodeCraft(action.payload())));
```

Rust:

```rust
let outcome = certael_server::handle_action(&envelope, &session_id, &sessions, &admission,
    &transactions, HandleActionOptions::default(),
    async |action, state| craft(state, decode_craft(&action.payload)?)).await;
```
