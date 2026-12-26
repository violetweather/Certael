extends Node

const BASE := "http://127.0.0.1:5078/"
var http := HTTPRequest.new()
var token := ""
var busy := true
var last_reason := ""
var status := Label.new()
var board := Label.new()
var stats := Label.new()
var controls := HBoxContainer.new()
var smoke := "--smoke" in OS.get_cmdline_user_args()

func label(container: Control, node: Label, title: String, size: int, color: String) -> void:
	node.text = title
	node.add_theme_font_size_override("font_size", size)
	node.add_theme_color_override("font_color", Color(color))
	node.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	container.add_child(node)

func _ready() -> void:
	RenderingServer.set_default_clear_color(Color("10111b"))
	var center := CenterContainer.new()
	add_child(center)
	center.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var column := VBoxContainer.new()
	column.add_theme_constant_override("separation", 16)
	center.add_child(column)
	label(column, Label.new(), "Relay", 34, "ffffff")
	label(column, Label.new(), "Collect crystals or strike a nearby rival. First to five wins.", 16, "bfc6d7")
	label(column, board, "", 34, "74dcff")
	label(column, stats, "", 18, "ffffff")
	controls.alignment = BoxContainer.ALIGNMENT_CENTER
	column.add_child(controls)
	for title in ["← Left", "Right →", "Strike", "Shield · 1 coin"]:
		var button := Button.new()
		button.text = title
		button.custom_minimum_size = Vector2(125, 48)
		button.pressed.connect(move.bind(controls.get_child_count() + 1))
		controls.add_child(button)
	label(column, status, "Connecting…", 16, "b6a8ff")
	add_child(http)
	http.timeout = 4
	http.max_redirects = 0
	if not Certael.initialize():
		return fail("Native add-on unavailable")
	var key := Certael.create_session_public_key()
	var offer := await post("join", {"key": Marshalls.raw_to_base64(key)})
	if not offer.has("ticket"):
		return fail("Start a fresh local match")
	var id := str(offer.ticket).replace("-", "").hex_decode()
	var signature := Certael.sign_redemption(id, Marshalls.base64_to_raw(offer.challenge))
	var start := await post("start", {"ticket": offer.ticket, "signature": Marshalls.raw_to_base64(signature)})
	if not start.has("session") or not Certael.activate_session({
		"session_id": start.session, "game_id": "arena", "environment_id": "dev",
		"match_id": "round", "build_id": "demo", "expires_at_unix": int(start.expires),
		"binding_digest": Marshalls.base64_to_raw(start.digest), "initial_sequence": 1}):
		return fail("Could not activate session")
	token = start.token
	if "--agent" in OS.get_cmdline_user_args() and not await admit():
		return fail("Agent admission failed " + Certael.agent_last_error())
	busy = false
	if smoke:
		await exercise()
		return
	while not token.is_empty():
		if not busy:
			await move(0)
		await get_tree().create_timer(0.35).timeout

func fail(reason: String) -> void:
	token = ""
	status.text = reason
	printerr(reason)
	if smoke:
		get_tree().quit(1)

func post(route: String, payload: Dictionary, expected := 200) -> Dictionary:
	if http.request(BASE + route, ["Content-Type: application/json"], HTTPClient.METHOD_POST, JSON.stringify(payload)) != OK:
		return {}
	var reply: Array = await http.request_completed
	if reply[0] != HTTPRequest.RESULT_SUCCESS or reply[1] != expected:
		printerr("Unexpected response ", route, " ", reply[1])
		return {}
	var value = JSON.parse_string(reply[3].get_string_from_utf8())
	return value if value is Dictionary else {}

func action(code: int) -> Dictionary:
	var envelope := Certael.authorize_action("arena.turn", "arena.Move.v1", 1, PackedByteArray([code]))
	return {"token": token, "envelope": Marshalls.raw_to_base64(envelope)}

func move(code: int) -> void:
	if busy or token.is_empty():
		return
	busy = true
	var data := await post("play", action(code) if code else {"token": token})
	if not data.has("cell"):
		return fail("Match ended. Restart the host and both players.")
	var tiles := PackedStringArray()
	for i in range(9):
		tiles.append("▲" if data.cell == i else "▼" if data.other == i else "◆" if data.gem == i else "·")
	board.text = "    ".join(tiles)
	stats.text = "You ▲     Score %d / 5      Coins %d      Shield %d" % [data.score, data.coins, data.shields]
	if code:
		last_reason = str(data.reason).replace("_", " ").capitalize()
	status.text = "Waiting for the second player" if data.joined < 2 else last_reason
	if data.result != "":
		status.text = "You won!" if data.result == "WIN" else "Rival won"
		token = ""
	busy = false

func exercise() -> void:
	var snapshot: Dictionary
	for attempt in range(60):
		snapshot = await post("play", {"token": token})
		if snapshot.get("joined") == 2:
			break
		await get_tree().create_timer(0.1).timeout
	if snapshot.get("joined") != 2 or snapshot.other != -1:
		return fail("Expected two players and a hidden rival")
	var direction := 2 if snapshot.cell == 0 else 1
	var denied := await post("play", action(3))
	if denied.get("reason") != "OUT_OF_REACH":
		return fail("Range check failed")
	var command := action(direction)
	var accepted := await post("play", command)
	if accepted.get("reason") != "ACCEPTED":
		return fail("Valid movement failed")
	var duplicate := await post("play", command, 409)
	if not duplicate.has("reason"):
		return fail("Duplicate was not rejected")
	var after := await post("play", {"token": token})
	if after.get("cell") != accepted.cell:
		return fail("Move was applied twice")
	if "--agent" in OS.get_cmdline_user_args():
		Certael.shutdown_agent()
	print("RELAY_OK ", accepted.cell, " ", duplicate.reason)
	get_tree().quit()

func admit() -> bool:
	if not Certael.connect_agent():
		return false
	var hello := Certael.agent_hello()
	var bundle := await post("hello", {"token": token, "build": hello.build_id,
		"key": Marshalls.raw_to_base64(hello.agent_public_key)})
	if not bundle.has("policy") or not Certael.bind_agent_launch(
		Marshalls.base64_to_raw(bundle.policy), Marshalls.base64_to_raw(bundle.grant),
		Marshalls.base64_to_raw(bundle.manifest)):
		return false
	var thread := Thread.new()
	if thread.start(Certael.exchange_agent_challenge.bind(Marshalls.base64_to_raw(bundle.challenge))) != OK:
		return false
	while thread.is_alive():
		await get_tree().process_frame
	var report: PackedByteArray = thread.wait_to_finish()
	if report.is_empty():
		return false
	var admission := await post("report", {"token": token, "report": Marshalls.raw_to_base64(report)})
	if admission.get("accepted") != true:
		return false
	print("RELAY_AGENT_OK")
	return true
