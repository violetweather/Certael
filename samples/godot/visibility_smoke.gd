extends SceneTree
# Three independent multiplayer contexts exercise real replication on loopback.
const Visibility := preload("res://addons/certael/certael_visibility.gd")
var apis: Array[SceneMultiplayer] = []


func _initialize() -> void:
	call_deferred("_run")


func _context(label: String, peer: ENetMultiplayerPeer) -> Node2D:
	var world := Node.new()
	world.name = label
	root.add_child(world)
	var api := SceneMultiplayer.new()
	set_multiplayer(api, world.get_path())
	api.multiplayer_peer = peer
	apis.append(api)
	var entity := Node2D.new()
	entity.name = "Entity"
	var sync := Visibility.new()
	sync.name = "Visibility"
	var config := SceneReplicationConfig.new()
	config.add_property(NodePath(".:position"))
	sync.replication_config = config
	entity.add_child(sync)
	world.add_child(entity)
	return entity


func _run() -> void:
	var server := ENetMultiplayerPeer.new()
	server.set_bind_ip("127.0.0.1")
	if server.create_server(0, 2) != OK:
		_finish(1)
		return
	var port := server.host.get_local_port()
	var host := _context("Server", server)
	var clients: Array[Node2D] = []
	for index in 2:
		var client := ENetMultiplayerPeer.new()
		if client.create_client("127.0.0.1", port) != OK:
			_finish(2)
			return
		clients.append(_context("Client%d" % index, client))
	var sync := host.get_node("Visibility") as Visibility
	for frame in 300:
		if apis[0].get_peers().size() == 2:
			break
		await process_frame
	if apis[0].get_peers().size() != 2 or sync.public_visibility:
		_finish(3)
		return
	var first := apis[1].get_unique_id()
	var second := apis[2].get_unique_id()
	if not sync.replace_viewers(PackedInt32Array([0, first, first])):
		_finish(4)
		return
	host.position = Vector2(12, 34)
	for frame in 180:
		if clients[0].position == host.position:
			break
		await process_frame
	if clients[0].position != host.position or clients[1].position != Vector2.ZERO:
		_finish(5)
		return
	var prior := host.position
	sync.replace_viewers(PackedInt32Array([second]))
	host.position = Vector2(56, 78)
	for frame in 180:
		if clients[1].position == host.position:
			break
		await process_frame
	for frame in 10:
		await process_frame
	if clients[1].position != host.position or clients[0].position != prior:
		_finish(6)
		return
	sync.replace_viewers(PackedInt32Array())
	if sync.get_visibility_for(first) or sync.get_visibility_for(second):
		_finish(7)
		return
	print("CERTAEL_VISIBILITY_OK")
	_finish(0)


func _finish(code: int) -> void:
	for api in apis:
		api.multiplayer_peer.close()
	quit(code)
