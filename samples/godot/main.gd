extends Node

# Offline API example. A real game receives the challenge and verified binding
# from its server and sends the resulting envelope back over its game transport.
func _ready() -> void:
	if not ClassDB.class_exists("CertaelNative") or not Certael.initialize():
		_fail("GDExtension initialization")
		return
	var public_key := Certael.create_session_public_key()
	if public_key.size() != 32 or not Certael.initialize():
		_fail("session initialization")
		return
	var same_key := Certael.create_session_public_key()
	if same_key != public_key:
		_fail("session reuse")
		return
	var ticket := "sample-ticket-01".to_utf8_buffer()
	var challenge := "sample-challenge".to_utf8_buffer()
	var proof := Certael.sign_redemption(ticket, challenge)
	if proof.size() != 64:
		_fail("redemption call")
		return
	var binding := {
		"session_id": "sample-session", "game_id": "sample-game",
		"environment_id": "local", "match_id": "sample-match", "build_id": "sample-build",
		"binding_digest": "offline fixture".sha256_buffer(),
		"expires_at_unix": int(Time.get_unix_time_from_system()) + 60,
		"initial_sequence": 1,
	}
	if not Certael.activate_session(binding):
		_fail("session activation")
		return
	var envelope := Certael.authorize_action(
		"inventory.craft", "example.Craft.v1", 1, PackedByteArray([8, 1]))
	if envelope.is_empty():
		_fail("action envelope")
		return
	print("CERTAEL_GODOT_OK ", Engine.get_version_info().string, " bytes=", envelope.size())
	get_tree().quit()

func _fail(step: String) -> void:
	push_error("Certael sample failed at " + step)
	get_tree().quit(1)
