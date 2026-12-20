import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { runInNewContext } from "node:vm";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");

function resolve(tokens, registry) {
  const context = { webpackChunksteamui: registry };
  context.window = context;
  runInNewContext(read("loader/resolver.js"), context);
  return JSON.parse(context.__x4resolve(tokens));
}

test("ES modules cover every client CSS token without webpack", () => {
  const tokens = [...new Set([...read("src/client.css").matchAll(/\{\{([^}]+)\}\}/g)].map(m => m[1]))];
  assert.ok(tokens.includes("OuterFrame"));
  const map = resolve([...tokens, "Unknown"]);
  for (const token of tokens) {
    assert.ok(map[token].length, token);
    for (const name of map[token]) assert.match(name, /^-?[_a-zA-Z][\w-]*$/, token);
  }
  assert.notDeepEqual(map["MenuButton@AppButtonsContainer"], map["MenuButton@SuperNavMenu"]);
  assert.deepEqual(map.Unknown, []);
});

test("legacy webpack resolves live modules, siblings and composed classes", () => {
  const modules = [{ MenuButton: "nav extra", SuperNavMenu: "parent" }, { MenuButton: "app", Other: "value" }];
  const require = Object.assign(id => modules[id], { m: modules });
  const registry = [];
  registry.push = function (chunk) {
    chunk[2](require);
    return Array.prototype.push.call(this, chunk);
  };
  const result = resolve(["MenuButton", "MenuButton@SuperNavMenu", "Unknown"], registry);
  assert.deepEqual(result, { MenuButton: ["nav", "app"], "MenuButton@SuperNavMenu": ["nav"], Unknown: [] });
  assert.equal(registry.length, 0);
});

test("the shared window paints once, retries a failed request and evicts failed entries", async () => {
  const host = { __x4bm: {} };
  let requests = 0;
  const fetch = async () => {
    requests++;
    return requests < 4 ? new Response("", { status: 503 }) : new Response(".a{color:#0088ff;width:10px}");
  };
  runInNewContext(read("loader/recolor.js"), { window: host, fetch, URL, Blob });
  const sheet = "https://steamloopback.host/css/example.css";
  const load = host.__x4bm.overlay;
  const first = load(sheet);
  assert.equal(load(sheet), first);
  await assert.rejects(first, /503/);
  assert.equal(requests, 2);
  const url = await load(sheet);
  try {
    assert.equal(await load(sheet), url);
    assert.equal(requests, 4);
    const css = await (await globalThis.fetch(url)).text();
    assert.match(css, /\.a\{color:rgb\(/);
    assert.doesNotMatch(css, /width|#0088ff/);
  } finally {
    URL.revokeObjectURL(url);
  }
});

test("turning the theme off cancels pending startup work before the document exists", () => {
  const observers = new Set();
  const timers = new Set();
  class MutationObserver {
    observe() { observers.add(this); }
    disconnect() { observers.delete(this); }
  }
  const schedule = callback => { timers.add(callback); return callback; };
  const clear = callback => timers.delete(callback);
  const document = Object.assign(new EventTarget(), {
    createElement: () => ({ remove() {} }),
    getElementById: () => null,
    querySelector: () => null,
    querySelectorAll: () => [],
  });
  const window = { opener: { document, __x4bm: { cssUrl: "blob:client" } } };
  const context = {
    window, document, MutationObserver, AbortController,
    setInterval: schedule, setTimeout: schedule, clearInterval: clear, clearTimeout: clear,
  };
  runInNewContext(read("loader/recolor.js"), context);
  assert.ok(observers.size && timers.size);
  const client = window.__x4recolor;
  client.revert();
  document.dispatchEvent(new Event("DOMContentLoaded"));
  client.run();
  assert.equal(window.__x4recolor, undefined);
  assert.equal(observers.size, 0);
  assert.equal(timers.size, 0);
});
