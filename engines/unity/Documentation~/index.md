# Certael for Unity 6000.3

To upgrade from 0.4.0-alpha.4 to 0.5.0-alpha.1, select `certael-unity-6000.3-v0.5.0-alpha.1.tgz` in Package Manager and replace the entire package in a test project. Match the native libraries and optional probe to the player target. Exercise an IL2CPP player before promoting an editor-tested build.

Run **Tools → Certael → Validate Installation** before integrating gameplay.
The package protects transport for typed player intent; the authoritative game
server must validate and commit every outcome. Follow the repository's
`docs/authorization.md` bootstrap sequence and never put ticket-signing keys in
a Unity project.
