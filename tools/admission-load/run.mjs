// Runs only against an ephemeral Redis container on loopback. The SDK owns the
// admission script. This benchmark supplies synthetic, already verified digests.
import { execFileSync, spawnSync } from "node:child_process";
import { createHash, randomUUID } from "node:crypto";
import { availableParallelism, cpus } from "node:os";
import { setTimeout as delay } from "node:timers/promises";
import { createClient } from "@redis/client";
import { RedisAdmissionStore } from "../../server-sdk/typescript/dist/index.js";

const [sessions = 100000, rounds = 3, batch = 256] = process.argv.slice(2).map(Number);
for (const [value, max] of [[sessions, 100000], [rounds, 100], [batch, 2048]]) {
  if (!Number.isSafeInteger(value) || value < 1 || value > max) throw Error("Invalid dimensions");
}
const docker = (...args) => execFileSync("docker", args, { encoding: "utf8", timeout: 120000 }).trim();
const id = docker("run", "--rm", "-d", "-p", "127.0.0.1::6379", "redis:8-alpine",
  "redis-server", "--save", "", "--appendonly", "no");
let client;
try {
  const port = Number(docker("port", id, "6379/tcp").split(":").at(-1));
  // docker run returns before Redis accepts connections. Retry only the
  // readiness probe. Keep the benchmark and all its assertions unchanged.
  for (let attempt = 1; ; ++attempt) {
    const probe = spawnSync("docker", ["exec", id, "redis-cli", "PING"], {
      encoding: "utf8", timeout: 3000,
    });
    if (probe.error) throw probe.error;
    if (probe.status === 0 && probe.stdout.trim() === "PONG") break;
    if (attempt === 30) throw Error("Redis failed to become ready: " + (probe.stderr || probe.stdout).trim());
    await delay(200);
  }
  client = createClient({ socket: { host: "127.0.0.1", port, reconnectStrategy: false } });
  client.on("error", err => console.error(err.message));
  await client.connect();
  const store = new RedisAdmissionStore(client, "load", 3600);
  const digest = (i, step) => step ? createHash("sha256").update(i + ":" + step).digest("hex") : "0".repeat(64);
  const measurements = [];
  for (let step = 1; step <= rounds; ++step) {
    const start = performance.now();
    for (let base = 0; base < sessions; base += batch) {
      await Promise.all(Array.from({ length: Math.min(batch, sessions - base) }, async (_, offset) => {
        const i = base + offset;
        const result = await store.reserve("load-" + i, randomUUID(), BigInt(step), undefined, {
          initialSequence: 1n, previousDigest: digest(i, step - 1), signedDigest: digest(i, step)
        });
        if (result !== "reserved") throw Error("Unexpected admission outcome " + result);
      }));
    }
    const seconds = (performance.now() - start) / 1000;
    const keys = await client.dbSize();
    if (keys !== sessions) throw Error("Session count changed during test");
    measurements.push({ step, keys, seconds, admissionsPerSecond: Math.round(sessions / seconds) });
  }
  console.log(JSON.stringify({ recordedAt: new Date(), cpu: cpus()[0].model, parallelism: availableParallelism(),
    node: process.version, redisImage: docker("inspect", "--format", "{{.Image}}", id),
    sessions, rounds, batch, measurements, accepted: sessions * rounds,
    scope: "Single-node TypeScript SDK to Redis with synthetic verified digests. Excludes network clients, signature verification, API, durable recording, failover and soak."
  }, null, 2));
} finally {
  if (client?.isOpen) client.destroy();
  docker("rm", "-f", id);
}
