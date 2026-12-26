# Install and manage the Certael suite

`certaelctl` installs Core services, workers, the console, deployment files,
server SDKs, provider integrations, and the selected engine adapter from one
signed release manifest. The command-line workflow and the native setup
application use the same transactional installer library and installed-state
format.

<a id="update-from-core-040-alpha4"></a>

## Update from Core 0.5.0-alpha.1

Keep the existing install root and `certael.yaml`. Save the old release files
and [back up and drain](platform-upgrade.md#1-preserve-your-current-setup)
before applying changes. Review local edits reported by Inspect.
Use **Update** in Certael Setup or the equivalent Bash commands below.
Run from the verified target download directory. Set `ROOT` to the absolute
path containing `.certael/installed-state.json`. Adjust the configuration
path if you store it separately. Stop if any check fails.

```bash
: "${ROOT:?Set the existing Certael suite root}"
manifest=./certael-suite-v1.0.0.signed.json
trust=./certael-release-keys.json
certaelctl suite inspect "$ROOT"
certaelctl suite verify "$manifest" "$trust"
```

If both checks succeed and the planned change is approved, continue in the same shell.

```bash
certaelctl suite update "$manifest" "$trust" "$ROOT/certael.yaml" "$ROOT" "$HOME/.cache/certael"
certaelctl suite inspect "$ROOT"
```

Confirm the installed components show 1.0.0. Resolve local drift
before retrying. Then [start the updated API](platform-upgrade.md#2-start-the-new-api-first).
Updating files alone does not migrate PostgreSQL or upgrade the desktop Agent.
If you lack installation state, use the [standalone path](platform-upgrade.md)
for the deployment you actually have.

<a id="hybrid-preview-manifests"></a>

## Hybrid manifests

Version 1 uses Ed25519. Version 2 requires Ed25519 and ML-DSA-65. Upgrade all
installers and test the verification runtime before issuing a hybrid manifest.
The normal release workflow still uses version 1. Use a new key ID and pin
`ml_dsa_65_public_key_base64` in the trusted release key entry for version 2.
Keep the previous trust store and signed packages for approved recovery.

For a local signing rehearsal, prepare a valid unsigned suite manifest,
a private directory with new file names and a UTC expiry 30 to 825 days in
the future. The example uses GNU date and a disposable key ID. Keep the
private files outside the checkout and deployment root.

```bash
umask 077
expires=$(date -u -d '+90 days' +%Y-%m-%dT%H:%M:%SZ)
certaelctl pq-key generate pq-private.pem pq-public.pem
certaelctl suite generate-release-key stage-v2 ed-private.key trust-store.json "$expires" pq-public.pem
certaelctl suite sign suite.json ed-private.key stage-v2 signed.json pq-private.pem
certaelctl suite verify signed.json trust-store.json
```

Distribute the public trust store through an independently authenticated
channel. Verify again on the intended installer host before applying a plan.
Stop if either signature cannot be verified. See [coverage](post-quantum.md)
for runtime requirements and components with separate signing systems.

## Desktop setup application

For a guided operating-system UI, download the `certael-setup-<runtime>` archive
for your platform from the same GitHub release as the signed suite manifest and
trust store. Verify the outer download against the release checksum and provenance first.

### Extract the 1.0.0 installer

On Windows, choose `certael-setup-win-x64-v1.0.0.zip`, extract it once and
open `Certael.Setup.exe` if publisher policy permits.

The **Linux and macOS 1.0.0 Setup** downloads contain another archive with
the same name. Extract each layer into a different empty directory so you
keep the verified download intact. From the download directory, run this
in Bash. For macOS use `osx-arm64` (Apple silicon) or `osx-x64` (Intel).

```bash
(
  set -eu
  rid=linux-x64
  file="certael-setup-$rid-v1.0.0.tar.gz"
  work=$(mktemp -d)
  mkdir "$work/outer" "$work/app"
  tar -xzf "$file" -C "$work/outer"
  tar -xzf "$work/outer/$file" -C "$work/app"
  test -x "$work/app/Certael.Setup"
  printf 'Setup path: %s\n' "$work/app/Certael.Setup"
)
```

If OS policy permits, open the printed path. Keep platform signature checks
enabled. These extra steps apply only to those three Setup downloads. The
Agent and engine packages use their own installation procedures.

The app supports install, update, repair, inventory inspection, uninstall, and
interrupted-plan recovery. Each operation follows three explicit phases:

1. choose the signed inputs, project configuration, destination, and runtime;
2. verify the signature and review the exact resolved components before any
   mutation;
3. apply the recoverable transaction while showing a redacted live transcript.

The technical-details panel is intentionally verbose. It records downloads,
digest checks, operations, rollback, plan IDs, and journal paths, while redacting
secret-shaped values before display or export. The UI never runs source code or
unsigned release scripts and never substitutes weaker behavior after a failure.
For automation, air-gapped procedures, and exact command transcripts, use the
equivalent `certaelctl` commands below.

The installer does not download source code or run arbitrary release scripts.
It accepts only a canonical manifest signed by a trusted Certael release key,
downloads artifacts over HTTPS, verifies their signed size and SHA-256 digest,
preflights every ZIP, and then applies one recoverable transaction.

## Prerequisites

- A supported 64-bit platform: Windows x64, Linux x64, macOS x64, or macOS arm64.
- The `certaelctl` package, signed suite manifest, and release-key trust store
  from the same official GitHub release.
- .NET 10 for framework-dependent service and command packages.
- Docker with Compose when using the bundled self-hosted deployment profile.
- An empty installation directory, or a directory without paths owned by the
  selected Certael components.

Use one of these runtime identifiers:

| Platform | Runtime identifier |
|---|---|
| Windows x64 | `win-x64` |
| Linux x64 | `linux-x64` |
| macOS Apple silicon | `osx-arm64` |
| macOS Intel | `osx-x64` |

## 1. Create the project selection

The project file records the engine, authoritative-server runtime, deployment
mode, identity provider, and components. This example selects Unreal, .NET, and
Auth0 for a development environment:

```powershell
certaelctl project init C:\Games\Example "Example Game" unreal dotnet development auth0
```

```bash
certaelctl project init ./example "Example Game" unreal dotnet development auth0
```

Edit `certael.yaml` only before installation. Provider selections such as Steam,
EOS, PlayFab, and Agones add their isolated integration package automatically.
Production configurations reject the development identity provider.

## 2. Verify and install the signed release

Keep the signed envelope and trust store separate from the installation root.
Replace the example version and paths with exact files from the release:

```powershell
certaelctl suite verify .\certael-suite-vX.Y.Z.signed.json .\certael-release-keys.json
certaelctl suite install .\certael-suite-vX.Y.Z.signed.json .\certael-release-keys.json `
  C:\Games\Example\certael.yaml win-x64 C:\Games\Example C:\CertaelCache
```

```bash
certaelctl suite verify ./certael-suite-vX.Y.Z.signed.json ./certael-release-keys.json
certaelctl suite install ./certael-suite-vX.Y.Z.signed.json ./certael-release-keys.json \
  ./example/certael.yaml linux-x64 ./example ~/.cache/certael
```

The command reports every download, verification, operation, rollback, and
journal path. Secret-shaped values are redacted. A successful installation
writes `.certael/installed-state.json` with the exact component version,
artifact digest, file size, and file digest for every managed file.

The installer rejects, before mutation:

- unsigned, expired, revoked, noncanonical, or tampered manifests;
- the wrong runtime, missing dependencies, or component version mismatches;
- path traversal, absolute paths, Windows device names, links, special files,
  case collisions, file/directory collisions, and reserved `.certael` paths;
- cross-component file ownership conflicts, oversized archives, and corrupt or
  digest-mismatched content.

## 3. Inspect, repair, update, or uninstall

Inspect compares every installed file with the signed inventory and returns a
nonzero status when anything is missing, modified, or replaced by a link:

```bash
certaelctl suite inspect ./example
```

Repair requires the manifest for the installed version. Missing files are
restored. Modified files are refused unless an operator explicitly chooses the
force option:

```bash
certaelctl suite repair ./certael-suite-vX.Y.Z.signed.json \
  ./certael-release-keys.json ./example/certael.yaml ./example ~/.cache/certael
```

Update accepts a newer signed manifest, removes retired managed files, installs
the new inventory, and replaces the state file in one transaction:

```bash
certaelctl suite update ./certael-suite-v1.0.0.signed.json \
  ./certael-release-keys.json ./example/certael.yaml ./example ~/.cache/certael
```

`--force-modified` is intentionally verbose and explicit on repair, update, and
uninstall. Without it, Certael will not overwrite or remove a managed file whose
digest differs from the installed inventory. Declared operator-owned files are
preserved on uninstall.

```bash
certaelctl suite uninstall ./example
```

Every mutation writes a journal under
`.certael/transactions/<plan-id>/journal.json`. If a process or machine stops
mid-operation, use the plan ID printed by the command:

```bash
certaelctl suite recover ./example 00000000-0000-0000-0000-000000000000
```

Recovery validates every journal and backup path before restoring files. Keep
the transaction directory until installation, update, repair, or uninstall has
been verified.

## 4. Generate local deployment secrets

The new bootstrap writes `CERTAEL_CLICKHOUSE_PASSWORD` into the private
environment. On an existing installation, retain the saved environment
and add the matching ClickHouse password for `certael` before launching
the updated stack. Preserve PostgreSQL credentials and the signing keys.

After installation, generate local database credentials and the coordinator
signing key without printing them:

```bash
certaelctl deployment init ./example vX.Y.Z tenant-a
```

This writes a private `.certael/deployment.env`, the coordinator public key, and
`.certael/DEPLOYMENT.md`. Start the default stack with:

```bash
docker compose --env-file .certael/deployment.env \
  -f deployment/compose/docker-compose.release.yml up -d
```

The generated secrets are suitable for an isolated development deployment, not
as a substitute for a production secret manager, certificate authority, key
rotation policy, backups, network policy, or database operations plan.

## 5. Configure the console separately

The console profile remains off until an actual identity provider and mTLS
workload identity exist. For Auth0, continue with [Operator console
setup](console-setup.md) and run `certaelctl console init-auth0`. Certael never
stores or invents the Auth0 client secrets; inject them from a secret manager or
the local environment when starting the `console` Compose profile.

## CI and unattended use

All commands are noninteractive and return nonzero on verification, drift,
configuration, download, or transaction failure. Preserve their verbose output
as a build artifact after applying the same secret-redaction policy used for
other deployment logs. Do not pass private keys, access tokens, client secrets,
or connection strings as positional command arguments.
