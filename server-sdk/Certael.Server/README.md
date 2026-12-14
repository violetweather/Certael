# Certael.Server for .NET 10

Upgrade the authoritative server from Core 0.4.0-alpha.4 to 0.5.0-alpha.1.
Save the current project and lockfile. Extract the verified
`certael-managed-v0.5.0-alpha.1.tar.gz` archive to an empty directory.
Keep server code and credentials out of game clients.

## Install the target version

From the server project directory, set `feed` to the absolute directory
containing `Certael.Server.0.5.0-alpha.1.nupkg`. Your configured NuGet sources
can resolve dependencies.

```bash
: "${feed:?Set feed to the directory containing the extracted NuGet package}"
dotnet add package Certael.Server --version 0.5.0-alpha.1 --no-restore
dotnet restore -p:RestoreAdditionalProjectSources="$feed"
dotnet build --no-restore
```

Alternatively, use the project reference in Core `docs/getting-started.md`.
Choose one reference type. Check the resolved version with `dotnet list package`.
The managed library does not include the desktop Agent, engine adapter or
optional native WASM runtime.

## Upgrade and verify

1. Save the previous project, lockfile, image and configuration. Rehearse the
   complete service upgrade in Core `docs/platform-upgrade.md` before admission.
2. Upgrade the API schema through 028. Verify the deployed signed policy and
   start a fresh test session with the intended engine and server versions.
3. Bind checks in `Certael.Server.Protections` to trusted game state. Use
   `docs/gameplay-checks.md` for ability, purchase, reward and visibility rules.
   Commit the state, action result and outbox event together.
4. Verify a successful action, a rejected action and an idempotent retry.
   If a required check fails, keep admissions paused and restore the previous
   compatible server image and approved policy.
