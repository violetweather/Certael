# Upgrade to Certael 1.0.0

Go directly from [Core 0.5.0-alpha.1](https://github.com/violetweather/Certael/releases/tag/v0.5.0-alpha.1)
to **Core 1.0.0**. If you use the desktop companion, move from
[Agent 0.5.0-alpha.1](https://github.com/violetweather/Certael-Agent/releases/tag/v0.5.0-alpha.1)
to **Agent 1.0.0** in the same rollout. No intermediate install is required.

## Scope of the upgrade

1.0.0 keeps the action protocol, Agent protocol and native C ABI at v1.
A healthy 0.5.0-alpha.1 database already ends at **028**. The optional
coordinator journal remains at **003**. This upgrade adds no automatic SQL
migration. The [reward ledger](readiness.md#integrate-server-protections)
is a separate game-owned migration. Keep Vault and other optional changes
separate from the version change.

Review [release limitations](../RELEASE-1.0.0.md). Preserve enforced
publisher checks. If your installation requires OS signing or notarization
stay on an approved version. For 0.4 deployments first follow the
[previous runbook](https://github.com/violetweather/Certael/blob/v0.5.0-alpha.1/docs/platform-upgrade.md).

## Choose a path

| Your installation | What changes |
|---|---|
| Existing Core backend | [Back up and drain](#upgrade-an-existing-installation), update Core, verify 028, then restart the workers. |
| Certael Setup | [Extract both layers on Linux and macOS](suite-installer.md#extract-the-100-installer). Choose **Update** at the existing root after backup and drain. [CLI steps](suite-installer.md#update-from-core-050-alpha1). |
| Godot, Unity or Unreal project | After backend readiness, [update the game](#update-the-game) and sign the new export. |
| Protected desktop mode | Update the Agent once per machine in its existing location. Follow `docs/INSTALLING.md` in the Agent archive. |
| Already at the target | Skip completed steps and [check the result](#validate-before-reopening-play). |
| New installation | Start with the [quickstart](getting-started.md) or [signed installer](suite-installer.md). |

## Check the files

Select **v1.0.0** on [Core Releases](https://github.com/violetweather/Certael/releases)
and, if needed, [Agent Releases](https://github.com/violetweather/Certael-Agent/releases).
Keep downloads separate. Both projects use `checksums-sha256.txt`. Agent
filenames omit the version. Verify the tag and checksum together. If any
required artifact is missing, keep the current installation.

- **Setup users** need the matching Setup archive, `certael-suite-v1.0.0.signed.json`
  and independently trusted `certael-release-keys.json`.
- **Standalone users** need their [engine archive](installing-prebuilt.md)
  and [server packages](#update-the-game). Verify each file against the
  corresponding release before extracting. Preserve the previous set.
- **Source users** should check out the reviewed target revision separately.
  Preserve existing edits. See [the source steps](#install-from-source).

Run the Compose examples in Bash from the target Core checkout. Stop on
any failed command. Automation should follow [AGENTS.md](../AGENTS.md).

## Upgrade an existing installation

### 1. Preserve your current setup

- Record the running release, Compose project name (`docker compose ls`),
  image digests, migration IDs, current policies, key IDs and game builds.
  Preserve signed registrations, the Agent slot and update metadata.
- Follow [backup and restore](backup-and-restore.md). Restore into an empty,
  isolated staging database. Keep the original and the backup intact.
  Back up the separate control database if you run a coordinator.
- **Keep the existing credentials for reused volumes.** Load
  `CERTAEL_DEV_POSTGRES_PASSWORD` and `CERTAEL_DEV_POSTGRES_CONNECTION_STRING`
  privately. Both Compose profiles also require `CERTAEL_CLICKHOUSE_PASSWORD`
  for the `certael` user. Provision access to the existing projection first
  if moving from the old default account. Keep the password the same on
  both sides. Helm uses the existing ClickHouse Secret.
- Pause new admissions, finish matches and drain TypeScript Redis sessions.
  Replace all session writers together. Do not flush Redis. Update any [custom store](typescript-server-sdk.md#admissionstore).

### 2. Start the new API first

For a managed installation, [update the signed suite](suite-installer.md#update-from-core-050-alpha1)
or use your [deployment process](production-deployment.md). Start one new API
instance against the intended staging database and check its journal before
rolling out the others. Skip the development commands on managed hosts.

The commands below assume a **restored development copy** under the Compose
project `certael10trial`. Replace that example with the exact staging project
name containing your restored volumes. Changing the name can silently select
an empty database. Verify your expected data before proceeding. Never run the
fresh setup block on an existing project.

```bash
export COMPOSE_PROJECT_NAME=certael10trial
stack() { docker compose -f deploy/compose/docker-compose.yml "$@"; }
stack config --quiet
stack build api event-worker analytics-worker
stack stop analytics-worker event-worker api
stack up -d postgres redis nats clickhouse
stack up -d api
curl -fsS --retry 25 --retry-all-errors --retry-delay 2 http://127.0.0.1:8080/livez
curl -fsS --retry 25 --retry-all-errors --retry-delay 2 http://127.0.0.1:8080/readyz
stack exec -T postgres psql -X -U certael -d certael -v ON_ERROR_STOP=1 -c \
  "SELECT migration_id FROM certael_schema_migrations ORDER BY migration_id DESC LIMIT 3;"
```

The API applies missing migrations at startup. The source and target journals both end at 028. Expect these last three rows
in descending order. Keep the workers stopped if either probe fails, the
database is unexpected or any row is missing. Never edit the journal by hand.

| ID | Expected filename | Purpose |
|---|---|---|
| 028 | `028_agent_content_health.sql` | Agent content status and grant signature capacity |
| 027 | `027_hybrid_signatures.sql` | Larger configuration signatures |
| 026 | `026_operator_platform.sql` | Operator features |

Migration 028 applies even without a desktop Agent or hybrid keys.
For a managed deployment use the [deployment guide](production-deployment.md)
and the same ordering. The Helm chart is `1.0.0` with app version
`v1.0.0`. Use reviewed images built from the supplied revision.

### 3. Bring the workers back

In the same shell, after the journal and readiness checks pass, run the following.

```bash
stack up -d event-worker analytics-worker
stack ps -a
```

Expect all seven default services to stay running. Check the analytics
projection after restart. If enabled, update the console and BFF together
and verify sign-in. For multi-region deployments, stop old coordinator
writers and configure [certificate bindings](multi-region-continuity.md)
before starting the updated coordinator. Its migration 003 belongs only to
the control database. Check lease acquisition, transfer and release.

Continue with [the game update](#update-the-game). Skip the fresh installation.

## Install from source

For a **new** project only, check that ports 5432, 6379 and 8080 are free.
Use an unused Compose project name and [start the development stack](getting-started.md#1-run-the-development-backend).
The API starts with the full schema. Verify readiness and the migration
journal as above. Store the generated credentials privately for the next restart.

For an existing stack, follow [the upgrade procedure](#upgrade-an-existing-installation) under the original project name.

Compose v2 builds the services. Local source builds also use .NET 10,
Rust 1.97, a C toolchain and Git. Use Node 22+ with Corepack for the
console and TypeScript SDK. Run source tests only with disposable fixtures.

```bash
cargo build --release --locked -p certael-c-api
dotnet test tests/Certael.Server.Tests -c Release
dotnet build cli/Certael.Cli -c Release
```

## Update the game

Choose the rows that apply. Use the same `1.0.0` build for the
server SDK and complete adapter. Close the editor and keep the old game
export, generated bindings and project settings outside the replacement folder.

| Component | Action |
|---|---|
| .NET server | Extract `certael-managed-v1.0.0.tar.gz`. [Use the local NuGet feed](../server-sdk/Certael.Server/README.md) and rebuild. |
| Node server | [Install the JS and native pair](typescript-server-sdk.md#install-from-a-certael-release). Start fresh sessions. |
| Rust, Go, Java or Python | [Extract the SDK bundle](server-sdks.md#installing-from-the-release-bundle). Python uses `1.0.0`. |
| Godot 4.7 or 4.8 | [Replace the whole add-on](engine-support.md#godot-48-and-47) with the matching package. Install one archive for the editor. |
| Unity or Unreal | Build for the target from the supplied source. Test an exported player before admission. |
| Desktop Agent | Install `1.0.0` at the same prefix only for modes that require it. Preserve both the installation root and game registrations. |
| Web and mobile | Use the appropriate runtime and [platform proofs](platform-proofs.md). Skip the desktop installer. |

Use the matching `certaelctl` from Setup. From the target Core source
you can run the CLI with .NET 10. Replace `doctor` with the desired command.
The local check verifies signed actions and replay rejection. Add `--root` and
`--api` to [inspect the deployment](readiness.md#check-a-development-install).

```bash
dotnet run --project cli/Certael.Cli -c Release -- doctor
```

If you use approved Godot packs, generate the content index **before**
creating the build manifest. Export, issue a new manifest for the final
files and refresh any affected registration. Check [compatibility](compatibility.md)
with a higher signed revision and current dates. The action and Agent protocols
remain v1. Check scripts for string enum responses and retest typed YAML rules
in shadow mode.

Compare any planned rule edits with `certaelctl rules compare` before
promoting them. Rehearse the [two-player sample](../samples/arena/README.md)
and test one real game action. Use the new Agent binary's `doctor` command
against the existing prefix before enabling protected sessions.

Keep the existing signing settings during the first trial. Enable [hybrid
grants, content profiles and mobile proofs](client-integrity.md) separately
once all consumers support them. See [post-quantum coverage](post-quantum.md)
and [suite signing](suite-installer.md#hybrid-manifests).
Leave the optional whole-game quota at zero until per-replica usage is known.

## Validate before reopening play

- [ ] Both probes pass, the journal remains at 028, expected pre-upgrade data remains
  present and all seven default services stay up after a restart.
- [ ] The installed server SDK and adapter match the approved manifest. A new
  session starts, reconnects and produces one accepted and one rejected action.
  Retrying an accepted operation leaves only one committed result.
- [ ] The operator sees the right studio's event, case and test notification.
  Check [workload identity](authorization.md) for these operations. Loopback
  HTTP alone cannot exercise authenticated routes.
- [ ] Where required, the launcher reports `active.version` of `1.0.0`
  and a registered game completes a protected launch. Record skipped checks.

Keep admissions paused if any required step fails.
See [troubleshooting](troubleshooting.md#upgrade-to-100).

## Roll back

1. Pause admissions and writes. Save diagnostics without secrets. Reconcile
   any committed operations since the backup.
2. Restore the previous complete service, game, SDK, adapter, registration
   and configuration set. Select the previous verified Agent slot if present.
   Restrict updates if the older Agent cannot enforce the current pin.
3. Respect signed policy revision floors. Use a newer approved policy for
   the prior build if needed. Keep hybrid artifacts away from older readers.
4. If the old release cannot read the new schema, restore the pre-upgrade
   backup to a separate empty database, reconcile writes and switch connections.
   Leave the migrated databases intact. Repeat the checks for the previous
   version before restoring service.
