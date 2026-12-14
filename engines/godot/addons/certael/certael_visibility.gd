extends MultiplayerSynchronizer
## Server-controlled visibility for one entity. Put this synchronizer on the
## replicated scene before spawning it, with Public Visibility disabled.
## Supply complete sets of authorized peers, computed from server game state.

var _viewers: Dictionary = {}


func _init() -> void:
	public_visibility = false


func _enter_tree() -> void:
	public_visibility = false
	if multiplayer.is_server():
		multiplayer.peer_disconnected.connect(_forget)


func _exit_tree() -> void:
	if multiplayer.peer_disconnected.is_connected(_forget):
		multiplayer.peer_disconnected.disconnect(_forget)
	for peer_id in _viewers:
		set_visibility_for(peer_id, false)
	_viewers.clear()


func _forget(peer_id: int) -> void:
	if _viewers.erase(peer_id):
		set_visibility_for(peer_id, false)


func replace_viewers(allowed: PackedInt32Array) -> bool:
	if not is_inside_tree() or not multiplayer.is_server() or not is_multiplayer_authority():
		return false
	public_visibility = false
	var next := {}
	var connected := multiplayer.get_peers()
	for peer_id in allowed:
		# Peer zero means everyone in Godot. Never pass it through.
		if peer_id > 1 and peer_id in connected:
			next[peer_id] = true
	for peer_id in _viewers:
		if not next.has(peer_id):
			set_visibility_for(peer_id, false)
	for peer_id in next:
		if not _viewers.has(peer_id):
			set_visibility_for(peer_id, true)
	_viewers = next
	return true
