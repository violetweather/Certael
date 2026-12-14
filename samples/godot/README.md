# Certael desktop and Web sample

For [Core 0.4.0-alpha.4 to 0.5.0-alpha.1](../../docs/platform-upgrade.md#update-the-game), keep one complete `addons/certael` directory. Test both a debug and release export. If you use additional packs, follow the [approved content procedure](../../docs/client-integrity.md#godot-47-and-48-on-desktop) before signing the new build.

After installing the matching 4.7 or 4.8 add-on, follow the
[visibility setup](../../docs/gameplay-checks.md#replicate-only-visible-entities-in-godot).
Run [the smoke tests](../../docs/testing.md#godot-desktop-smoke) to exercise
one server and two clients before exporting your project.

This offline project uses the Certael plugin and autoload on Godot 4.8 and
4.7. It creates a session key, repeats initialization, calls the redemption
API, activates a sample binding and creates an action envelope. No server or
Agent is needed. In a real game, use the [server session flow](../../docs/engine-support.md#godot-48-and-47).

The [headless smoke runner](../../docs/testing.md#godot-desktop-smoke) stages
the project and compiled add-on in a temporary directory. To open it manually,
copy the project to a working folder, place the built `addons/certael` under
the project root and open `project.godot`. The plugin and autoload are already
enabled. Run the main scene and check the Output panel for `CERTAEL_GODOT_OK`.
The scene exits immediately. The Windows and Linux x86-64 presets use the
matching standard export templates.

The Web preset includes the JavaScript runtime, excludes native binaries and
uses the same asynchronous calls as the desktop sample. On Godot 4.8 use
`--web` with the smoke runner to export and run it in Chromium. Serve web
builds over HTTPS or localhost so WebCrypto is available.
