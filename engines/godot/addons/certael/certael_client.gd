extends Node

signal session_ready(session_id: String)
signal session_failed(public_reason: String)
signal agent_health_changed(state: String, public_reason: String)
signal _web_result(id: int, ok: bool, value: String)

## Web exports load the JavaScript runtime from here. Add "addons/certael/web/*.js"
## to the export preset's non-resource include filter.
const WEB_RUNTIME_PATH := "res://addons/certael/web/certael-web.js"
const WEB_SHIM := """
globalThis.CertaelGodot = (function () {
  var client = null;
  var creating = null;
  function fail(cb) { return function (e) { cb(false, String((e && e.message) || e)); }; }
  return {
    create: function (cb) {
      // Mirror native initialize(): reading the public key never replaces a live session.
      if (!creating) {
        creating = Promise.resolve().then(function () { return CertaelWeb.createClient(); });
      }
      creating.then(function (c) {
        client = c;
        cb(true, CertaelWeb.base64(c.publicKey));
      }, function (err) { creating = null; fail(cb)(err); });
    },
    signRedemption: function (ticketId, challenge, cb) {
      if (!client) { cb(false, 'CERTAEL_NOT_INITIALIZED'); return; }
      client.signRedemption(CertaelWeb.fromBase64(ticketId), CertaelWeb.fromBase64(challenge))
        .then(function (s) { cb(true, CertaelWeb.base64(s)); }, fail(cb));
    },
    activate: function (json) {
      try {
        var b = JSON.parse(json);
        b.bindingDigest = CertaelWeb.fromBase64(b.bindingDigest);
        return client && client.activateSession(b) ? '' : 'CERTAEL_NOT_INITIALIZED';
      } catch (e) { return String((e && e.message) || e); }
    },
    authorize: function (type, schema, version, payload, cb) {
      if (!client) { cb(false, 'CERTAEL_NOT_INITIALIZED'); return; }
      client.authorizeAction(type, schema, version, CertaelWeb.fromBase64(payload))
        .then(function (e) { cb(true, CertaelWeb.base64(e)); }, fail(cb));
    }
  };
})();
"""

var _native: Object
var _web_shim = null  # JavaScriptObject on web exports
var _web_pending := {}
var _web_next_id := 1

func is_web() -> bool:
	return OS.has_feature("web")

func initialize() -> bool:
	# Keep one native channel owner for the lifetime of this client. Replacing a
	# live RefCounted instance closes its inherited Agent pipe.
	if _native != null or _web_shim != null:
		return true
	if is_web():
		return _initialize_web()
	if not ClassDB.class_exists("CertaelNative"):
		push_error("Certael native GDExtension is missing for this export platform")
		return false
	_native = ClassDB.instantiate("CertaelNative")
	return _native.initialize()

func _initialize_web() -> bool:
	var source := FileAccess.get_file_as_string(WEB_RUNTIME_PATH)
	if source.is_empty():
		push_error("Certael web runtime is missing; include addons/certael/web/*.js in the web export")
		return false
	JavaScriptBridge.eval(source, true)
	JavaScriptBridge.eval(WEB_SHIM, true)
	_web_shim = JavaScriptBridge.get_interface("CertaelGodot")
	return _web_shim != null

func create_session_public_key() -> PackedByteArray:
	if is_web():
		push_error("Use create_session_public_key_async on web exports")
		return PackedByteArray()
	assert(_native != null, "Call initialize first")
	return _native.create_session_public_key()

func sign_redemption(ticket_id: PackedByteArray, challenge: PackedByteArray) -> PackedByteArray:
	if is_web():
		push_error("Use sign_redemption_async on web exports")
		return PackedByteArray()
	assert(_native != null, "Call initialize first")
	return _native.sign_redemption(ticket_id, challenge)

func activate_session(verified_binding: Dictionary) -> bool:
	if is_web():
		if _web_shim == null:
			return false
		var binding := verified_binding.duplicate()
		binding["bindingDigest"] = Marshalls.raw_to_base64(verified_binding.get("binding_digest", PackedByteArray()))
		binding["sessionId"] = verified_binding.get("session_id", "")
		binding["gameId"] = verified_binding.get("game_id", "")
		binding["environmentId"] = verified_binding.get("environment_id", "")
		binding["matchId"] = verified_binding.get("match_id", "")
		binding["buildId"] = verified_binding.get("build_id", "")
		binding["expiresAtUnix"] = verified_binding.get("expires_at_unix", 0)
		binding["initialSequence"] = str(verified_binding.get("initial_sequence", 0))
		binding.erase("binding_digest")
		var error: String = str(_web_shim.activate(JSON.stringify(binding)))
		if not error.is_empty():
			push_error("Certael rejected the session binding: " + error)
		return error.is_empty()
	assert(_native != null, "Call initialize first")
	return _native.activate_session(verified_binding)

## Returns a replay-resistant envelope containing untrusted player intent.
## The authoritative game server must validate and perform the action.
func authorize_action(action_type: String, request_schema: String, schema_version: int, payload: PackedByteArray) -> PackedByteArray:
	if is_web():
		push_error("Use authorize_action_async on web exports")
		return PackedByteArray()
	assert(_native != null, "Call initialize first")
	return _native.authorize_action(action_type, request_schema, schema_version, payload)

## Portable versions of the calls above. They return immediately on native
## platforms and wait for WebCrypto on web exports: use them with await.
func create_session_public_key_async() -> PackedByteArray:
	if not is_web():
		return create_session_public_key()
	return await _web_bytes("create", [])

func sign_redemption_async(ticket_id: PackedByteArray, challenge: PackedByteArray) -> PackedByteArray:
	if not is_web():
		return sign_redemption(ticket_id, challenge)
	return await _web_bytes("signRedemption", [Marshalls.raw_to_base64(ticket_id), Marshalls.raw_to_base64(challenge)])

func authorize_action_async(action_type: String, request_schema: String, schema_version: int,
		payload: PackedByteArray) -> PackedByteArray:
	if not is_web():
		return authorize_action(action_type, request_schema, schema_version, payload)
	return await _web_bytes("authorize", [action_type, request_schema, schema_version, Marshalls.raw_to_base64(payload)])

func _web_bytes(method: String, arguments: Array) -> PackedByteArray:
	if _web_shim == null:
		push_error("Call initialize first")
		return PackedByteArray()
	var id := _web_next_id
	_web_next_id += 1
	var callback = JavaScriptBridge.create_callback(_on_web_result.bind(id))
	_web_pending[id] = callback
	# JavaScriptObject forwards every method name to JS, including Object.callv.
	match method:
		"create":
			_web_shim.create(callback)
		"signRedemption":
			_web_shim.signRedemption(arguments[0], arguments[1], callback)
		"authorize":
			_web_shim.authorize(arguments[0], arguments[1], arguments[2], arguments[3], callback)
		_:
			_web_pending.erase(id)
			push_error("Unknown Certael web operation")
			return PackedByteArray()
	while true:
		var result: Array = await _web_result
		if result[0] == id:
			if not result[1]:
				push_error("Certael web runtime: " + str(result[2]))
				return PackedByteArray()
			return Marshalls.base64_to_raw(str(result[2]))
	return PackedByteArray()

func _on_web_result(arguments: Array, id: int) -> void:
	_web_pending.erase(id)
	var ok: bool = arguments.size() > 0 and bool(arguments[0])
	var value: String = str(arguments[1]) if arguments.size() > 1 else ""
	_web_result.emit(id, ok, value)

## Connects to the private channel inherited from Certael Agent and validates its
## canonical hello. The game must have been started by the Agent. Always false on
## web and mobile exports, which have no Agent.
func connect_agent(probe_path: String = "") -> bool:
	if _native == null:
		return false
	var connected: bool = _native.agent_connect(probe_path)
	agent_health_changed.emit(agent_state(), agent_last_error())
	return connected

## Returns protocol_version, agent_version, agent_public_key, build_id, and
## executable_sha256. Returns an empty Dictionary while disconnected.
func agent_hello() -> Dictionary:
	if _native == null:
		return {}
	return _native.agent_get_hello()

## Sends the exact signed policy, server-bound launch grant, and whole-build
## manifest returned by the authoritative server. Never construct them here.
func bind_agent_launch(signed_policy: PackedByteArray, signed_grant: PackedByteArray,
		signed_build_manifest: PackedByteArray) -> bool:
	if _native == null:
		return false
	var bound: bool = _native.agent_bind_launch_bundle(signed_policy, signed_grant,
		signed_build_manifest)
	agent_health_changed.emit(agent_state(), agent_last_error())
	return bound

## Sends one canonical server challenge and blocks until the Agent returns its
## signed integrity report. Call from a WorkerThreadPool task, not the main thread.
func exchange_agent_challenge(canonical_challenge: PackedByteArray) -> PackedByteArray:
	if _native == null:
		return PackedByteArray()
	var report: PackedByteArray = _native.agent_exchange_challenge(canonical_challenge)
	call_deferred("_emit_agent_health")
	return report

## Relays the exact signed revocation returned by the authoritative server.
func revoke_agent_session(signed_revocation: PackedByteArray) -> bool:
	return _native != null and _native.agent_send_revocation(signed_revocation)

func _emit_agent_health() -> void:
	agent_health_changed.emit(agent_state(), agent_last_error())

## Requests an orderly Agent shutdown and closes the inherited channel.
func shutdown_agent() -> void:
	if _native == null:
		return
	_native.agent_shutdown()
	agent_health_changed.emit(agent_state(), agent_last_error())

## Closes only the game-side channel; it does not request Agent shutdown.
func disconnect_agent() -> void:
	if _native == null:
		return
	_native.agent_disconnect()
	agent_health_changed.emit(agent_state(), agent_last_error())

func agent_state() -> String:
	return "disconnected" if _native == null else _native.agent_get_state()

func agent_last_error() -> String:
	return "AGENT_NOT_CONNECTED" if _native == null else _native.agent_get_last_error()
