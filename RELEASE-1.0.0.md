# Certael Core 1.0.0

[Upgrade from 0.5.0-alpha.1](https://github.com/violetweather/Certael/blob/v1.0.0/docs/platform-upgrade.md)
or [install packages](https://github.com/violetweather/Certael/blob/v1.0.0/docs/installing-prebuilt.md).
The API schema stays at 028 and the separate coordinator schema stays at
003. Action, Agent and native C ABI versions stay at 1.

- Play the two-player Relay sample with Godot 4.7 or 4.8. Unity and Unreal projects include the same gameplay contract.
- Validate hits against bounded server history. Settle single-use rewards across sessions with an optional game-owned ledger.
- Check installations with `certaelctl doctor`. Compare rule changes against recorded examples in the CLI and review grouped results in the console.
- Rehearse PostgreSQL and Redis promotion and optionally use Vault Transit for ECDSA ticket signing.
- Includes reliability fixes for rejected actions, movement state validation and dependency updates.

## Before deployment

For the 1.0.0 Linux and macOS Setup packages, follow the [two extraction steps](docs/suite-installer.md#extract-the-100-installer). Use the ZIP on Windows.

Windows Authenticode, macOS Developer ID signing and notarization are absent.
Keep required publisher checks intact. Verify package checksums, provenance,
Sigstore bundles and the signed suite manifest. The companion has three
disclosed Linux dependency maintenance warnings. Real-player measurements,
independent security review, production key custody, Unity IL2CPP, Unreal
Blueprint and full device validation remain outstanding. The version number
does not certify a game's deployment or guarantee detection.

Use staging, test a real game transaction and rollback, then roll out to a small group.
[Verification and open items](https://github.com/violetweather/Certael/blob/v1.0.0/docs/acceptance-status.md)
