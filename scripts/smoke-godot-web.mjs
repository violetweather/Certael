// Use the same pinned Chromium as the console tests. Only serve the staged export.
import { createRequire } from "node:module";
import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import { extname, join } from "node:path";

const { chromium } = createRequire(new URL("../console/package.json", import.meta.url))("@playwright/test");
const directory = process.argv[2];
if (!directory) throw Error("Expected a Godot web export directory");
const types = { ".html": "text/html", ".js": "text/javascript", ".wasm": "application/wasm", ".png": "image/png" };
const server = createServer(async (req, res) => {
  const name = new URL(req.url, "http://localhost").pathname.slice(1);
  if (!/^[\w-]+(?:\.[\w-]+)+$/.test(name)) return res.writeHead(404).end();
  try {
    const bytes = await readFile(join(directory, name));
    res.writeHead(200, { "Content-Type": types[extname(name)] ?? "application/octet-stream" }).end(bytes);
  } catch {
    res.writeHead(404).end();
  }
});
await new Promise((resolve, reject) => server.once("error", reject).listen(0, "127.0.0.1", resolve));
let browser;
try {
  browser = await chromium.launch({ args: ["--enable-unsafe-swiftshader"] });
  const page = await browser.newPage();
  const failures = [];
  page.on("pageerror", error => failures.push(error.message));
  page.on("console", message => {
    console.log(message.text());
    if (message.text().includes("ERROR:")) failures.push(message.text());
  });
  const success = page.waitForEvent("console", {
    predicate: msg => /CERTAEL_GODOT_OK .*bytes=[1-9]/.test(msg.text()), timeout: 60000,
  });
  await Promise.all([success, page.goto("http://127.0.0.1:" + server.address().port + "/index.html")]);
  if (failures.length) throw Error(failures.join("\n"));
} finally {
  await browser?.close();
  server.close();
}
