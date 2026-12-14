# certael-server

Extract `certael-server-sdks-v0.5.0-alpha.1.tar.gz` to an empty directory and verify `SOURCE_COMMIT` before updating the server path dependency. For this upgrade, keep this crate inside the supplied workspace. Run `cargo test --workspace --locked` at the bundle root before adding the path dependency.

Authoritative game-server SDK for Certael in Rust. It verifies envelopes with
`certael-core`, the same code that backs the native runtime, so there is no
second implementation of the protocol.

- `verify_envelope` strictly decodes and verifies a canonical action envelope.
- `PreparedVerifier::new(&binding, limit)?.verify(bytes)` offers the same
  envelope checks when a trusted session stays active. Retain the verifier
  only for that immutable binding. Recheck session status and expiry on each
  request. Replace it on any binding change. This optional low-level API
  still requires separate sequence, admission and transaction checks.
- `handle_action` verifies, admits once, executes your trusted mutation (an async
  closure), and commits result and events atomically.
- `api` has typed control-plane requests and a `Transport` trait. Implement it
  with your HTTP stack, for example `reqwest` with a rustls client certificate:

```rust
impl certael_server::api::Transport for MyTransport {
    type Error = reqwest::Error;
    async fn post_json<B: Serialize + Sync, T: DeserializeOwned>(&self, path: &str, body: &B)
        -> Result<T, Self::Error> {
        self.client.post(self.base.join(path).unwrap()).bearer_auth(self.token().await)
            .json(body).send().await?.error_for_status()?.json().await
    }
    // post_json_empty and post_protobuf follow the same pattern.
}
```

The crate has no HTTP, async runtime, or database dependency.
See [Server SDKs](../../docs/server-sdks.md).
