// Conformance tests for the web runtime. Run with: node --test "engines/web/*.test.mjs"
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { webcrypto, createHash } from "node:crypto";

globalThis.crypto ??= webcrypto;
await import("./certael-web.js");
const { CertaelWeb } = globalThis;

const vector = Object.fromEntries(readFileSync(new URL("../../protocol/vectors/action-envelope-v1.txt", import.meta.url), "utf8")
  .trim().split(/\r?\n/).map(line => line.trim().split("=")));
const hex = bytes => Buffer.from(bytes).toString("hex");

function vectorEnvelope() {
  return {
    protocolMajor: 1, protocolMinor: 0, sessionId: "session", sequence: 9n,
    actionId: Uint8Array.from(Buffer.from("00112233445566778899aabbccddeeff", "hex")),
    actionType: "inventory.craft", requestSchema: "example.Craft.v1", schemaVersion: 1,
    sessionBindingDigest: new Uint8Array(32).fill(7), clientMonotonicMicros: 123456n,
    payload: Uint8Array.from([1, 2, 3]), previousActionDigest: new Uint8Array(32),
    possessionProof: new Uint8Array(64),
  };
}

test("matches the Rust golden vector", () => {
  assert.equal(hex(CertaelWeb._signedBytes(vectorEnvelope())), vector.signed);
  assert.equal(hex(CertaelWeb._encodeEnvelope(vectorEnvelope())), vector.envelope);
});

test("signs actions that verify with the session key and chain digests", async () => {
  const client = await CertaelWeb.createClient();
  client.activateSession({ sessionId: "session-1", gameId: "arena", environmentId: "prod", matchId: "m1",
    buildId: "b1", expiresAtUnix: Math.floor(Date.now() / 1000) + 600,
    bindingDigest: new Uint8Array(32).fill(9), initialSequence: 5 });
  const first = await client.authorizeAction("inventory.craft", "example.Craft.v1", 1, Uint8Array.from([1]));
  const second = await client.authorizeAction("inventory.craft", "example.Craft.v1", 1, Uint8Array.from([2]));
  // Proof is the last 64 bytes; the signed bytes precede the 2-byte field-13 header.
  const publicKey = await crypto.subtle.importKey("raw", client.publicKey, { name: "Ed25519" }, false, ["verify"]);
  for (const envelope of [first, second]) {
    const signed = envelope.subarray(0, envelope.length - 66);
    const proof = envelope.subarray(envelope.length - 64);
    const message = Buffer.concat([Buffer.from("certael.action.v1\0"), signed]);
    assert.ok(await crypto.subtle.verify({ name: "Ed25519" }, publicKey, proof, message));
  }
  const firstSigned = first.subarray(0, first.length - 66);
  const expectedPrevious = createHash("sha256").update(firstSigned).digest();
  const secondSigned = second.subarray(0, second.length - 66);
  // Field 12 (previous digest) is the last 32 bytes of the signed section.
  assert.equal(hex(secondSigned.subarray(secondSigned.length - 32)), hex(expectedPrevious));
});

test("rejects inactive sessions and invalid identifiers", async () => {
  const client = await CertaelWeb.createClient();
  await assert.rejects(client.authorizeAction("a", "b", 1, new Uint8Array()), /SESSION_INACTIVE/);
  client.activateSession({ sessionId: "s", gameId: "g", environmentId: "e", matchId: "m", buildId: "b",
    expiresAtUnix: Math.floor(Date.now() / 1000) + 60, bindingDigest: new Uint8Array(32).fill(1) });
  await assert.rejects(client.authorizeAction("bad/type", "b", 1, new Uint8Array()), /INVALID_ARGUMENT/);
});

test("engine packages include the tested WebCrypto runtime", () => {
  const source = readFileSync(new URL("./certael-web.js", import.meta.url), "utf8");
  for (const path of ["../godot/addons/certael/web/certael-web.js", "../unity/Runtime/Plugins/WebGL/certael-web.jspre"]) {
    assert.equal(readFileSync(new URL(path, import.meta.url), "utf8"), source);
  }
});

test("Godot reuses a single public key even for concurrent calls", async () => {
  const script = readFileSync(new URL("../godot/addons/certael/certael_client.gd", import.meta.url), "utf8");
  const shim = script.split('const WEB_SHIM := """')[1].split('"""')[0];
  const bridge = {};
  Function("globalThis", "CertaelWeb", shim)(bridge, CertaelWeb);
  const key = () => new Promise((resolve, reject) =>
    bridge.CertaelGodot.create((ok, value) => ok ? resolve(value) : reject(Error(value))));
  const [first, second] = await Promise.all([key(), key()]);
  assert.equal(Buffer.from(first, "base64").length, 32);
  assert.equal(second, first);
  assert.equal(await key(), first);
});
