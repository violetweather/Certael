# Relay

Play one local round with two clients. Collect a crystal or land an adjacent
strike to earn a point. A crystal also buys one shield. A shield absorbs
one hit. First to five wins.

The .NET 10 host owns positions, visibility, cooldowns, rewards and scores.
The client signs a one-byte intent. It never submits a destination, damage
value or balance. Outside a two-cell radius the server withholds the rival's
position. A signed action cannot be applied twice.

## Run two Godot players

Start at the root of this checkout with Python 3.10+, the .NET 10 SDK and
Godot 4.8 or 4.7 on PATH as `godot`. Follow the [package checks](../../docs/installing-prebuilt.md)
for the published Godot 0.5.0-alpha.1 zip. Extract it into a fresh directory.
The path below must contain `addons/certael/plugin.cfg`.

```sh
python3 samples/arena/run.py /path/to/extracted-godot-package
```

Use the four on-screen controls. Both windows must join before moves count.
Close both windows to stop the host. Start a fresh process for each match.

For unattended Linux checks, run either of these commands. The second takes
the extracted, verified [Agent](https://github.com/violetweather/Certael-Agent/releases/tag/v0.5.0-alpha.1)
executable. The Godot package includes the Linux probe. Use a standalone
Godot binary, not a wrapper script or an editor installed through a launcher.

```sh
python3 samples/arena/run.py /path/to/extracted-godot-package --smoke
python3 samples/arena/run.py /path/to/extracted-godot-package --smoke --agent /path/to/certael-agent
```

Expect two `RELAY_OK` lines and exit code zero. The protected run also
requires two `RELAY_AGENT_OK` lines. It generates disposable trust, signs
the temporary build inventory, binds each launch and verifies a fresh report
before play. This short admission trial ends within one report interval.
For a full game use the [Agent lifecycle](../../docs/client-integrity.md)
including recurring challenges and revocation.

## Try a mixed match

Stage clean projects **outside the checkout** using verified extracts from
the same Core release. Run only the staging commands for your engines.
Each destination must be new.

```sh
python3 samples/arena/stage.py godot /packages/godot /tmp/RelayGodot
python3 samples/arena/stage.py unity /packages/unity /tmp/RelayUnity
python3 samples/arena/stage.py unreal /packages/unreal /tmp/RelayUnreal
dotnet run -c Release --project samples/arena/Server
```

Leave the server running and launch two desktop clients, one process per
player. Use desktop builds with a matching packaged native runtime.

- **Godot** opens `project.godot`. Import the extension, then run the main scene.
- **Unity** uses the extracted directory containing `package/package.json` or
  the package itself. Open the staged project in 6000.3.16f1. Play an empty
  scene. The sample creates the UI on startup. For a local development build
  allow loopback HTTP in the development player settings. Keep production
  transports on TLS.
- **Unreal** expects a directory containing `Certael/Certael.uplugin`.
  Generate project files and build RelayEditor in 5.8. Open `Relay.uproject`
  and run standalone. A and D move, Space strikes, E buys a shield.
  A Blueprint subclass of RelayHUD can call `PlayTurn` with 1 through 4
  and handle `OnBoardChanged`. Select that HUD in a derived RelayMode.
  The supplied HUD runs in C++.

If the host reports a busy port, stop the previous demo using its own
terminal. A failed connection or expired player requires a fresh match.
The host binds loopback port 5078 and uses temporary keys, local identities
and in-memory state. Never publish this host or reuse its trust store.
For a real service see [production deployment](../../docs/production-deployment.md)
and the [development evidence](../../docs/readiness.md).
