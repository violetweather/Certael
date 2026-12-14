# @certael/server

Upgrade `@certael/server` from `0.4.0-alpha.4` to `0.5.0-alpha.1` with the matching native package. The native release archive contains the npm tarball under `npm/`. Stop older admission writers and drain sessions before rollout. Start new sessions with the updated digest-chain store.

Node 22+ ESM SDK for authoritative Certael game servers. `handleAction()` verifies the native canonical envelope, reserves admission, invokes only the trusted game callback, and stages the accepted result and durable event in one authoritative transaction.

The package includes Core-compatible PostgreSQL session/transaction adapters,
atomic Redis admission, an ABI-checked Rust verifier loader, and exact optional
native packages for Windows x64, Linux x64, and Intel/Apple-silicon macOS. Game
state loading and mutation remain explicit hooks so Certael joins the game's
authoritative database transaction instead of inventing one.

The SDK also includes signed sandboxed-WASM evaluation and authoritative
Steam, EOS, PlayFab, and Agones provider adapters. Steam uses its official
publisher Web API; the other adapters accept only results returned by the
integrating game's official server SDK/client and never normalized client claims.

See the `docs/typescript-server-sdk.md` in the matching Core source
for installation, native verifier wiring, store contracts, an authoritative
action example, deployment, and verification requirements.
