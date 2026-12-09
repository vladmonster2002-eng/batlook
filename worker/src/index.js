// BatLook receiver: accepts anonymous device reports from the app and stores each one
// as a JSON file in the private repository REPORTS_REPO (via the GitHub contents API).
//
// Privacy: nothing identifying is stored — no IP address, no user name, no machine name.
// The app sends only device data (USB ids, product names, profile, short raw message samples).
//
// POST /v1/report   body: {"kind": "inventory" | "diagnostic" | "feedback", "app": "2.8.0", ...}
// GET  /            health check

const KINDS = ["inventory", "diagnostic", "feedback"];
const MAX_BYTES = 64 * 1024;           // one report
const PER_IP_PER_HOUR = 30;            // best-effort, per worker instance (IP kept in memory only)

const hits = new Map();                // ip -> [timestamps]; never written anywhere

function limited(ip) {
  const now = Date.now();
  const list = (hits.get(ip) || []).filter((t) => now - t < 3600_000);
  list.push(now);
  hits.set(ip, list);
  if (hits.size > 5000) hits.clear();
  return list.length > PER_IP_PER_HOUR;
}

function json(status, obj) {
  return new Response(JSON.stringify(obj), {
    status,
    headers: { "content-type": "application/json; charset=utf-8" },
  });
}

// only short plain values survive: drops anything that is not data the app is expected to send
function clean(v, depth = 0) {
  if (depth > 6) return null;
  if (v === null || typeof v === "number" || typeof v === "boolean") return v;
  if (typeof v === "string") return v.slice(0, 2000);
  if (Array.isArray(v)) return v.slice(0, 200).map((x) => clean(x, depth + 1));
  if (typeof v === "object") {
    const out = {};
    for (const k of Object.keys(v).slice(0, 100)) {
      if (/^[A-Za-z0-9_.-]{1,40}$/.test(k)) out[k] = clean(v[k], depth + 1);
    }
    return out;
  }
  return null;
}

function b64(text) {
  const bytes = new TextEncoder().encode(text);
  let bin = "";
  for (let i = 0; i < bytes.length; i += 0x8000) bin += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return btoa(bin);
}

async function store(env, kind, report) {
  const now = new Date();
  const day = now.toISOString().slice(0, 10);
  const stamp = now.toISOString().slice(11, 19).replace(/:/g, "");
  const rand = crypto.randomUUID().slice(0, 8);
  const vidpid = typeof report.usb === "string" && /^[0-9A-Fa-f]{4}:[0-9A-Fa-f]{4}$/.test(report.usb) ? "-" + report.usb.replace(":", "_") : "";
  const path = `${kind}/${day}/${stamp}${vidpid}-${rand}.json`;
  const res = await fetch(`https://api.github.com/repos/${env.REPORTS_REPO}/contents/${path}`, {
    method: "PUT",
    headers: {
      authorization: `Bearer ${env.REPORTS_TOKEN}`,
      accept: "application/vnd.github+json",
      "user-agent": "batlook-receiver",
      "x-github-api-version": "2022-11-28",
    },
    body: JSON.stringify({
      message: `${kind}: ${report.device || report.app || "report"}`.slice(0, 120),
      content: b64(JSON.stringify(report, null, 2) + "\n"),
    }),
  });
  if (!res.ok) throw new Error(`github ${res.status}: ${(await res.text()).slice(0, 200)}`);
  return path;
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);

    if (request.method === "GET" && url.pathname === "/") {
      return new Response("BatLook receiver is running.\n", { headers: { "content-type": "text/plain" } });
    }

    if (url.pathname !== "/v1/report") return json(404, { error: "not found" });
    if (request.method !== "POST") return json(405, { error: "POST only" });

    const ip = request.headers.get("cf-connecting-ip") || "?";
    if (limited(ip)) return json(429, { error: "too many reports, try later" });

    const len = Number(request.headers.get("content-length") || 0);
    if (len > MAX_BYTES) return json(413, { error: "report too large" });
    const text = await request.text();
    if (text.length > MAX_BYTES) return json(413, { error: "report too large" });

    let body;
    try { body = JSON.parse(text); } catch { return json(400, { error: "bad json" }); }
    if (!body || typeof body !== "object" || !KINDS.includes(body.kind)) return json(400, { error: "unknown kind" });
    if (typeof body.app !== "string" || !/^\d+\.\d+\.\d+$/.test(body.app)) return json(400, { error: "bad app version" });

    const report = clean(body);
    report.received = new Date().toISOString();

    try {
      const path = await store(env, body.kind, report);
      return json(200, { ok: true, id: path.split("/").pop().replace(".json", "") });
    } catch (e) {
      console.log("store failed: " + e.message);
      return json(502, { error: "storage unavailable" });
    }
  },
};
