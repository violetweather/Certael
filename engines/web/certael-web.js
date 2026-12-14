/*
 * Certael web client runtime (protocol 1).
 *
 * Builds the same canonical, signed action envelopes as the native runtime, using
 * the browser's WebCrypto Ed25519 and SHA-256. The private key is generated as a
 * non-extractable CryptoKey and never leaves the browser's key store.
 *
 * The browser is fully under the player's control. These envelopes only prove that
 * a request came from the session key; the authoritative server still decides.
 *
 * Exposes globalThis.CertaelWeb for Godot (JavaScriptBridge) and Unity (.jslib).
 */
(function (root) {
  "use strict";

  var PROTOCOL_MAJOR = 1;
  var PROTOCOL_MINOR = 0;
  var MAXIMUM_PAYLOAD = 64 * 1024;
  var MAXIMUM_IDENTIFIER = 128;
  var encoder = new TextEncoder();
  var ACTION_DOMAIN = encoder.encode("certael.action.v1\0");
  var REDEEM_DOMAIN = encoder.encode("certael.redeem.v1\0");

  function subtle() {
    var crypto = root.crypto;
    if (!crypto || !crypto.subtle) throw new Error("CERTAEL_WEBCRYPTO_UNAVAILABLE");
    return crypto.subtle;
  }

  function validIdentifier(value) {
    if (typeof value !== "string" || value.length === 0 || value.length > MAXIMUM_IDENTIFIER) return false;
    return /^[A-Za-z0-9._-]+$/.test(value);
  }

  function concat(parts) {
    var length = 0;
    for (var i = 0; i < parts.length; i++) length += parts[i].length;
    var out = new Uint8Array(length);
    var offset = 0;
    for (var j = 0; j < parts.length; j++) { out.set(parts[j], offset); offset += parts[j].length; }
    return out;
  }

  // Unsigned LEB128 varint for values up to 2^64 - 1 (BigInt input).
  function varint(value) {
    var bytes = [];
    var v = BigInt(value);
    if (v < 0n || v > 0xffffffffffffffffn) throw new Error("CERTAEL_VARINT_RANGE");
    while (v >= 0x80n) { bytes.push(Number((v & 0x7fn) | 0x80n)); v >>= 7n; }
    bytes.push(Number(v));
    return Uint8Array.from(bytes);
  }

  function fieldVarint(field, value) { return concat([varint(BigInt(field) << 3n), varint(value)]); }

  function fieldBytes(field, value) {
    return concat([varint((BigInt(field) << 3n) | 2n), varint(BigInt(value.length)), value]);
  }

  /** Fields 1-12 of the canonical envelope (the bytes covered by the proof). */
  function signedBytes(e) {
    if (e.protocolMajor !== PROTOCOL_MAJOR || e.protocolMinor > PROTOCOL_MINOR
        || !validIdentifier(e.sessionId) || !validIdentifier(e.actionType) || !validIdentifier(e.requestSchema)
        || !(e.schemaVersion >= 1 && e.schemaVersion <= 0xffffffff) || BigInt(e.clientMonotonicMicros) < 0n
        || e.payload.length > MAXIMUM_PAYLOAD || e.actionId.length !== 16
        || e.sessionBindingDigest.length !== 32 || e.previousActionDigest.length !== 32)
      throw new Error("CERTAEL_INVALID_ENVELOPE");
    return concat([
      fieldVarint(1, e.protocolMajor),
      fieldVarint(2, e.protocolMinor),
      fieldBytes(3, encoder.encode(e.sessionId)),
      fieldVarint(4, e.sequence),
      fieldBytes(5, e.actionId),
      fieldBytes(6, encoder.encode(e.actionType)),
      fieldBytes(7, encoder.encode(e.requestSchema)),
      fieldVarint(8, e.schemaVersion),
      fieldBytes(9, e.sessionBindingDigest),
      fieldVarint(10, e.clientMonotonicMicros),
      fieldBytes(11, e.payload),
      fieldBytes(12, e.previousActionDigest)
    ]);
  }

  function encodeEnvelope(e) {
    if (e.possessionProof.length !== 64) throw new Error("CERTAEL_INVALID_ENVELOPE");
    return concat([signedBytes(e), fieldBytes(13, e.possessionProof)]);
  }

  function uuidBytes() {
    var id = new Uint8Array(16);
    root.crypto.getRandomValues(id);
    id[6] = (id[6] & 0x0f) | 0x40; // version 4
    id[8] = (id[8] & 0x3f) | 0x80; // RFC 4122 variant
    return id;
  }

  function monotonicMicros() {
    var now = root.performance && root.performance.now ? root.performance.now() : Date.now();
    var origin = root.performance && root.performance.timeOrigin ? root.performance.timeOrigin : 0;
    return BigInt(Math.floor((origin + now) * 1000));
  }

  function toBytes(value, name) {
    if (value instanceof Uint8Array) return value;
    if (value instanceof ArrayBuffer) return new Uint8Array(value);
    if (Array.isArray(value)) return Uint8Array.from(value);
    throw new Error("CERTAEL_INVALID_" + name);
  }

  function Client(keyPair, publicKey) {
    this._keys = keyPair;
    this.publicKey = publicKey;
    this._binding = null;
    this._sequence = 0n;
    this._previous = new Uint8Array(32);
    this._queue = Promise.resolve();
  }

  Client.prototype.signRedemption = async function (ticketId, challenge) {
    ticketId = toBytes(ticketId, "TICKET_ID");
    challenge = toBytes(challenge, "CHALLENGE");
    if (ticketId.length !== 16 || challenge.length < 16 || challenge.length > 256)
      throw new Error("CERTAEL_INVALID_ARGUMENT");
    var length = new Uint8Array(8);
    new DataView(length.buffer).setBigUint64(0, BigInt(challenge.length), false);
    var message = concat([REDEEM_DOMAIN, ticketId, length, challenge]);
    return new Uint8Array(await subtle().sign({ name: "Ed25519" }, this._keys.privateKey, message));
  };

  /** binding: { sessionId, gameId, environmentId, matchId, buildId, expiresAtUnix, bindingDigest, initialSequence } */
  Client.prototype.activateSession = function (binding) {
    var digest = toBytes(binding.bindingDigest, "BINDING_DIGEST");
    if (!binding.sessionId || !binding.gameId || !binding.environmentId || !binding.matchId || !binding.buildId
        || digest.length !== 32 || digest.every(function (b) { return b === 0; }))
      throw new Error("CERTAEL_INVALID_ARGUMENT");
    if (Number(binding.expiresAtUnix) <= Math.floor(Date.now() / 1000)) throw new Error("CERTAEL_SESSION_EXPIRED");
    this._binding = {
      sessionId: String(binding.sessionId),
      expiresAtUnix: Number(binding.expiresAtUnix),
      bindingDigest: Uint8Array.from(digest)
    };
    this._sequence = BigInt(binding.initialSequence || 0);
    this._previous = new Uint8Array(32);
    return true;
  };

  /** Returns a Promise of the canonical envelope bytes. Calls are serialized in order. */
  Client.prototype.authorizeAction = function (actionType, requestSchema, schemaVersion, payload) {
    var self = this;
    var run = async function () {
      var bytes = toBytes(payload, "PAYLOAD");
      var binding = self._binding;
      if (!binding) throw new Error("CERTAEL_SESSION_INACTIVE");
      if (binding.expiresAtUnix <= Math.floor(Date.now() / 1000)) throw new Error("CERTAEL_SESSION_EXPIRED");
      if (!validIdentifier(actionType) || !validIdentifier(requestSchema) || !(schemaVersion >= 1))
        throw new Error("CERTAEL_INVALID_ARGUMENT");
      if (bytes.length > MAXIMUM_PAYLOAD) throw new Error("CERTAEL_PAYLOAD_TOO_LARGE");
      var sequence = self._sequence;
      if (sequence >= 0xffffffffffffffffn) throw new Error("CERTAEL_SEQUENCE_EXHAUSTED");
      self._sequence = sequence + 1n;
      var envelope = {
        protocolMajor: PROTOCOL_MAJOR, protocolMinor: PROTOCOL_MINOR, sessionId: binding.sessionId,
        sequence: sequence, actionId: uuidBytes(), actionType: actionType, requestSchema: requestSchema,
        schemaVersion: schemaVersion, sessionBindingDigest: binding.bindingDigest,
        clientMonotonicMicros: monotonicMicros(), payload: bytes, previousActionDigest: self._previous,
        possessionProof: new Uint8Array(64)
      };
      var signed = signedBytes(envelope);
      envelope.possessionProof = new Uint8Array(await subtle().sign({ name: "Ed25519" },
        self._keys.privateKey, concat([ACTION_DOMAIN, signed])));
      self._previous = new Uint8Array(await subtle().digest("SHA-256", signed));
      return encodeEnvelope(envelope);
    };
    var result = this._queue.then(run, run);
    this._queue = result.then(function () {}, function () {});
    return result;
  };

  async function createClient() {
    var keys = await subtle().generateKey({ name: "Ed25519" }, false, ["sign", "verify"]);
    var publicKey = new Uint8Array(await subtle().exportKey("raw", keys.publicKey));
    if (publicKey.length !== 32) throw new Error("CERTAEL_WEBCRYPTO_UNAVAILABLE");
    return new Client(keys, publicKey);
  }

  function base64(bytes) {
    var text = "";
    for (var i = 0; i < bytes.length; i++) text += String.fromCharCode(bytes[i]);
    return root.btoa(text);
  }

  function fromBase64(text) {
    var binary = root.atob(text || "");
    var out = new Uint8Array(binary.length);
    for (var i = 0; i < binary.length; i++) out[i] = binary.charCodeAt(i);
    return out;
  }

  root.CertaelWeb = {
    protocolMajor: PROTOCOL_MAJOR,
    createClient: createClient,
    base64: base64,
    fromBase64: fromBase64,
    // Exposed for conformance tests only.
    _signedBytes: signedBytes,
    _encodeEnvelope: encodeEnvelope
  };
})(typeof globalThis !== "undefined" ? globalThis : this);
