// Linux integration test. Stage the native addon, then exercise a real WebCrypto
// client, the TypeScript SDK, native verification and a private Redis instance.
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { copyFileSync, mkdtempSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { createNativeVerifier, handleAction, RedisAdmissionStore, sessionBindingDigest } from "../server-sdk/typescript/dist/index.js";
import "../engines/web/certael-web.js";

const dir = mkdtempSync(join(tmpdir(), "certael-chain-"));
const docker = (...args) => execFileSync("docker", args, { encoding: "utf8", timeout: 120000, stdio: "pipe" }).trim();
let container;
try {
  const nativePath = join(dir, "certael.node");
  copyFileSync("target/release/libcertael_node.so", nativePath);
  const verifier = createNativeVerifier({ nativePath, decodeRequest: payload => payload });
  container = docker("run", "-d", "--network", "none", "redis:8-alpine");
  const redis = (...args) => docker("exec", container, "redis-cli", "--raw", ...args);
  for (let i = 0; i < 50; i++) {
    try { if (redis("PING") === "PONG") break; } catch { /* starting */ }
    await delay(100);
  }
  assert.equal(redis("PING"), "PONG");
  const admission = new RedisAdmissionStore({
    eval: async (lua, options) => redis("EVAL", lua, String(options.keys.length), ...options.keys, ...options.arguments),
  }, "studio", 300, 3);
  const client = await globalThis.CertaelWeb.createClient();
  const session = {
    tenantId: "studio", environmentId: "local", sessionId: "sample", gameId: "arena",
    playerSubject: "player", serverId: "server", matchId: "match", buildId: "build",
    protectionProfileId: "default", signingKeyId: "sample", ephemeralPublicKey: client.publicKey,
    protocolMinimum: 1, protocolMaximum: 1, expiresAt: new Date(Date.now() + 120000),
    minimumSequence: 9007199254740993n, maximumSequence: 9007199254741000n,
  };
  const binding = { ...session, bindingDigest: sessionBindingDigest(session) };
  client.activateSession({ ...binding, initialSequence: session.minimumSequence, expiresAtUnix: +session.expiresAt / 1000 });
  const actions = await Promise.all([1, 2, 3, 4].map(n =>
    client.authorizeAction("move", "sample.Move.v1", 1, Uint8Array.of(n))));
  const applied = [];
  const submit = envelope => handleAction({
    envelope, sessionId: session.sessionId, sessions: { find: async () => binding }, verifier, admission,
    transactions: { begin: async () => ({
      state: {}, revision: 0n, stageResult: async () => {}, stageEvent: async () => {},
      commit: async () => 1n, rollback: async () => {},
    }) },
    execute: async action => {
      applied.push(action.request[0]);
      return { response: true, eventId: action.actionId, eventType: "move", schemaVersion: 1, payload: action.request };
    },
  });
  assert.equal((await submit(actions[1])).publicReason, "REPLAY");
  assert.equal((await submit(actions[0])).outcome, "accepted");
  assert.equal((await submit(actions[0])).publicReason, "DUPLICATE_ACTION");
  assert.equal((await submit(actions[2])).publicReason, "REPLAY");
  assert.equal((await submit(actions[1])).outcome, "accepted");
  assert.equal((await submit(actions[2])).outcome, "accepted");
  assert.equal((await submit(actions[3])).publicReason, "REPLAY");
  assert.deepEqual(applied, [1, 2, 3]);
  console.log("WebCrypto → native verifier → Redis passed");
} finally {
  if (container) docker("rm", "-f", container);
  rmSync(dir, { recursive: true });
}
