# Certael server SDK for Go

For the Core 0.5.0-alpha.1 upgrade, extract `certael-server-sdks-v0.5.0-alpha.1.tar.gz`.
Check `SOURCE_COMMIT` at its root. Set `SDK_ROOT` to that absolute directory.
Save `go.mod` and `go.sum` first, then verify the replacement with
`go list -m github.com/violetweather/Certael/server-sdk/go`.

```bash
# Run in your game server module. Set SDK_ROOT to the extracted bundle.
go mod edit -replace "github.com/violetweather/Certael/server-sdk/go=${SDK_ROOT:?}/server-sdk/go"
go get github.com/violetweather/Certael/server-sdk/go
```

Pure Go, no cgo. Requires Go 1.24 or newer.

- `VerifyEnvelope` strictly decodes and verifies a canonical action envelope.
- `HandleAction` verifies, admits once, executes your trusted mutation, and
  commits result and events atomically.
- `APIClient` calls the Core API over mTLS for tickets, redemption, renewal,
  revocation, player reports, and Agent routes.

See [Server SDKs](../../docs/server-sdks.md) for the contract every store must meet.

```bash
go test ./...
```
