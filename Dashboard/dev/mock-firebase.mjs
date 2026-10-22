// Minimal stand-in for Firebase Realtime Database + anonymous auth, for testing the dashboard and
// the Unity FirebaseRelay without a Firebase project. Implements only what they use: REST reads and
// writes, streaming (Server-Sent Events), server timestamps, anonymous sign-up and token refresh.
// Security rules are not enforced. Also serves ../public with a config.js pointing here.
//
//   node Dashboard/dev/mock-firebase.mjs        then open http://localhost:9000
//   In Unity, set FirebaseRelay > Mock Server to http://localhost:9000
import http from "node:http";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const PORT = Number(process.env.PORT) || 9000;
const PUBLIC = path.join(path.dirname(fileURLToPath(import.meta.url)), "..", "public");
const TYPES = { ".html": "text/html", ".js": "text/javascript", ".css": "text/css", ".svg": "image/svg+xml" };

let root = null;
const streams = new Set(); // {res, path: string[]}
let pushCounter = 0;
let uidCounter = 0;

const split = (p) => p.split("/").filter(Boolean);

function get(parts) {
  let node = root;
  for (const p of parts) {
    if (!node || typeof node !== "object" || !(p in node)) return null;
    node = node[p];
  }
  return node;
}

function resolveServerValues(v) {
  if (v && typeof v === "object") {
    if (v[".sv"] === "timestamp") return Date.now();
    for (const k of Object.keys(v)) v[k] = resolveServerValues(v[k]);
  }
  return v;
}

function prune(v) {
  if (!v || typeof v !== "object") return v;
  for (const k of Object.keys(v)) {
    v[k] = prune(v[k]);
    if (v[k] === null) delete v[k];
  }
  return Object.keys(v).length ? v : null;
}

function set(parts, value) {
  value = prune(value);
  if (!parts.length) root = value;
  else {
    if (!root || typeof root !== "object") root = {};
    let node = root;
    for (const p of parts.slice(0, -1)) {
      if (!node[p] || typeof node[p] !== "object") node[p] = {};
      node = node[p];
    }
    const last = parts[parts.length - 1];
    if (value === null) delete node[last];
    else node[last] = value;
    root = prune(root);
  }
  notify(parts);
}

function notify(changed) {
  for (const s of streams) {
    const sub = s.path;
    const n = Math.min(sub.length, changed.length);
    if (sub.slice(0, n).join("/") !== changed.slice(0, n).join("/")) continue;
    if (changed.length >= sub.length) {
      const rel = "/" + changed.slice(sub.length).join("/");
      event(s.res, "put", { path: rel, data: get(changed) });
    } else {
      event(s.res, "put", { path: "/", data: get(sub) });
    }
  }
}

function event(res, name, data) {
  res.write(`event: ${name}\ndata: ${JSON.stringify(data)}\n\n`);
}

function pushId() {
  return "-M" + Date.now().toString(36).padStart(10, "0") + (pushCounter++).toString(36).padStart(6, "0");
}

function body(req) {
  return new Promise((resolve) => {
    let s = "";
    req.on("data", (c) => (s += c));
    req.on("end", () => resolve(s));
  });
}

function send(res, status, value, type = "application/json") {
  res.writeHead(status, { "Content-Type": type, "Access-Control-Allow-Origin": "*" });
  res.end(type === "application/json" ? JSON.stringify(value) : value);
}

function token() {
  const uid = `mock-user-${++uidCounter}`;
  return { uid, idToken: `id-${uid}`, refreshToken: `refresh-${uid}` };
}

const server = http.createServer(async (req, res) => {
  const u = new URL(req.url, `http://${req.headers.host}`);
  if (req.method === "OPTIONS") {
    res.writeHead(204, {
      "Access-Control-Allow-Origin": "*",
      "Access-Control-Allow-Methods": "GET,PUT,POST,PATCH,DELETE",
      "Access-Control-Allow-Headers": "Content-Type",
    });
    return res.end();
  }

  // Auth
  if (u.pathname.endsWith("/accounts:signUp")) {
    const t = token();
    return send(res, 200, { idToken: t.idToken, refreshToken: t.refreshToken, localId: t.uid, expiresIn: "3600" });
  }
  if (u.pathname.endsWith("/v1/token")) {
    const form = new URLSearchParams(await body(req));
    const uid = (form.get("refresh_token") || "").replace(/^refresh-/, "");
    return send(res, 200, { id_token: `id-${uid}`, refresh_token: `refresh-${uid}`, user_id: uid, expires_in: "3600" });
  }

  // Database
  if (u.pathname.endsWith(".json")) {
    const parts = split(decodeURIComponent(u.pathname.slice(0, -5)));
    if (req.method === "GET" && (req.headers.accept || "").includes("text/event-stream")) {
      res.writeHead(200, { "Content-Type": "text/event-stream", "Cache-Control": "no-cache", "Access-Control-Allow-Origin": "*" });
      const s = { res, path: parts };
      streams.add(s);
      event(res, "put", { path: "/", data: get(parts) });
      const keepAlive = setInterval(() => event(res, "keep-alive", null), 30000);
      req.on("close", () => { clearInterval(keepAlive); streams.delete(s); });
      return;
    }
    const text = await body(req);
    const value = text ? resolveServerValues(JSON.parse(text)) : null;
    switch (req.method) {
      case "GET": return send(res, 200, get(parts));
      case "PUT": set(parts, value); return send(res, 200, get(parts));
      case "DELETE": set(parts, null); return send(res, 200, null);
      case "POST": { const id = pushId(); set([...parts, id], value); return send(res, 200, { name: id }); }
      case "PATCH": for (const [k, v] of Object.entries(value || {})) set([...parts, k], v); return send(res, 200, value);
    }
  }

  // Static dashboard
  if (u.pathname === "/config.js") {
    return send(res, 200, `window.DASHBOARD_CONFIG = { mockServer: "http://${req.headers.host}", apiKey: "mock" };`, "text/javascript");
  }
  const file = path.join(PUBLIC, path.normalize(u.pathname === "/" ? "index.html" : u.pathname));
  if (file.startsWith(PUBLIC) && fs.existsSync(file) && fs.statSync(file).isFile()) {
    return send(res, 200, fs.readFileSync(file), TYPES[path.extname(file)] || "application/octet-stream");
  }
  send(res, 404, { error: "not found" });
});

server.listen(PORT, () => console.log(`Mock Firebase on http://localhost:${PORT}  (dashboard at /)`));
