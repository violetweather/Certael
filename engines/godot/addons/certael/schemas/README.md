# Generated schemas

When upgrading the Godot adapter from 0.4.0-alpha.4 to 0.5.0-alpha.1, keep the original schema IDs and versions for unchanged requests. Back up generated game bindings before replacing the add-on. Regenerate them for the exported build and confirm both peers use the same schema. Keep game-owned source outside the replaceable package.

Place game-specific generated request bindings in this directory. Do not send
security-sensitive JSON dictionaries; serialize typed, versioned request bytes.
