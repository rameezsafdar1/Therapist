// Therapist web dashboard. Talks to the headset through Firebase Realtime Database using the
// REST + streaming API (same protocol the Unity FirebaseRelay uses), so there is no SDK to load.
//
//   sessions/{code}/state      written by the headset: where the patient is, car, timer
//   sessions/{code}/heartbeat  server timestamp, rewritten by the headset every few seconds
//   sessions/{code}/log        session log entries {t, m}
//   sessions/{code}/commands   we push SessionCommand JSON here; the headset runs and deletes it
//   clinics/{clinic}/headsets  each headset built with a clinic ID announces {seen, model, place} here,
//                              so a ?clinic= link can find and connect to it without typing a code
(() => {
  "use strict";

  const config = window.DASHBOARD_CONFIG || {};
  const mock = (config.mockServer || "").replace(/\/$/, "");
  const dbRoot = (mock || config.databaseURL || "").replace(/\/$/, "");
  const authHost = mock || "https://identitytoolkit.googleapis.com";
  const tokenHost = mock || "https://securetoken.googleapis.com";
  const apiKey = config.apiKey || "";

  const OFFLINE_AFTER_MS = 10000;
  const CODE_PATTERN = /^[A-Z0-9]{6}$/;
  const CLINIC_PATTERN = /^[A-Za-z0-9_-]{16,64}$/;

  const $ = (id) => document.getElementById(id);
  const ui = {
    form: $("code-form"), input: $("code-input"), link: $("link"), linkText: $("link-text"), banner: $("banner"),
    place: $("st-place"), placeSub: $("st-place-sub"), car: $("st-car"), carSub: $("st-car-sub"),
    timer: $("st-timer"), timerBar: $("st-timer-bar"), seats: $("seats"), log: $("log-list"),
    slider: $("distance-slider"), sliderOut: $("distance-out"), emergency: $("emergency"),
    headsets: $("headsets"),
  };

  let auth = null;             // {idToken, refreshToken, expiresAt}
  let code = null;
  let source = null;           // EventSource
  let tree = null;             // mirror of sessions/{code}
  let lastBeat = 0;            // Date.now() of the last heartbeat change we saw
  let linkError = null;
  let reconnectTimer = null;
  let sliderDragging = false;
  let signingIn = null;

  let clinic = null;
  let lobbySource = null;
  let lobby = null;            // mirror of clinics/{clinic}/headsets
  const lobbyBeat = {};        // code -> Date.now() of the last announcement we saw
  let lobbyTimer = null;

  // ---------------------------------------------------------------- auth (anonymous)

  async function signIn() {
    const saved = localStorage.getItem("dashboard.refreshToken");
    if (saved) {
      const res = await fetch(`${tokenHost}/v1/token?key=${apiKey}`, {
        method: "POST",
        headers: { "Content-Type": "application/x-www-form-urlencoded" },
        body: new URLSearchParams({ grant_type: "refresh_token", refresh_token: saved }),
      });
      if (res.ok) {
        const r = await res.json();
        return setAuth(r.id_token, r.refresh_token, r.expires_in);
      }
      if (res.status !== 400) throw new Error(`Token refresh failed (${res.status})`);
      localStorage.removeItem("dashboard.refreshToken");
    }

    const res = await fetch(`${authHost}/v1/accounts:signUp?key=${apiKey}`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ returnSecureToken: true }),
    });
    if (!res.ok) {
      const detail = await res.text();
      throw new Error(detail.includes("ADMIN_ONLY_OPERATION") || detail.includes("OPERATION_NOT_ALLOWED")
        ? "Anonymous sign-in is disabled in the Firebase console (Authentication > Sign-in method)."
        : `Sign-in failed (${res.status})`);
    }
    const r = await res.json();
    return setAuth(r.idToken, r.refreshToken, r.expiresIn);
  }

  function setAuth(idToken, refreshToken, expiresIn) {
    localStorage.setItem("dashboard.refreshToken", refreshToken);
    auth = { idToken, refreshToken, expiresAt: Date.now() + (Number(expiresIn) || 3600) * 1000 };
    return auth;
  }

  async function token() {
    if (!auth || Date.now() > auth.expiresAt - 5 * 60 * 1000) {
      signingIn = signingIn || signIn().finally(() => (signingIn = null));
      await signingIn;
    }
    return auth.idToken;
  }

  const url = async (path) => `${dbRoot}/sessions/${code}${path ? "/" + path : ""}.json?auth=${await token()}`;

  // ---------------------------------------------------------------- stream

  async function connect(newCode) {
    clearTimeout(reconnectTimer);
    if (source) source.close();
    source = null;

    if (newCode !== code) {
      code = newCode;
      tree = null;
      lastBeat = 0;
      localStorage.setItem("dashboard.code", code);
      if (!clinic) history.replaceState(null, "", `?code=${code}`);
    }
    linkError = null;
    render();

    try {
      source = new EventSource(await url(""));
    } catch (e) {
      return fail(e.message);
    }
    const mine = source;

    const onData = (patch) => (e) => {
      if (mine !== source) return;
      const msg = JSON.parse(e.data);
      const initial = tree === null;
      if (patch) for (const [k, v] of Object.entries(msg.data || {})) tree = applyAt(tree, join(msg.path, k), v);
      else tree = applyAt(tree, msg.path, msg.data);
      if (!initial && touches(msg, "heartbeat")) lastBeat = Date.now();
      linkError = null;
      render();
    };
    source.addEventListener("put", onData(false));
    source.addEventListener("patch", onData(true));
    source.addEventListener("auth_revoked", () => { auth = null; retry(0); });
    source.addEventListener("cancel", () => fail("Permission denied. Check the database rules are deployed."));
    source.onerror = () => {
      if (mine !== source) return;
      // CONNECTING = the browser is retrying by itself; CLOSED = we must reconnect (e.g. stale token).
      if (source.readyState === EventSource.CLOSED) retry(2000);
      render();
    };

    // Re-open with a fresh token before the current one expires.
    reconnectTimer = setTimeout(() => connect(code), Math.max(60000, auth.expiresAt - Date.now() - 5 * 60 * 1000));
  }

  function retry(delay) {
    clearTimeout(reconnectTimer);
    reconnectTimer = setTimeout(() => connect(code), delay);
  }

  function fail(message) {
    linkError = message;
    render();
    retry(5000);
  }

  const join = (base, key) => `${base.replace(/\/$/, "")}/${key}`;

  function touches(msg, key) {
    const parts = msg.path.split("/").filter(Boolean);
    if (parts.length) return parts[0] === key;
    return msg.data && typeof msg.data === "object" && key in msg.data;
  }

  function applyAt(root, path, value) {
    const parts = path.split("/").filter(Boolean);
    if (!parts.length) return value ?? {};
    if (!root || typeof root !== "object") root = {};
    let node = root;
    for (const p of parts.slice(0, -1)) {
      if (!node[p] || typeof node[p] !== "object") node[p] = {};
      node = node[p];
    }
    const last = parts[parts.length - 1];
    if (value === null) delete node[last];
    else node[last] = value;
    return root;
  }

  // ---------------------------------------------------------------- clinic lobby

  async function watchLobby() {
    clearTimeout(lobbyTimer);
    if (lobbySource) lobbySource.close();
    try {
      lobbySource = new EventSource(`${dbRoot}/clinics/${clinic}/headsets.json?auth=${await token()}`);
    } catch (e) {
      lobbyTimer = setTimeout(watchLobby, 5000);
      return;
    }
    const mine = lobbySource;
    const onData = (patch) => (e) => {
      if (mine !== lobbySource) return;
      const msg = JSON.parse(e.data);
      const initial = lobby === null;
      const updates = patch ? Object.entries(msg.data || {}).map(([k, v]) => [join(msg.path, k), v]) : [[msg.path, msg.data]];
      for (const [path, value] of updates) {
        lobby = applyAt(lobby, path, value);
        const key = path.split("/").filter(Boolean)[0];
        if (!initial && key) lobbyBeat[key] = Date.now();
      }
      autoConnect();
      render();
    };
    lobbySource.addEventListener("put", onData(false));
    lobbySource.addEventListener("patch", onData(true));
    lobbySource.addEventListener("auth_revoked", () => { auth = null; lobbyTimer = setTimeout(watchLobby, 0); });
    lobbySource.onerror = () => {
      if (mine === lobbySource && lobbySource.readyState === EventSource.CLOSED) lobbyTimer = setTimeout(watchLobby, 2000);
    };
    // Re-open with a fresh token before the current one expires.
    lobbyTimer = setTimeout(watchLobby, Math.max(60000, auth.expiresAt - Date.now() - 5 * 60 * 1000));
  }

  const onlineHeadsets = () =>
    Object.keys(lobby || {}).filter((c) => Date.now() - (lobbyBeat[c] || 0) < OFFLINE_AFTER_MS).sort();

  // Connect by itself when exactly one of the clinic's headsets is online, unless we are
  // already on one of the clinic's headsets.
  function autoConnect() {
    const online = onlineHeadsets();
    if (online.length !== 1 || online[0] === code) return;
    if (code && lobby && code in lobby) return;
    connect(online[0]);
  }

  // ---------------------------------------------------------------- commands

  async function send(button, command) {
    if (!code) return;
    try {
      const res = await fetch(await url("commands"), {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ meters: 0, seconds: 0, ...command, at: { ".sv": "timestamp" } }),
      });
      if (!res.ok) throw new Error(`Command failed (${res.status})`);
      if (button) {
        button.classList.remove("sent");
        void button.offsetWidth; // restart the animation
        button.classList.add("sent");
      }
    } catch (e) {
      linkError = e.message;
      render();
    }
  }

  document.addEventListener("click", (e) => {
    const button = e.target.closest("button[data-cmd]");
    if (!button || button.disabled) return;
    const command = { type: button.dataset.cmd };
    if (button.dataset.meters) command.meters = Number(button.dataset.meters);
    if (button.dataset.seconds) command.seconds = Number(button.dataset.seconds);
    if (button.dataset.target) command.target = button.dataset.target;
    send(button, command);
  });

  document.addEventListener("keydown", (e) => {
    if (e.key === "Escape" && code) {
      e.preventDefault();
      send(ui.emergency, { type: "EmergencyReturn" });
    }
  });

  ui.slider.addEventListener("input", () => {
    sliderDragging = true;
    ui.sliderOut.textContent = `${ui.slider.value} m`;
  });
  ui.slider.addEventListener("change", () => {
    sliderDragging = false;
    send(null, { type: "SetDistance", meters: Number(ui.slider.value) });
  });

  ui.form.addEventListener("submit", (e) => {
    e.preventDefault();
    const value = ui.input.value.trim().toUpperCase();
    if (!CODE_PATTERN.test(value)) {
      linkError = "Codes are 6 letters and numbers. Open the in-headset panel (left menu button) to see it.";
      return render();
    }
    connect(value);
  });

  // ---------------------------------------------------------------- render

  function linkState() {
    if (!code) return ["idle", "Not connected"];
    if (linkError) return ["error", "Connection problem"];
    if (!source || source.readyState !== EventSource.OPEN || tree === null) return ["connecting", "Connecting…"];
    if (!tree.state) return ["waiting", "Waiting for headset"];
    if (!lastBeat) return ["connecting", "Checking headset…"];
    if (Date.now() - lastBeat > OFFLINE_AFTER_MS) return ["offline", "Headset offline"];
    return ["online", "Headset online"];
  }

  const PLACE = { SafeSpace: "Safe space", Exposure: "Exposure", Transitioning: "Transitioning…" };

  function render() {
    const [linkKind, linkLabel] = linkState();
    ui.link.dataset.state = linkKind;
    ui.linkText.textContent = linkLabel;
    if (document.activeElement !== ui.input) ui.input.value = code || "";

    renderHeadsets();

    let banner = linkError;
    if (!banner && !dbRoot) banner = "Firebase is not configured. Fill in public/config.js (see Dashboard/README.md).";
    if (!banner && clinic && !code) banner = onlineHeadsets().length > 1
      ? "Several headsets are on. Choose one at the top of the page."
      : "Looking for your headset… Turn on the Quest and start the Therapist app. It connects by itself.";
    if (!banner && !code) banner = "Enter the code shown on the in-headset control panel (left controller menu button).";
    if (!banner && linkKind === "waiting") banner = `No headset has used code ${code} yet. Start the app on the Quest and check the code.`;
    if (!banner && linkKind === "offline") banner = "The headset stopped responding. It may be asleep (taken off) or off Wi-Fi. Controls resume when it reconnects.";
    ui.banner.hidden = !banner;
    ui.banner.textContent = banner || "";

    const s = (tree && tree.state) || null;
    const live = linkKind === "online" && s;

    // Status cards (dimmed when they only show the last known state)
    document.querySelector(".status").classList.toggle("stale", !!s && !live);
    ui.place.textContent = s ? PLACE[s.place] || s.place : "—";
    ui.placeSub.textContent = s && s.place === "SafeSpace" && s.seat ? s.seat : "";
    ui.car.textContent = s ? (s.carVisible ? "Visible" : "Hidden") : "—";
    ui.carSub.textContent = s ? `${s.distance} m away` : "";
    ui.timer.textContent = s ? (s.timerRunning ? clock(s.timerRemaining) : "Off") : "—";
    ui.timerBar.style.width = s && s.timerRunning && s.timerDuration ? `${(100 * s.timerRemaining) / s.timerDuration}%` : "0";

    // Seats
    const seats = (s && s.seats) || [];
    if (ui.seats.dataset.names !== seats.join("|")) {
      ui.seats.dataset.names = seats.join("|");
      ui.seats.replaceChildren(...seats.map((name) => {
        const b = document.createElement("button");
        b.className = "btn chip";
        b.dataset.cmd = "GoToSeat";
        b.dataset.target = name;
        b.textContent = name;
        return b;
      }));
      if (!seats.length) ui.seats.innerHTML = '<span class="card-sub">Seats appear once the headset connects.</span>';
    }

    // Enable only what the headset will accept (mirrors SessionController's rules)
    const inSafe = live && s.place === "SafeSpace";
    const inExposure = live && s.place === "Exposure";
    for (const b of document.querySelectorAll("button[data-cmd]")) {
      const c = b.dataset.cmd;
      let enabled = !!live;
      let active = false;
      if (c === "GoToExposure") enabled = inSafe;
      else if (c === "ReturnToSafeSpace") enabled = inExposure;
      else if (c === "ShowObject") enabled = inExposure && !s.carVisible;
      else if (c === "HideObject") enabled = live && s.carVisible;
      else if (c === "SetDistance") active = live && Math.abs(s.distance - Number(b.dataset.meters)) < 0.05;
      else if (c === "StartTimer") { enabled = inExposure; active = live && s.timerRunning && s.timerDuration === Number(b.dataset.seconds); }
      else if (c === "StopTimer") enabled = live && s.timerRunning;
      else if (c === "GoToSeat") { enabled = inSafe && s.seat !== b.dataset.target; active = inSafe && s.seat === b.dataset.target; }
      else if (c === "EmergencyReturn") enabled = !!code; // always available once a headset code is set
      b.disabled = !enabled;
      b.classList.toggle("active", active);
    }

    ui.slider.disabled = !live;
    if (s && !sliderDragging) {
      ui.slider.min = s.minDistance ?? 3;
      ui.slider.max = s.maxDistance ?? 100;
      ui.slider.value = s.distance;
      ui.sliderOut.textContent = `${s.distance} m`;
    }

    // Log, newest first
    const entries = Object.entries((tree && tree.log) || {}).sort(([a], [b]) => (a < b ? 1 : -1)).slice(0, 100);
    const key = entries.length ? entries[0][0] + entries.length : "";
    if (ui.log.dataset.key !== key) {
      ui.log.dataset.key = key;
      ui.log.replaceChildren(...entries.map(([, e]) => {
        const li = document.createElement("li");
        const t = document.createElement("time");
        t.className = "mono";
        t.textContent = e.t ? new Date(e.t).toLocaleTimeString([], { hour12: false }) : "";
        const m = document.createElement("span");
        m.textContent = describe(e.m);
        li.classList.toggle("cmd", m.textContent !== e.m);
        li.append(t, m);
        return li;
      }));
      if (!entries.length) ui.log.innerHTML = '<li class="empty">Nothing yet.</li>';
    }
  }

  // "Command: {json}" log lines from the headset, shown as e.g. "→ SetDistance 10 m".
  function describe(message) {
    const match = /^Command: (\{.*\})$/.exec(message || "");
    if (!match) return message;
    try {
      const c = JSON.parse(match[1]);
      const arg = c.type === "SetDistance" ? ` ${c.meters} m` : c.type === "StartTimer" ? ` ${c.seconds} s` : c.target ? ` ${c.target}` : "";
      return `→ ${c.type}${arg}`;
    } catch {
      return message;
    }
  }

  function renderHeadsets() {
    ui.form.hidden = !!clinic;
    ui.headsets.hidden = !clinic;
    if (!clinic) return;
    const online = onlineHeadsets();
    const codes = Object.keys(lobby || {}).filter((c) => online.includes(c) || c === code).sort();
    const key = codes.map((c) => `${c}:${online.includes(c)}:${c === code}`).join("|");
    if (ui.headsets.dataset.key === key && ui.headsets.children.length) return;
    ui.headsets.dataset.key = key;
    ui.headsets.replaceChildren(...codes.map((c) => {
      const b = document.createElement("button");
      b.className = "btn chip headset" + (c === code ? " active" : "");
      b.dataset.online = online.includes(c);
      b.textContent = `${lobby[c].model || "Headset"} · ${c}`;
      b.title = online.includes(c) ? "Connect to this headset" : "Offline";
      b.addEventListener("click", () => connect(c));
      return b;
    }));
    if (!codes.length) ui.headsets.innerHTML = '<span class="card-sub">No headset on yet</span>';
  }

  const clock = (sec) => `${Math.floor(sec / 60)}:${String(sec % 60).padStart(2, "0")}`;

  // Re-evaluate "headset offline" even when no data arrives.
  setInterval(render, 1000);

  const params = new URLSearchParams(location.search);
  const clinicParam = params.get("clinic") || localStorage.getItem("dashboard.clinic") || "";
  if (CLINIC_PATTERN.test(clinicParam)) {
    clinic = clinicParam;
    localStorage.setItem("dashboard.clinic", clinic);
    if (!params.get("clinic")) history.replaceState(null, "", `?clinic=${clinic}`);
  }

  const initial = (params.get("code") || localStorage.getItem("dashboard.code") || "").toUpperCase();
  render();
  if (dbRoot && clinic) watchLobby();
  if (dbRoot && CODE_PATTERN.test(initial)) connect(initial);
})();
