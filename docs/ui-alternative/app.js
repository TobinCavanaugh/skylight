/* Skylight UI Concept — application logic (vanilla JS, no build step) */

const state = {
  page: "mods",
  profile: "Default",
  theme: "midnight",
  compactRail: false,
  mods: MODS.map(m => ({ ...m })),
  plugins: PLUGINS.map(p => ({ ...p })),
  checkpoints: CHECKPOINTS.map(normalizeCheckpoint),
  queue: INITIAL_QUEUE.map(q => ({ ...q })),
  logs: LOGS,
  settings: { ...SETTINGS },
  dirty: 0,
  busy: false,
  activity: { kind: "idle", pct: 100, msg: "Ready." },
  c: { conflicts: new Map(), stats: new Map(), edges: [] },
  ui: {
    modsSearch: "", modsCats: new Set(), modsSort: "priority", modsSelected: new Set(), modsDetails: null,
    modsMenu: null, catMenu: null,
    installLink: "", installError: "",
    pluginsSearch: "", pluginsFilter: "all", pluginSelected: new Set(), pluginMenu: null,
    graphMode: "graph", graphQuery: "", graphConflicting: true, graphSel: null,
    graphAuto: true, graphZoom: 1, graphPan: { x: 0, y: 0 },
    cpSel: CHECKPOINTS[0].hash, cpInput: "", cpDeployAfter: true,
    logSel: "skse", logSev: "all", logSearch: "",
    nexusQuery: "", nexusResults: NEXUS_RESULTS, nexusSel: 3863, nxmInput: "",
    vortexDetected: false, vortexImported: false,
    profileMenuOpen: false,
    modal: null,
  },
};

const ARCHIVES = [
  { name: "Nordic Snow", file: "NordicSnow2K.zip", size: "22 MB", category: "Meshes & Textures", author: "MobiusBelmont", version: "1.0", files: 64, slug: "nordicsnow", fomod: false },
  { name: "SkyHUD", file: "SkyHUD_v1.1.zip", size: "2 MB", category: "UI & HUD", author: "Fhaarkas", version: "1.1", files: 24, slug: "skyhud", fomod: true },
  { name: "Cathedral Armory", file: "CathedralArmory.7z", size: "310 MB", category: "Meshes & Textures", author: "T4GTR34UM3R", version: "1.3", files: 512, slug: "catharmory", fomod: false },
];

function normalizeCheckpoint(c) {
  const mapRow = r => Array.isArray(r) ? { kind: r[0], text: r[1] } : r;
  return { ...c, summary: c.summary.map(mapRow), diff: c.diff.map(mapRow) };
}

/* ---------- small helpers ---------- */

function esc(s) {
  return String(s == null ? "" : s)
    .replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;").replace(/'/g, "&#39;");
}

function randHash() {
  let s = "";
  for (let i = 0; i < 7; i++) s += "0123456789abcdef"[Math.floor(Math.random() * 16)];
  return s;
}

function catColor(name) {
  const c = CATEGORIES.find(x => x.name === name);
  return c ? c.color : "#64748B";
}

function catPill(name) {
  return `<span class="cat" style="--c:${catColor(name)}"><span class="dot"></span><span>${esc(name)}</span></span>`;
}

function themeDef(id) {
  return THEMES.find(t => t.id === id) || THEMES[0];
}

function dateNow() {
  const d = new Date();
  const hh = String(d.getHours()).padStart(2, "0");
  const mm = String(d.getMinutes()).padStart(2, "0");
  return `${d.toLocaleString("en-US", { month: "short" })} ${d.getDate()}, ${hh}:${mm}`;
}

/* ---------- toasts ---------- */

let toastSeq = 0;
function toast(title, desc = "", tone = "info") {
  const host = document.getElementById("toasts");
  const id = "toast-" + (++toastSeq);
  const ic = tone === "success" ? "check" : tone === "danger" || tone === "warning" ? "alert" : "info";
  const el = document.createElement("div");
  el.className = "toast " + tone;
  el.id = id;
  el.innerHTML =
    `<span class="t-icon">${icon(ic)}</span>` +
    `<div class="t-text"><div class="t-title">${esc(title)}</div>${desc ? `<div class="t-desc">${esc(desc)}</div>` : ""}</div>` +
    `<button class="icon-btn sm" onclick="dismissToast('${id}')" aria-label="Dismiss">${icon("x")}</button>`;
  host.appendChild(el);
  while (host.children.length > 4) host.removeChild(host.firstChild);
  setTimeout(() => { if (el.isConnected) { el.classList.add("out"); setTimeout(() => el.remove(), 280); } }, 4200);
}
function dismissToast(id) {
  const el = document.getElementById(id);
  if (el) { el.classList.add("out"); setTimeout(() => el.remove(), 260); }
}

function copyText(text, label = "Copied to clipboard") {
  try {
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(text).then(() => toast(label, "", "success"), () => fallbackCopy(text, label));
    } else {
      fallbackCopy(text, label);
    }
  } catch (e) { fallbackCopy(text, label); }
}
function fallbackCopy(text, label) {
  const ta = document.createElement("textarea");
  ta.value = text; ta.style.position = "fixed"; ta.style.opacity = "0";
  document.body.appendChild(ta); ta.select();
  try { document.execCommand("copy"); toast(label, "", "success"); } catch (e) { toast("Clipboard unavailable", "", "warning"); }
  ta.remove();
}

/* ---------- conflict engine (live) ---------- */

function computeConflicts() {
  const enabled = state.mods.filter(m => m.enabled);
  const map = new Map();
  enabled.forEach(m => (m.dataFiles || []).forEach(p => {
    if (!map.has(p)) map.set(p, []);
    map.get(p).push(m);
  }));

  const conflicts = new Map();
  map.forEach((list, path) => {
    if (list.length > 1) {
      const sorted = [...list].reverse(); // highest priority (lowest in list) wins
      conflicts.set(path, { winner: sorted[0], losers: sorted.slice(1) });
    }
  });

  const stats = new Map();
  enabled.forEach(m => stats.set(m.id, { wins: [], losses: [] }));

  const edgeMap = new Map();
  conflicts.forEach((c, path) => {
    if (stats.has(c.winner.id)) stats.get(c.winner.id).wins.push(path);
    c.losers.forEach(l => {
      if (stats.has(l.id)) stats.get(l.id).losses.push(path);
      const key = c.winner.id + "->" + l.id;
      if (!edgeMap.has(key)) edgeMap.set(key, { from: c.winner, to: l, files: [] });
      edgeMap.get(key).files.push(path);
    });
  });

  state.c = { conflicts, stats, edges: [...edgeMap.values()] };
}

function modStats(m) {
  return state.c.stats.get(m.id) || { wins: [], losses: [] };
}

function missingMasterPlugins() {
  return state.plugins.filter(p => p.enabled && p.missing.length > 0);
}

/* ---------- render core ---------- */

function captureFocus() {
  const a = document.activeElement;
  if (a && a.id && (a.tagName === "INPUT" || a.tagName === "TEXTAREA")) {
    return { id: a.id, s: a.selectionStart, e: a.selectionEnd };
  }
  return null;
}
function restoreFocus(f) {
  if (!f) return;
  const el = document.getElementById(f.id);
  if (el) {
    el.focus();
    try { if (f.s != null) el.setSelectionRange(f.s, f.e); } catch (e) { /* noop */ }
  }
}
function captureScroll() {
  const m = {};
  document.querySelectorAll("[data-scroll]").forEach(el => { m[el.dataset.scroll] = el.scrollTop; });
  return m;
}
function restoreScroll(m) {
  document.querySelectorAll("[data-scroll]").forEach(el => {
    if (m[el.dataset.scroll] != null) el.scrollTop = m[el.dataset.scroll];
  });
}

function render() {
  computeConflicts();
  const f = captureFocus();
  const scroll = captureScroll();
  document.body.classList.toggle("compact", state.compactRail || window.innerWidth < 1024);
  document.documentElement.dataset.theme = state.theme;
  document.getElementById("rail").innerHTML = railHtml();
  document.getElementById("topbar").innerHTML = topbarHtml();
  document.getElementById("page").innerHTML = pageHtml();
  document.getElementById("statusbar").innerHTML = statusHtml();
  renderOverlays();
  restoreFocus(f);
  restoreScroll(scroll);
  if (state.page === "graph" && state.ui.graphMode === "graph") requestAnimationFrame(applyGraphTransform);
}

function pageHtml() {
  switch (state.page) {
    case "graph": return graphPageHtml();
    case "plugins": return pluginsPageHtml();
    case "checkpoints": return checkpointsPageHtml();
    case "logs": return logsPageHtml();
    case "nexus": return nexusPageHtml();
    case "import": return importPageHtml();
    case "settings": return settingsPageHtml();
    default: return modsPageHtml();
  }
}

/* ---------- rail ---------- */

const NAV = [
  { group: "Library", items: [
    { id: "mods", label: "Mods", icon: "mods" },
    { id: "graph", label: "Override Graph", icon: "graph", badge: () => state.c.conflicts.size ? String(state.c.conflicts.size) : null, badgeCls: () => state.c.conflicts.size ? "warn" : "" },
    { id: "plugins", label: "Plugins & LOOT", icon: "plugins" },
  ] },
  { group: "Tools", items: [
    { id: "checkpoints", label: "Checkpoints", icon: "checkpoints" },
    { id: "logs", label: "Logs & Crashes", icon: "logs", badge: () => missingMasterPlugins().length ? "!" : null, badgeCls: () => "loss" },
    { id: "nexus", label: "Nexus Mods", icon: "nexus", badge: () => { const n = state.queue.filter(q => ["Pending", "Downloading", "Installing"].includes(q.status)).length; return n ? String(n) : null; }, badgeCls: () => "" },
  ] },
  { group: "System", items: [
    { id: "import", label: "Import / Export", icon: "swap" },
  ] },
];

function railHtml() {
  let nav = "";
  for (const g of NAV) {
    nav += `<div class="nav-group"><div class="nav-label">${g.group}</div>`;
    for (const it of g.items) {
      const active = state.page === it.id;
      const badge = it.badge ? it.badge() : null;
      nav += `<button class="nav-item${active ? " active" : ""}" onclick="go('${it.id}')" title="${esc(it.label)}">
        ${icon(it.icon)}<span class="label">${esc(it.label)}</span>
        ${badge ? `<span class="nav-badge ${it.badgeCls ? it.badgeCls() : ""}">${esc(badge)}</span>` : ""}
      </button>`;
    }
    nav += `</div>`;
  }
  const enabled = state.mods.filter(m => m.enabled).length;
  const primary = LAUNCH_TARGETS[0];
  return `
    <div class="brand">
      <button class="brand-run" onclick="launchTarget('${esc(primary.name)}')" ${state.busy ? "disabled" : ""} title="Launch ${esc(primary.name)}" aria-label="Launch ${esc(primary.name)}">${icon("play")}</button>
      <div class="brand-text"><span class="brand-name">Skylight</span><span class="brand-sub">Mod Manager</span></div>
    </div>
    <nav class="nav">${nav}</nav>
    <div class="rail-foot">
      <button class="nav-item${state.page === "settings" ? " active" : ""}" onclick="go('settings')" title="Settings &amp; Themes">
        ${icon("settings")}<span class="label">Settings &amp; Themes</span>
      </button>
      <div class="skyrim-card" title="Skyrim SE path: ${esc(state.settings.gamePath)}">
        <span class="status-dot"></span>
        <div class="stext">
          <div class="stitle">Skyrim SE detected</div>
          <div class="ssub">${enabled} active · ${state.c.conflicts.size} conflicts</div>
        </div>
      </div>
      <button class="rail-collapse" onclick="toggleRail()" title="${state.compactRail ? "Expand sidebar" : "Collapse sidebar"}">
        ${icon(state.compactRail ? "chevronsRight" : "chevronsLeft")}<span>Collapse</span>
      </button>
    </div>`;
}

/* ---------- top bar ---------- */

function topbarHtml() {
  const rest = LAUNCH_TARGETS.slice(1);
  const mins = rest.map(t => `
    <button class="launch-mini" onclick="launchTarget('${esc(t.name)}')" title="Launch ${esc(t.name)}">
      ${icon(t.icon || "play")}<span class="tool-name">${esc(t.name)}</span>
    </button>`).join("");
  const profile = PROFILES.find(p => p.name === state.profile) || PROFILES[0];
  return `
    <div class="tb-left">
      <div class="launch-group">
        ${mins}
        <button class="launch-mini" onclick="openLaunchConfig()" title="Configure launch options" aria-label="Configure launch options">${icon("settings")}</button>
      </div>
    </div>
    <div class="tb-right">
      ${state.dirty > 0 ? `<span class="pill warn" title="These changes deploy automatically when you launch the game">${icon("clock")} ${state.dirty} unapplied</span>` : ""}
      <button class="btn primary" onclick="startDeploy()" ${state.busy ? "disabled" : ""} title="Mods also deploy automatically when you launch the game. Use this only to deploy now.">${icon("bolt")} ${state.busy && state.activity.kind === "deploy" ? "Deploying…" : "Manually Deploy"}</button>
      <button class="btn ghost" onclick="askPurge()" ${state.busy ? "disabled" : ""} title="Remove Skylight-deployed files from Skyrim Data">${icon("purge")} Purge</button>
      <div class="divider-v"></div>
      <button class="profile-btn" onclick="toggleProfileMenu(event)" title="Switch profile">
        <span class="avatar">${esc(profile.name.slice(0, 1))}</span><span class="pname">${esc(profile.name)}</span>${icon("chevronDown")}
      </button>
      <button class="icon-btn bordered" onclick="cycleTheme()" title="Cycle theme (${esc(themeDef(state.theme).name)})" aria-label="Cycle theme">${icon("palette")}</button>
    </div>`;
}

/* ---------- status bar ---------- */

function statusHtml() {
  const a = state.activity;
  const color = a.kind === "deploy" ? "var(--orange)" : a.kind === "download" ? "var(--info)" : "var(--ready)";
  const enabled = state.mods.filter(m => m.enabled).length;
  return `
    <div class="progress-line${state.busy ? " busy" : ""}" style="width:${a.kind === "idle" ? 100 : a.pct}%;background:${color}"></div>
    <div class="sb-left">
      <span class="sb-dot" style="background:${color}"></span>
      <span class="msg">${esc(a.msg)}</span>
    </div>
    <div class="sb-right">
      <span>${enabled} active</span><span class="sep">·</span>
      <span>${state.c.conflicts.size} conflicts</span><span class="sep">·</span>
      <span>${state.checkpoints.length} checkpoints</span>
      <span class="sb-app">Skylight 2.0</span>
    </div>`;
}

/* ---------- navigation, theme, rail ---------- */

function go(page) {
  state.page = page;
  state.ui.profileMenuOpen = false;
  state.ui.modsMenu = null;
  state.ui.pluginMenu = null;
  state.ui.catMenu = null;
  if (page === "graph") state.ui.graphAuto = true;
  if (page === "import") state.ui.importJson = buildExportJson();
  try { history.replaceState(null, "", "#page=" + page); } catch (e) { /* file:// optional */ }
  render();
}

function toggleRail() {
  state.compactRail = !state.compactRail;
  render();
}

function setTheme(id, silent) {
  state.theme = id;
  const prof = PROFILES.find(p => p.name === state.profile);
  if (prof) prof.theme = id;
  render();
  if (!silent) toast("Theme applied", themeDef(id).name, "success");
}

function cycleTheme() {
  const idx = THEMES.findIndex(t => t.id === state.theme);
  const next = THEMES[(idx + 1) % THEMES.length];
  setTheme(next.id);
}

function switchProfile(name) {
  if (name === state.profile) { state.ui.profileMenuOpen = false; render(); return; }
  state.profile = name;
  state.ui.profileMenuOpen = false;
  const prof = PROFILES.find(p => p.name === name);
  state.theme = prof ? prof.theme : "midnight";
  state.dirty++;
  render();
  toast("Profile switched", `Active profile: ${name}. Changes deploy automatically when you launch the game.`, "success");
}

function toggleProfileMenu(e) {
  if (e) e.stopPropagation();
  state.ui.profileMenuOpen = !state.ui.profileMenuOpen;
  state.ui.modsMenu = null;
  state.ui.pluginMenu = null;
  state.ui.catMenu = null;
  render();
}

/* ---------- deploy / purge / launch ---------- */

function setActivity(kind, pct, msg) {
  state.activity = { kind, pct, msg };
  render();
}

function sleep(ms) { return new Promise(r => setTimeout(r, ms)); }

async function startDeploy(after) {
  if (state.busy) return;
  state.busy = true;
  state.activity = { kind: "deploy", pct: 4, msg: "Scanning mods for deployment..." };
  render();
  const steps = [
    [18, "Scanning mods for deployment..."],
    [42, "Linking textures (1,284 / 3,910)..."],
    [68, "Linking meshes (3,102 / 3,910)..."],
    [86, "Writing plugins.txt & loadorder.txt..."],
    [96, "Creating Git config checkpoint..."],
  ];
  for (const [pct, msg] of steps) {
    await sleep(240);
    state.activity = { kind: "deploy", pct, msg };
    render();
  }
  await sleep(220);
  const updated = 24 + Math.min(state.dirty * 3, 40);
  state.dirty = 0;
  if (state.settings.autoCheckpoint) {
    const enabled = state.mods.filter(m => m.enabled).length;
    const enabledPlugins = state.plugins.filter(p => p.enabled).length;
    state.checkpoints.unshift(normalizeCheckpoint({
      hash: randHash(),
      msg: `Deploy: ${state.mods.length} mods (${enabled} enabled), ${enabledPlugins} plugins`,
      kind: "auto", time: dateNow(),
      summary: [
        ["chg", `${enabled} mods enabled, ${state.mods.length - enabled} disabled`],
        ["chg", `${enabledPlugins} plugins written to plugins.txt and loadorder.txt`],
        ["add", "Config snapshot stored in Git history"],
      ],
      diff: [
        ["ctx", "--- a/plugins.txt"], ["ctx", "+++ b/plugins.txt"],
        ["hunk", "@@ -1,6 +1,6 @@"],
        ["ctx", "*Skyrim.esm"], ["ctx", "*Update.esm"],
        ["add", "+Cathedral Weathers.esp"],
        ["ctx", " Skyrim Flora Overhaul.esp"],
      ],
    }));
    state.ui.cpSel = state.checkpoints[0].hash;
  }
  state.busy = false;
  state.activity = { kind: "idle", pct: 100, msg: `Deployed in ${360 + updated} ms (${updated} updated, ${3910 - updated} unchanged).` };
  render();
  toast("Deployment complete", `${updated} files updated · 3,910 hardlinked · 5,900 ms saved vs copy`, "success");
  if (after) after();
}

function askPurge() {
  if (state.busy) return;
  state.ui.modal = {
    type: "confirm", icon: "purge", tone: "warn",
    title: "Purge deployed files?",
    msg: "Skylight will remove the 3,910 files it deployed to Skyrim Data.\nUnmanaged game files are not touched. You can Deploy again at any time.",
    confirmText: "Purge files", danger: false,
    onConfirm: async () => {
      state.ui.modal = null;
      state.busy = true;
      state.activity = { kind: "deploy", pct: 12, msg: "Purging deployed files..." };
      render();
      await sleep(400);
      state.activity = { kind: "deploy", pct: 64, msg: "Purging: 2,480 / 3,910" };
      render();
      await sleep(400);
      state.busy = false;
      state.activity = { kind: "idle", pct: 100, msg: "Purged 3,910 deployed files." };
      render();
      toast("Purge complete", "Removed 3,910 deployed files from Skyrim Data.", "success");
    },
  };
  render();
}

function launchTarget(name) {
  if (state.busy) return;
  if (state.dirty > 0 && state.settings.autoDeployOnLaunch && name !== "LOOT") {
    toast("Auto-deploying before launch", `${state.dirty} pending change(s) applied first…`, "info");
    startDeploy(() => toast(`Launched ${name}`, "Auto-deploy finished. Process started.", "success"));
    return;
  }
  toast(`Launched ${name}`, name === "SKSE64" ? "skse64_loader.exe started." : `${name} started.`, "success");
}

function openLaunchConfig() {
  state.ui.modal = {
    type: "confirm", icon: "settings", tone: "info",
    title: "Configure launch options",
    msg: "The primary Launch button is at the top of the sidebar. The small buttons in the top bar launch your other tools.\nIn the real app this opens the editor for executable path, arguments, working folder and pin order.",
    confirmText: "Got it", hideCancel: true,
    onConfirm: () => { state.ui.modal = null; render(); },
  };
  render();
}

/* ---------- overlays (modals, drawer, menus) ---------- */

function renderOverlays() {
  const host = document.getElementById("overlays");
  let html = "";

  if (state.ui.profileMenuOpen) {
    const items = PROFILES.map(p => `
      <button class="menu-item" onclick="switchProfile('${esc(p.name)}')">
        <span class="avatar">${esc(p.name.slice(0, 1))}</span>
        <span><span>${esc(p.name)}</span><span class="mitem-sub">${esc(themeDef(p.theme).name)}</span></span>
        ${p.name === state.profile ? `<span class="mcheck">${icon("check")}</span>` : ""}
      </button>`).join("");
    html += `<div class="ctx-backdrop" onclick="closeMenus()"></div>
      <div class="profile-menu">
        <div class="menu-head">Profiles</div>
        ${items}
        <div class="menu-sep"></div>
        <button class="menu-item" onclick="closeMenus();toast('Profile manager','Create, rename, duplicate, or theme profiles — opens as a modal in the real app.','info')">${icon("plus")} New profile…</button>
      </div>`;
  }

  if (state.ui.catMenu) {
    const m = state.ui.catMenu;
    const counts = {};
    state.mods.forEach(x => { counts[x.category] = (counts[x.category] || 0) + 1; });
    const allOn = state.ui.modsCats.size === 0;
    const rows = `<button class="cat-opt${allOn ? " on" : ""}" onclick="setModsCategory('All')">
        <span class="cbox${allOn ? " on" : ""}">${icon("check")}</span>
        <span class="co-name">All categories</span><span class="co-cnt">${state.mods.length}</span>
      </button>
      <div class="menu-sep"></div>` +
      CATEGORIES.map(c => {
        const on = state.ui.modsCats.has(c.name);
        return `<button class="cat-opt${on ? " on" : ""}" onclick="toggleModsCategory('${esc(c.name)}')">
          <span class="cbox${on ? " on" : ""}">${icon("check")}</span>
          <span class="dot" style="background:${c.color}"></span>
          <span class="co-name">${esc(c.name)}</span><span class="co-cnt">${counts[c.name] || 0}</span>
        </button>`;
      }).join("");
    const left = Math.max(8, Math.min(m.x, window.innerWidth - 268));
    const top = Math.max(8, Math.min(m.y, window.innerHeight - 396));
    html += `<div class="ctx-backdrop" onclick="closeCatMenu()"></div>
      <div class="cat-menu" style="left:${left}px;top:${top}px" role="menu" aria-label="Filter by category">
        <div class="menu-head">Filter by category</div>
        ${rows}
        <div class="menu-sep"></div>
        <button class="cat-opt cat-clear" onclick="setModsCategory('All')" ${allOn ? "disabled" : ""}>${icon("x")}<span class="co-name">Clear filter</span></button>
      </div>`;
  }

  if (state.ui.modal) html += modalHtml();

  if (state.ui.modsDetails) html += drawerHtml();

  if (state.ui.modsMenu) {
    const m = state.ui.modsMenu;
    const mod = state.mods.find(x => x.id === m.modId);
    if (mod) {
      const st = modStats(mod);
      const items = [
        ["toggle", mod.enabled ? "Disable mod" : "Enable mod", "Space", `toggleMod('${mod.id}')`],
        ["arrowUp", "Move priority up", "Ctrl+↑", `moveMod('${mod.id}', -1)`],
        ["arrowDown", "Move priority down", "Ctrl+↓", `moveMod('${mod.id}', 1)`],
        ["top", "Move to top", "", `moveModToEdge('${mod.id}', true)`],
        ["bottom", "Move to bottom", "", `moveModToEdge('${mod.id}', false)`],
        null,
        ["palette", "Set category / color…", "", `openCategoryDialog(['${mod.id}'])`],
        ["info", "Details & conflicts", "", `openDetails('${mod.id}')`],
        null,
        ["refresh", "Reinstall from archive", "", `reinstallMod('${mod.id}')`],
        ["trash", "Remove from list", "Del", `askRemoveMods(['${mod.id}'])`, "danger"],
      ];
      html += ctxMenuHtml(m.x, m.y, items);
    }
  }

  if (state.ui.pluginMenu) {
    const m = state.ui.pluginMenu;
    const p = state.plugins[m.idx];
    if (p) {
      const items = [
        ["toggle", p.enabled ? "Disable plugin" : "Enable plugin", "Space", `togglePlugin(${m.idx})`, "", p.base],
        ["arrowUp", "Move load order up", "Ctrl+↑", `movePlugin(${m.idx}, -1)`, "", p.base],
        ["arrowDown", "Move load order down", "Ctrl+↓", `movePlugin(${m.idx}, 1)`, "", p.base],
      ];
      html += ctxMenuHtml(m.x, m.y, items);
    }
  }

  host.innerHTML = html;
}

function closeMenus() {
  state.ui.profileMenuOpen = false;
  state.ui.modsMenu = null;
  state.ui.pluginMenu = null;
  state.ui.catMenu = null;
  render();
}

function ctxMenuHtml(x, y, items) {
  const w = 232, h = items.length * 32 + 14;
  const left = Math.max(8, Math.min(x, window.innerWidth - w - 8));
  const top = Math.max(8, Math.min(y, window.innerHeight - h - 8));
  const rows = items.map(it => it === null
    ? `<div class="menu-sep"></div>`
    : `<button class="ctx-item ${it[4] || ""}" onclick="closeMenus();${it[3]}" ${it[5] ? "disabled" : ""}>
        ${icon(it[0])}<span>${esc(it[1])}</span>${it[2] ? `<span class="kbd">${esc(it[2])}</span>` : ""}
      </button>`).join("");
  return `<div class="ctx-backdrop" onclick="closeMenus()" oncontextmenu="event.preventDefault();closeMenus()"></div>
    <div class="ctx-menu" style="left:${left}px;top:${top}px">${rows}</div>`;
}

function modalHtml() {
  const m = state.ui.modal;
  if (m.type === "confirm") {
    return `<div class="modal-backdrop" onclick="modalBackdrop(event)">
      <div class="modal" role="dialog" aria-modal="true">
        <div class="modal-head">
          <div class="modal-icon ${m.tone || ""}">${icon(m.icon || "info")}</div>
          <div><div class="modal-title">${esc(m.title)}</div></div>
        </div>
        <div class="modal-body">${m.msgHtml || esc(m.msg).replace(/\n/g, "<br>")}</div>
        <div class="modal-foot">
          ${m.hideCancel ? "" : `<button class="btn ghost" onclick="closeModal()">Cancel</button>`}
          <button class="btn ${m.danger ? "primary danger-solid" : "primary"}" onclick="confirmModal()">${esc(m.confirmText || "Confirm")}</button>
        </div>
      </div>
    </div>`;
  }
  if (m.type === "category") {
    const list = CATEGORIES.map(c => `
      <button class="modal-list-item" onclick="assignCategory('${esc(c.name)}')">
        <span class="dot" style="width:9px;height:9px;border-radius:50%;background:${c.color};flex:0 0 auto"></span>
        <span style="flex:1">${esc(c.name)}</span>
        ${m.current === c.name ? `<span style="color:var(--accent)">${icon("check")}</span>` : ""}
      </button>`).join("");
    return `<div class="modal-backdrop" onclick="modalBackdrop(event)">
      <div class="modal" role="dialog" aria-modal="true">
        <div class="modal-head">
          <div class="modal-icon">${icon("palette")}</div>
          <div><div class="modal-title">Set category</div><div class="modal-sub">${m.targets.length} mod(s) selected</div></div>
        </div>
        <div class="modal-list">${list}</div>
        <div class="modal-foot"><button class="btn ghost" onclick="closeModal()">Cancel</button></div>
      </div>
    </div>`;
  }
  if (m.type === "install") {
    const list = ARCHIVES.map((a, i) => `
      <button class="modal-list-item" onclick="installArchive(${i})">
        ${icon("package")}
        <span style="flex:1;min-width:0"><span style="font-weight:600">${esc(a.file)}</span><span class="mitem-sub" style="display:block;font-size:10.5px;color:var(--muted)">${esc(a.name)} · ${esc(a.size)}${a.fomod ? " · FOMOD installer" : ""}</span></span>
        <span class="btn xs outline">Install</span>
      </button>`).join("");
    return `<div class="modal-backdrop" onclick="modalBackdrop(event)">
      <div class="modal" role="dialog" aria-modal="true">
        <div class="modal-head">
          <div class="modal-icon">${icon("download")}</div>
          <div><div class="modal-title">Install Mod</div><div class="modal-sub">Paste a Nexus Mods link or an nxm:// link, or pick a downloaded archive.</div></div>
        </div>
        <div class="install-link-wrap">
          <div class="link-row">
            <div class="search">${icon("external")}<input id="install-link" placeholder="nexusmods.com/skyrimspecialedition/mods/3863 or nxm://…" value="${esc(state.ui.installLink)}" oninput="onInstallLink(this.value)" autocomplete="off" spellcheck="false"></div>
            <button class="btn primary" onclick="installFromLink()" ${state.busy ? "disabled" : ""}>${icon("external")} Open</button>
          </div>
          ${state.ui.installError
            ? `<div class="link-error">${icon("alert")}<span>${esc(state.ui.installError)}</span></div>`
            : `<div class="form-hint">A Nexus page link opens the mod in the Mini-Browser. An nxm:// link does the same and selects the file from the link. Closing the Mini-Browser adds the file to the download queue.</div>`}
        </div>
        <div class="section-label" style="padding:6px 18px 2px">Or install a downloaded archive</div>
        <div class="modal-list">${list}</div>
        <div class="modal-foot"><button class="btn ghost" onclick="closeModal()">Cancel</button></div>
      </div>
    </div>`;
  }
  if (m.type === "minibrowser") {
    const mod = m.mod;
    const f = mod.files[m.fileIdx] || mod.files[0];
    const rows = mod.files.map((file, i) => `<div class="bx-file${i === m.fileIdx ? " pick" : ""}">
        <div class="bx-file-body">
          <div class="bx-file-name" title="${esc(file.name)}">${esc(file.name)}</div>
          <div class="bx-file-meta">v${esc(file.version)} · ${esc(file.size)}${i === m.fileIdx && m.fileId ? ` · file #${m.fileId} from your link` : ""}</div>
        </div>
        <button class="btn xs outline" onclick="miniPickFile(${i})">${i === m.fileIdx ? `${icon("check")} Selected` : "Select"}</button>
      </div>`).join("");
    return `<div class="modal-backdrop" onclick="miniBackdrop(event)">
      <div class="modal browser-modal" role="dialog" aria-modal="true" aria-label="Mini-Browser">
        <div class="browser-bar">
          <div class="browser-dots"><span></span><span></span><span></span></div>
          <div class="browser-url" title="${esc(m.url)}">${icon("shield")}<span>${esc(m.url)}</span></div>
          <button class="icon-btn sm" onclick="closeMiniBrowser()" title="Close and queue the download" aria-label="Close and queue the download">${icon("x")}</button>
        </div>
        <div class="browser-page" data-scroll="browser">
          <div class="bx-hero">
            <span class="avatar" style="width:40px;height:40px;border-radius:10px;font-size:16px">${esc(mod.title.slice(0, 1))}</span>
            <div style="flex:1;min-width:0">
              <div class="bx-title">${esc(mod.title)}</div>
              <div class="bx-sub">by ${esc(mod.author)} · Mod #${mod.modId} · ${esc(mod.category)} · ${esc(mod.downloads)} downloads</div>
            </div>
            ${m.kind === "nxm" ? `<span class="pill accent">nxm:// link</span>` : `<span class="pill">Nexus page</span>`}
          </div>
          <p class="bx-desc">${esc(mod.desc)}</p>
          <div class="bx-files">${rows}</div>
          <div class="bx-note">${icon("info")}<span>Free accounts use Slow Download. If you close this window, the selected file is added to the download queue.</span></div>
        </div>
        <div class="browser-foot">
          <span class="bx-foot-hint">${icon("download")} ${esc(f ? f.name : "")}</span>
          <button class="btn outline" onclick="miniQueueDownload()" ${state.busy ? "disabled" : ""}>${icon("download")} Slow Download</button>
          <button class="btn primary" onclick="miniDirectDownload()" ${state.busy ? "disabled" : ""}>${icon("bolt")} Fast Download</button>
        </div>
      </div>
    </div>`;
  }
  return "";
}

function modalBackdrop(e) {
  if (e.target === e.currentTarget) closeModal();
}
function miniBackdrop(e) {
  if (e.target === e.currentTarget) closeMiniBrowser();
}
function closeModal() {
  state.ui.modal = null;
  render();
}
function confirmModal() {
  const m = state.ui.modal;
  state.ui.modal = null;
  render();
  if (m && typeof m.onConfirm === "function") m.onConfirm();
}

/* ==========================================================================
   Page: Mods
   ========================================================================== */

function visibleMods() {
  let list = state.mods.map((m, i) => ({ m, idx: i }));
  const q = state.ui.modsSearch.trim().toLowerCase();
  if (q) {
    list = list.filter(({ m }) =>
      (m.name + " " + (m.author || "") + " " + m.category + " " + (m.plugins || []).join(" ") + " " + m.source).toLowerCase().includes(q));
  }
  if (state.ui.modsCats.size) list = list.filter(({ m }) => state.ui.modsCats.has(m.category));
  const st = state.c.stats;
  const confCount = m => { const s = st.get(m.id); return s ? s.wins.length + s.losses.length : 0; };
  if (state.ui.modsSort === "name") list.sort((a, b) => a.m.name.localeCompare(b.m.name));
  else if (state.ui.modsSort === "conflicts") list.sort((a, b) => confCount(b.m) - confCount(a.m) || a.idx - b.idx);
  else if (state.ui.modsSort === "category") list.sort((a, b) => a.m.category.localeCompare(b.m.category) || a.idx - b.idx);
  return list;
}

function modRowHtml(mod) {
  const idx = state.mods.indexOf(mod);
  const st = modStats(mod);
  const sel = state.ui.modsSelected.has(mod.id);
  const wins = st.wins.length, losses = st.losses.length;
  let conflictCell;
  if (!mod.enabled) conflictCell = `<span class="clean">—</span>`;
  else if (wins + losses === 0) conflictCell = `<span class="clean">Clean</span>`;
  else {
    const total = wins + losses;
    conflictCell = `<span class="cbar" title="${wins} winning / ${losses} losing files"><span class="w" style="width:${(wins / total) * 100}%"></span><span class="l" style="width:${(losses / total) * 100}%"></span></span>` +
      (wins ? `<span class="cw">+${wins}</span>` : "") + (losses ? `<span class="cl">−${losses}</span>` : "");
  }
  const pluginsHtml = mod.plugins.length
    ? `<span class="plugin-chip" title="${esc(mod.plugins.join(", "))}">${esc(mod.plugins[0])}</span>${mod.plugins.length > 1 ? `<span class="plugin-chip more">+${mod.plugins.length - 1}</span>` : ""}`
    : `<span class="clean">—</span>`;
  return `<div class="mrow grid-mods${mod.enabled ? "" : " disabled"}${sel ? " selected" : ""}" onclick="selectMod('${mod.id}', event)" oncontextmenu="openModMenu(event,'${mod.id}')">
    <div class="c-prio"><span class="grip">${icon("grip")}</span><span class="idx">${String(idx).padStart(2, "0")}</span></div>
    <div class="c-on"><button class="switch${mod.enabled ? " on" : ""}" role="switch" aria-checked="${mod.enabled}" aria-label="Enable ${esc(mod.name)}" onclick="event.stopPropagation();toggleMod('${mod.id}')"></button></div>
    <div class="c-name"><button class="mname" onclick="event.stopPropagation();openDetails('${mod.id}')" title="${esc(mod.name)}">${esc(mod.name)}</button><span class="msub">${esc(mod.author || "Unknown")} · v${esc(mod.version)} · ${mod.files.toLocaleString("en-US")} files</span></div>
    <div class="c-cat">${catPill(mod.category)}</div>
    <div class="conflict-cell">${conflictCell}</div>
    <div class="c-plugins">${pluginsHtml}</div>
    <div class="c-src"><span class="src-cell">${esc(mod.source)}</span></div>
  </div>`;
}

function modsPageHtml() {
  const all = state.mods.map(m => ({ m, idx: state.mods.indexOf(m) }));
  const visible = visibleMods();
  const enabled = state.mods.filter(m => m.enabled).length;
  const totalFiles = state.mods.reduce((a, m) => a + m.files, 0);
  const selCount = state.ui.modsSelected.size;
  const visSel = visible.filter(({ m }) => state.ui.modsSelected.has(m.id)).length;
  const allSel = visible.length > 0 && visSel === visible.length;
  const someSel = visSel > 0 && !allSel;

  const catCounts = {};
  state.mods.forEach(m => { catCounts[m.category] = (catCounts[m.category] || 0) + 1; });
  const chips = `<button class="chip${state.ui.modsCats.size === 0 ? " active" : ""}" onclick="setModsCategory('All')">All <span class="cnt">${state.mods.length}</span></button>` +
    CATEGORIES.map(c => `<button class="chip${state.ui.modsCats.has(c.name) ? " active" : ""}" onclick="toggleModsCategory('${esc(c.name)}')"><span class="dot" style="background:${c.color}"></span>${esc(c.name)} <span class="cnt">${catCounts[c.name] || 0}</span></button>`).join("");
  const catCount = state.ui.modsCats.size;
  const catDrop = `<button class="cat-drop${catCount ? " on" : ""}" onclick="toggleCatMenu(event)" title="Filter by category" aria-haspopup="true" aria-expanded="${state.ui.catMenu ? "true" : "false"}">
        ${icon("filter")}<span>Categories</span>${icon("chevronDown")}
        ${catCount ? `<span class="cat-bubble">${catCount}</span>` : ""}
      </button>`;

  const batch = selCount > 0 ? `<div class="batchbar">
      <span class="batch-count">${selCount} selected</span>
      <button class="btn subtle sm" onclick="batchSetEnabled(true)">Enable</button>
      <button class="btn subtle sm" onclick="batchSetEnabled(false)">Disable</button>
      <div class="sep"></div>
      <button class="btn subtle sm" onclick="batchMove(-1)" title="Move up">${icon("arrowUp")} Up</button>
      <button class="btn subtle sm" onclick="batchMove(1)" title="Move down">${icon("arrowDown")} Down</button>
      <button class="icon-btn sm bordered" onclick="batchMoveEdge(true)" title="Move to top" aria-label="Move to top">${icon("top")}</button>
      <button class="icon-btn sm bordered" onclick="batchMoveEdge(false)" title="Move to bottom" aria-label="Move to bottom">${icon("bottom")}</button>
      <div class="sep"></div>
      <button class="btn subtle sm" onclick="openCategoryDialog(Array.from(state.ui.modsSelected))">${icon("palette")} Category</button>
      <button class="btn subtle sm danger" onclick="askRemoveMods(Array.from(state.ui.modsSelected))">${icon("trash")} Remove</button>
      <span class="spacer"></span>
      <button class="icon-btn sm" onclick="clearModSelection()" title="Clear selection" aria-label="Clear selection">${icon("x")}</button>
    </div>` : "";

  const rows = visible.length ? visible.map(({ m }) => modRowHtml(m)).join("")
    : `<div class="empty">${icon("search")}<div>No mods match your filter.</div><button class="btn outline sm" onclick="resetModsFilter()">Clear filters</button></div>`;

  return `<div class="page-inner fill" data-scroll="page">
    <div class="page-head">
      <div class="ph-text">
        <div class="title-row">
          <h1 class="page-title">Mods</h1>
          <span class="pill">${state.mods.length} mods</span>
          <span class="pill good">${enabled} active</span>
          <span class="pill ${state.c.conflicts.size ? "warn" : "good"}">${state.c.conflicts.size} conflicts</span>
          <span class="pill">${totalFiles.toLocaleString("en-US")} files</span>
        </div>
        <p class="page-sub">Lower rows win conflicts. Toggle mods, drag priorities, and click a mod name to inspect files.</p>
      </div>
      <div class="head-actions">
        <button class="btn primary" onclick="openInstallDialog()" ${state.busy ? "disabled" : ""}>${icon("download")} Install Mod</button>
        <button class="btn outline" onclick="addFolderMod()" ${state.busy ? "disabled" : ""}>${icon("folder")} Add Folder</button>
        <button class="btn outline" onclick="openCategoryManager()">${icon("palette")} Categories</button>
      </div>
    </div>
    <div class="toolbar">
      <div class="search">${icon("search")}<input id="mods-search" placeholder="Filter by name, author, plugin or source…" value="${esc(state.ui.modsSearch)}" oninput="onModsSearch(this.value)" autocomplete="off"><span class="kbd">/</span></div>
      <div class="cat-filters">${chips}</div>
      <div class="cat-drop-wrap">${catDrop}</div>
      <select class="select" onchange="setModsSort(this.value)" aria-label="Sort mods">
        <option value="priority"${state.ui.modsSort === "priority" ? " selected" : ""}>Sort: Priority</option>
        <option value="name"${state.ui.modsSort === "name" ? " selected" : ""}>Sort: Name A–Z</option>
        <option value="conflicts"${state.ui.modsSort === "conflicts" ? " selected" : ""}>Sort: Conflicts first</option>
        <option value="category"${state.ui.modsSort === "category" ? " selected" : ""}>Sort: Category</option>
      </select>
    </div>
    ${batch}
    <div class="card table-card">
      <div class="tbl-head-row grid-mods">
        <div>#</div>
        <div class="center"><button class="cbox${allSel ? " on" : someSel ? " mixed" : ""}" onclick="toggleSelectAllVisible()" title="Select all visible" aria-label="Select all visible">${icon(someSel ? "x" : "check")}</button></div>
        <div>Mod Name</div>
        <div class="c-cat">Category</div>
        <div>Conflicts</div>
        <div class="c-plugins">Plugins</div>
        <div class="c-src">Source</div>
      </div>
      <div class="tbl-scroll" data-scroll="mods-table">${rows}</div>
      <div class="table-foot">
        <span>Showing ${visible.length} of ${state.mods.length} mods · ${enabled} active · ${state.c.conflicts.size} conflicts · ${selCount} selected</span>
        <span class="hints"><span><b>Click</b> select</span><span><b>Name</b> details</span><span><b>Right-click</b> actions</span><span><b>Space</b> toggle</span></span>
      </div>
    </div>
  </div>`;
}

function onModsSearch(v) { state.ui.modsSearch = v; render(); }
function setModsCategory(c) { state.ui.modsCats.clear(); render(); }
function toggleModsCategory(c) {
  const s = state.ui.modsCats;
  if (s.has(c)) s.delete(c); else s.add(c);
  render();
}
function toggleCatMenu(e) {
  if (e) e.stopPropagation();
  const r = e.currentTarget.getBoundingClientRect();
  state.ui.catMenu = state.ui.catMenu ? null : { x: r.left, y: r.bottom + 6 };
  render();
}
function closeCatMenu() { state.ui.catMenu = null; render(); }
function setModsSort(v) { state.ui.modsSort = v; render(); }
function resetModsFilter() { state.ui.modsSearch = ""; state.ui.modsCats.clear(); state.ui.catMenu = null; render(); }

function selectMod(id, event) {
  if (event && event.target.closest("button")) return;
  const s = state.ui.modsSelected;
  if (s.has(id)) s.delete(id); else s.add(id);
  render();
}
function clearModSelection() { state.ui.modsSelected.clear(); render(); }
function toggleSelectAllVisible() {
  const visible = visibleMods();
  const allSel = visible.length > 0 && visible.every(({ m }) => state.ui.modsSelected.has(m.id));
  if (allSel) visible.forEach(({ m }) => state.ui.modsSelected.delete(m.id));
  else visible.forEach(({ m }) => state.ui.modsSelected.add(m.id));
  render();
}

function toggleMod(id) {
  if (state.busy) return;
  const m = state.mods.find(x => x.id === id);
  if (!m) return;
  m.enabled = !m.enabled;
  state.plugins.forEach(p => { if (p.modId === id && !p.base) p.enabled = m.enabled; });
  state.dirty++;
  render();
}

function moveMod(id, delta) {
  if (state.busy) return;
  const idx = state.mods.findIndex(m => m.id === id);
  if (idx < 0) return;
  const target = Math.max(0, Math.min(state.mods.length - 1, idx + delta));
  if (target === idx) return;
  const [m] = state.mods.splice(idx, 1);
  state.mods.splice(target, 0, m);
  state.dirty++;
  render();
}

function moveModToEdge(id, toTop) {
  if (state.busy) return;
  const idx = state.mods.findIndex(m => m.id === id);
  if (idx < 0) return;
  const [m] = state.mods.splice(idx, 1);
  if (toTop) state.mods.unshift(m); else state.mods.push(m);
  state.dirty++;
  render();
}

function batchSetEnabled(on) {
  if (state.busy) return;
  const ids = new Set(state.ui.modsSelected);
  state.mods.forEach(m => {
    if (!ids.has(m.id)) return;
    m.enabled = on;
    state.plugins.forEach(p => { if (p.modId === m.id && !p.base) p.enabled = on; });
  });
  state.dirty++;
  render();
  toast(`${on ? "Enabled" : "Disabled"} ${ids.size} mod(s)`, "", "info");
}

function batchMove(delta) {
  if (state.busy) return;
  const ids = state.ui.modsSelected;
  if (ids.size === 0) return;
  const arr = state.mods;
  if (delta < 0) {
    for (let i = 1; i < arr.length; i++) {
      if (ids.has(arr[i].id) && !ids.has(arr[i - 1].id)) { const t = arr[i - 1]; arr[i - 1] = arr[i]; arr[i] = t; }
    }
  } else {
    for (let i = arr.length - 2; i >= 0; i--) {
      if (ids.has(arr[i].id) && !ids.has(arr[i + 1].id)) { const t = arr[i + 1]; arr[i + 1] = arr[i]; arr[i] = t; }
    }
  }
  state.dirty++;
  render();
}

function batchMoveEdge(toTop) {
  if (state.busy) return;
  const ids = state.ui.modsSelected;
  if (ids.size === 0) return;
  const moving = state.mods.filter(m => ids.has(m.id));
  const staying = state.mods.filter(m => !ids.has(m.id));
  state.mods = toTop ? moving.concat(staying) : staying.concat(moving);
  state.dirty++;
  render();
}

function openModMenu(event, id) {
  event.preventDefault();
  state.ui.modsMenu = { x: event.clientX, y: event.clientY, modId: id };
  renderOverlays();
}

function openDetails(id) {
  state.ui.modsMenu = null;
  state.ui.modsDetails = id;
  render();
}
function closeDetails() { state.ui.modsDetails = null; render(); }

function drawerHtml() {
  const mod = state.mods.find(m => m.id === state.ui.modsDetails);
  if (!mod) return "";
  const idx = state.mods.indexOf(mod);
  const st = modStats(mod);
  const catOptions = CATEGORIES.map(c => `<option value="${esc(c.name)}"${c.name === mod.category ? " selected" : ""}>${esc(c.name)}</option>`).join("");
  const winRows = st.wins.map(p => {
    const c = state.c.conflicts.get(p);
    return `<div class="file-row"><span class="tag win">WIN</span><span class="fr-path" title="${esc(p)}">${esc(p)}</span></div>`;
  }).join("");
  const lossRows = st.losses.map(p => {
    const c = state.c.conflicts.get(p);
    return `<div class="file-row"><span class="tag loss">LOST</span><span class="fr-path" title="${esc(p)}">${esc(p)}</span></div>`;
  }).join("");
  const conflictSection = (st.wins.length + st.losses.length === 0)
    ? `<div class="file-row"><span class="fr-path">No conflicting files${mod.enabled ? "" : " (mod is disabled)"}</span></div>`
    : `${st.wins.length ? `<div class="section-label">Wins over ${st.wins.length} file(s)</div><div class="file-list">${winRows}</div>` : ""}
       ${st.losses.length ? `<div class="section-label" style="margin-top:10px">Loses to ${st.losses.length} file(s)</div><div class="file-list">${lossRows}</div>` : ""}`;
  return `<div class="drawer-backdrop" onclick="closeDetails()"></div>
  <aside class="drawer" role="dialog" aria-label="Mod details">
    <div class="drawer-head">
      <div style="flex:1;min-width:0">
        <div class="drawer-title">${esc(mod.name)}</div>
        <div class="drawer-sub">${esc(mod.author || "Unknown")} · v${esc(mod.version)} · ${esc(mod.source)}</div>
      </div>
      <button class="icon-btn sm" onclick="closeDetails()" aria-label="Close">${icon("x")}</button>
    </div>
    <div class="drawer-body">
      <div class="meta-grid">
        <div class="meta-cell"><div class="mk">Priority</div><div class="mv mono">#${String(idx).padStart(2, "0")}</div></div>
        <div class="meta-cell"><div class="mk">Files</div><div class="mv mono">${mod.files.toLocaleString("en-US")}</div></div>
        <div class="meta-cell"><div class="mk">Category</div><div class="mv">${catPill(mod.category)}</div></div>
        <div class="meta-cell"><div class="mk">State</div><div class="mv" style="color:${mod.enabled ? "var(--win)" : "var(--muted)"}">${mod.enabled ? "Enabled" : "Disabled"}</div></div>
      </div>
      <div>
        <div class="section-label">Category</div>
        <select class="select" style="width:100%" onchange="setModCategory('${mod.id}', this.value)">${catOptions}</select>
      </div>
      <div>
        <div class="section-label">Conflicts</div>
        ${conflictSection}
      </div>
      ${mod.plugins.length ? `<div><div class="section-label">Plugins (${mod.plugins.length})</div><div class="file-list">${mod.plugins.map(p => `<div class="file-row"><span class="fr-path">${esc(p)}</span></div>`).join("")}</div></div>` : ""}
      <div>
        <div class="section-label">Notes</div>
        <textarea class="textarea" id="drawer-notes" rows="3" style="width:100%" placeholder="Add a note about this mod…" onchange="setModNotes('${mod.id}', this.value)">${esc(mod.notes || "")}</textarea>
      </div>
    </div>
    <div class="drawer-foot">
      <button class="btn outline sm" onclick="toggleMod('${mod.id}')">${icon(mod.enabled ? "pause" : "play")} ${mod.enabled ? "Disable" : "Enable"}</button>
      <button class="icon-btn sm bordered" onclick="moveMod('${mod.id}', -1)" title="Move up" aria-label="Move up">${icon("arrowUp")}</button>
      <button class="icon-btn sm bordered" onclick="moveMod('${mod.id}', 1)" title="Move down" aria-label="Move down">${icon("arrowDown")}</button>
      <button class="btn outline sm" onclick="reinstallMod('${mod.id}')">${icon("refresh")} Reinstall</button>
      <span class="spacer"></span>
      <button class="btn sm danger" onclick="askRemoveMods(['${mod.id}'])">${icon("trash")} Remove</button>
    </div>
  </aside>`;
}

function setModCategory(id, name) {
  const m = state.mods.find(x => x.id === id);
  if (!m) return;
  m.category = name;
  render();
  toast("Category updated", `${m.name} → ${name}`, "success");
}

function openCategoryDialog(targets) {
  state.ui.modsMenu = null;
  if (!targets.length) return;
  const one = targets.length === 1 ? state.mods.find(m => m.id === targets[0]) : null;
  state.ui.modal = { type: "category", targets, current: one ? one.category : null };
  render();
}
function assignCategory(name) {
  const m = state.ui.modal;
  state.ui.modal = null;
  if (m && m.type === "category") {
    m.targets.forEach(id => { const mod = state.mods.find(x => x.id === id); if (mod) mod.category = name; });
    render();
    toast("Category assigned", `${m.targets.length} mod(s) → ${name}`, "success");
  } else render();
}
function setModNotes(id, val) {
  const m = state.mods.find(x => x.id === id);
  if (m) m.notes = val;
}

function reinstallMod(id) {
  const m = state.mods.find(x => x.id === id);
  if (!m || state.busy) return;
  state.dirty++;
  render();
  toast("Mod reinstalled", `${m.name} extracted again (${m.files.toLocaleString("en-US")} files).`, "success");
}

function askRemoveMods(ids) {
  if (state.busy || !ids.length) return;
  const names = ids.map(id => { const m = state.mods.find(x => x.id === id); return m ? m.name : ""; }).filter(Boolean);
  state.ui.modal = {
    type: "confirm", icon: "trash", tone: "danger", danger: true,
    title: ids.length === 1 ? "Remove mod from list?" : `Remove ${ids.length} mods from list?`,
    msgHtml: ids.length === 1
      ? `Remove <strong>${esc(names[0])}</strong> from the mod list?\nStaging files stay on disk unless you also delete them.`
      : `Remove these mods from the list?\n<strong>${ids.map(esc).slice(0, 6).join("<br>")}${ids.length > 6 ? "<br>…" : ""}</strong>`,
    confirmText: ids.length === 1 ? "Remove" : `Remove ${ids.length} mods`,
    onConfirm: () => {
      const set = new Set(ids);
      state.mods = state.mods.filter(m => !set.has(m.id));
      state.plugins = state.plugins.filter(p => !(p.modId && set.has(p.modId)));
      ids.forEach(id => state.ui.modsSelected.delete(id));
      if (ids.includes(state.ui.modsDetails)) state.ui.modsDetails = null;
      state.dirty++;
      render();
      toast("Removed from list", `${ids.length} mod(s) removed. Staging files kept.`, "success");
    },
  };
  render();
}

function openInstallDialog() {
  if (state.busy) return;
  state.ui.installLink = "";
  state.ui.installError = "";
  state.ui.modal = { type: "install" };
  render();
}

function onInstallLink(v) {
  state.ui.installLink = v;
  state.ui.installError = "";
  render();
}

function parseNexusLink(input) {
  const raw = String(input || "").trim();
  if (!raw) return { error: "Paste a Nexus Mods link or an nxm:// link first." };
  let kind = "", domain = "", modId = 0, fileId = null;
  if (/^nxm:\/\//i.test(raw)) {
    kind = "nxm";
    const m = raw.match(/^nxm:\/\/([^/]+)\/mods\/(\d+)(?:\/files\/(\d+))?/i);
    if (!m) return { error: "That nxm:// link is missing the mod number. Expected nxm://skyrimspecialedition/mods/<id>/files/<id>." };
    domain = m[1].toLowerCase();
    modId = parseInt(m[2], 10);
    fileId = m[3] ? parseInt(m[3], 10) : null;
  } else {
    let u;
    try { u = new URL(raw.includes("://") ? raw : "https://" + raw); } catch (e) { return { error: "That does not look like a valid link." }; }
    if (!/(^|\.)nexusmods\.com$/i.test(u.hostname)) return { error: "Use a nexusmods.com mod page link or an nxm:// link." };
    const segs = u.pathname.split("/").filter(Boolean);
    const modsIdx = segs.findIndex(s => s.toLowerCase() === "mods");
    if (modsIdx < 0 || !segs[modsIdx + 1] || !/^\d+$/.test(segs[modsIdx + 1])) {
      return { error: "The link has no mod number. Example: https://www.nexusmods.com/skyrimspecialedition/mods/3863" };
    }
    domain = (segs[0] || "skyrimspecialedition").toLowerCase();
    modId = parseInt(segs[modsIdx + 1], 10);
    const fid = u.searchParams.get("file_id");
    if (fid && /^\d+$/.test(fid)) fileId = parseInt(fid, 10);
    kind = "url";
  }
  if (domain !== "skyrimspecialedition") {
    return { error: `That link is for '${domain}'. Skylight only manages Skyrim Special Edition.` };
  }
  return { kind, domain, modId, fileId };
}

function resolveNexusMod(parsed) {
  let mod = NEXUS_RESULTS.find(x => x.modId === parsed.modId);
  if (!mod) {
    mod = {
      modId: parsed.modId, title: `Nexus Mod #${parsed.modId}`, author: "Nexus author",
      downloads: "—", endorsements: "—", category: "General", desc: "Mod page loaded from the pasted link.",
      files: [
        { name: parsed.fileId ? `Mod ${parsed.modId} - File ${parsed.fileId}.zip` : `Mod ${parsed.modId} - Main File.zip`, version: "1.0", size: "124 MB" },
        { name: `Mod ${parsed.modId} - Optional Patch.zip`, version: "1.0", size: "18 MB" },
      ],
    };
  }
  return mod;
}

function installFromLink() {
  if (state.busy) return;
  const raw = state.ui.installLink.trim();
  const parsed = parseNexusLink(raw);
  if (parsed.error) {
    state.ui.installError = parsed.error;
    render();
    toast("Link not recognised", parsed.error, "warning");
    return;
  }
  const mod = resolveNexusMod(parsed);
  const url = parsed.kind === "nxm" ? raw : `https://www.nexusmods.com/skyrimspecialedition/mods/${parsed.modId}`;
  state.ui.installLink = "";
  state.ui.installError = "";
  state.ui.modal = { type: "minibrowser", mod, fileIdx: 0, fileId: parsed.fileId, kind: parsed.kind, url };
  render();
  const inList = state.mods.some(m => m.name === mod.title);
  toast("Mini-Browser opened", inList ? `${mod.title} is already in your mod list.` : `Loaded '${mod.title}' from your link.`, inList ? "info" : "success");
}

function miniPickFile(i) {
  const m = state.ui.modal;
  if (!m || m.type !== "minibrowser") return;
  if (!m.mod.files[i]) return;
  m.fileIdx = i;
  render();
}

function queueMiniBrowser(closeAfter) {
  const m = state.ui.modal;
  if (!m || m.type !== "minibrowser") return;
  const mod = m.mod;
  const f = mod.files[m.fileIdx] || mod.files[0];
  const dup = state.queue.find(q => q.modName === mod.title && q.fileName === f.name && ["Pending", "Downloading", "Installing", "Completed"].includes(q.status));
  let added = false;
  if (!dup) {
    state.queue.push({
      id: "q" + Date.now() + Math.floor(Math.random() * 100),
      modId: mod.modId, modName: mod.title, fileName: f.name, size: f.size, status: "Pending",
      category: mod.category, author: mod.author, version: f.version,
      files: 120 + Math.floor(Math.random() * 800), slug: slugify(mod.title),
    });
    added = true;
  }
  if (closeAfter) state.ui.modal = null;
  render();
  if (added) toast("Added to download queue", `${mod.title} — ${f.name}. Install it from Nexus Mods when ready.`, "success");
  else if (closeAfter) toast("Already in the download queue", `${f.name} is waiting in the queue.`, "info");
}
function closeMiniBrowser() { queueMiniBrowser(true); }
function miniQueueDownload() { queueMiniBrowser(true); }

async function miniDirectDownload() {
  const m = state.ui.modal;
  if (!m || m.type !== "minibrowser" || state.busy) return;
  const mod = m.mod;
  const f = mod.files[m.fileIdx] || mod.files[0];
  state.ui.modal = null;
  render();
  await runDownload(`Downloading '${mod.title}'…`, () => {
    const item = { modName: mod.title, author: mod.author, version: f.version, category: mod.category, files: 160 + Math.floor(Math.random() * 600), slug: slugify(mod.title), fileName: f.name };
    const added = addInstalledMod(item);
    state.activity = { kind: "idle", pct: 100, msg: `Installed '${mod.title}'.` };
    render();
    toast(added ? "Mod installed" : "Already installed", added ? `${mod.title} — ${f.name}. It will deploy when you launch the game.` : `${mod.title} is already in the mod list.`, added ? "success" : "info");
  });
}
function installArchive(i) {
  const a = ARCHIVES[i];
  state.ui.modal = null;
  if (!a) return;
  if (state.mods.some(m => m.name === a.name)) { toast("Already installed", `${a.name} is already in the list.`, "warning"); render(); return; }
  const mod = {
    id: "m" + (state.mods.length + 1) + "x",
    name: a.name, author: a.author, version: a.version, enabled: true, category: a.category,
    files: a.files, source: "Manual",
    dataFiles: ["textures/" + a.slug + "/item_01.dds", "textures/" + a.slug + "/item_02.dds", "meshes/" + a.slug + "/item_01.nif"],
    plugins: a.name === "SkyHUD" ? ["SkyHUD.esp"] : [],
    notes: a.fomod ? "Installed with FOMOD choices: Recommended." : "",
  };
  state.mods.push(mod);
  if (a.name === "SkyHUD") {
    state.plugins.push({ fileName: "SkyHUD.esp", flags: "ESP", base: false, enabled: true, owner: "SkyHUD", modId: mod.id, masters: ["Skyrim.esm"], missing: [] });
  }
  state.dirty++;
  state.page = "mods";
  render();
  toast("Mod installed", `${a.name} (${a.files} files)${a.fomod ? " — FOMOD selections applied" : ""}. It will deploy when you launch the game.`, "success");
}
function addFolderMod() {
  if (state.busy) return;
  const name = "Cathedral - 3D Mountain Flowers";
  if (state.mods.some(m => m.name === name)) { toast("Folder already added", `${name} is already in the list.`, "warning"); return; }
  const mod = {
    id: "m" + (state.mods.length + 1) + "f", name, author: "T4GTR34UM3R", version: "1.1", enabled: true,
    category: "Environment", files: 48, source: "Manual",
    dataFiles: ["meshes/flowers/mountainflower01.nif", "textures/flowers/mountainflower01.dds"], plugins: [], notes: "Added from an existing folder.",
  };
  state.mods.push(mod);
  state.dirty++;
  render();
  toast("Folder added", `${name} (48 files). It will deploy when you launch the game.`, "success");
}
function openCategoryManager() {
  const counts = {};
  state.mods.forEach(m => { counts[m.category] = (counts[m.category] || 0) + 1; });
  const rows = CATEGORIES.map(c => `<div class="kv-row"><span class="cat" style="--c:${c.color}"><span class="dot"></span><span>${esc(c.name)}</span></span><span class="k"></span><span class="v mono">${counts[c.name] || 0}</span></div>`).join("");
  state.ui.modal = {
    type: "confirm", icon: "palette", tone: "info", title: "Categories",
    msgHtml: rows + `<div class="form-hint" style="margin-top:8px">Rename, recolor or reorder categories in the full category editor. Each profile shares its category palette.</div>`,
    confirmText: "Close", hideCancel: true, onConfirm: () => { state.ui.modal = null; render(); },
  };
  render();
}

/* ==========================================================================
   Page: Override Graph
   ========================================================================== */

function edgeKey(e) { return e.from.id + "_" + e.to.id; }

function graphVisibleNodes() {
  const ui = state.ui;
  let mods = state.mods.filter(m => m.enabled);
  if (ui.graphConflicting) {
    const involved = new Set();
    state.c.conflicts.forEach(c => { involved.add(c.winner.id); c.losers.forEach(l => involved.add(l.id)); });
    mods = mods.filter(m => involved.has(m.id));
  }
  const q = ui.graphQuery.trim().toLowerCase();
  if (q) mods = mods.filter(m => m.name.toLowerCase().includes(q) || (m.dataFiles || []).some(p => p.toLowerCase().includes(q)));
  return mods;
}

function graphLayout(nodes) {
  const cols = nodes.length <= 15 ? 3 : 4;
  const nw = 172, nh = 72, gapX = 88, gapY = 40, padX = 28, padY = 24;
  const positions = new Map();
  nodes.forEach((m, i) => {
    const col = i % cols, row = Math.floor(i / cols);
    positions.set(m.id, { x: padX + col * (nw + gapX), y: padY + row * (nh + gapY) });
  });
  const rows = Math.ceil(nodes.length / cols);
  return {
    positions,
    W: padX * 2 + cols * nw + (cols - 1) * gapX,
    H: padY * 2 + rows * nh + (rows - 1) * gapY,
    nw, nh,
  };
}

function edgeGeometry(a, b, nw, nh) {
  let p0, p3, c1, c2;
  if (b.y > a.y + 12) {
    p0 = { x: a.x + nw / 2, y: a.y + nh }; p3 = { x: b.x + nw / 2, y: b.y };
    const d = Math.max(28, (p3.y - p0.y) * 0.45);
    c1 = { x: p0.x, y: p0.y + d }; c2 = { x: p3.x, y: p3.y - d };
  } else if (b.y < a.y - 12) {
    p0 = { x: a.x + nw / 2, y: a.y }; p3 = { x: b.x + nw / 2, y: b.y + nh };
    const d = Math.max(28, (p0.y - p3.y) * 0.45);
    c1 = { x: p0.x, y: p0.y - d }; c2 = { x: p3.x, y: p3.y + d };
  } else if (b.x > a.x) {
    p0 = { x: a.x + nw, y: a.y + nh / 2 }; p3 = { x: b.x, y: b.y + nh / 2 };
    const d = Math.max(28, (p3.x - p0.x) * 0.45);
    c1 = { x: p0.x + d, y: p0.y }; c2 = { x: p3.x - d, y: p3.y };
  } else {
    p0 = { x: a.x, y: a.y + nh / 2 }; p3 = { x: b.x + nw, y: b.y + nh / 2 };
    const d = Math.max(28, (p0.x - p3.x) * 0.45);
    c1 = { x: p0.x - d, y: p0.y }; c2 = { x: p3.x + d, y: p3.y };
  }
  return {
    d: `M ${p0.x} ${p0.y} C ${c1.x} ${c1.y}, ${c2.x} ${c2.y}, ${p3.x} ${p3.y}`,
    mx: (p0.x + 3 * c1.x + 3 * c2.x + p3.x) / 8,
    my: (p0.y + 3 * c1.y + 3 * c2.y + p3.y) / 8,
  };
}

function graphInspectorHtml() {
  const sel = state.ui.graphSel;
  if (!sel) {
    const winners = state.c.edges.slice().sort((a, b) => b.files.length - a.files.length).slice(0, 4);
    const rows = winners.map(e => `<button class="rel-item" onclick="selectGraphNode(null,'${e.from.id}')"><span class="rn">${esc(e.from.name)}</span><span class="rc">over ${esc(e.to.name.length > 14 ? e.to.name.slice(0, 13) + "…" : e.to.name)}</span></button>`).join("");
    return `<div class="inspector-head"><div class="inspector-title">${icon("info")} Override Inspector</div><div class="inspector-sub">Click a node or an arrow to inspect files and change priorities.</div></div>
      <div class="inspector-body">
        <div class="stat-row">
          <div class="stat"><div class="sv">${state.c.conflicts.size}</div><div class="sl">Files</div></div>
          <div class="stat"><div class="sv">${state.c.edges.length}</div><div class="sl">Edges</div></div>
          <div class="stat"><div class="sv">${graphVisibleNodes().length}</div><div class="sl">Mods</div></div>
        </div>
        ${rows ? `<div><div class="section-label">Biggest overrides</div><div class="file-list">${rows}</div></div>` : ""}
        <div class="form-hint">Rows lower in Mods win files. Move a mod down to let it win, or up to let others override it.</div>
      </div>`;
  }
  if (sel.type === "edge") {
    const e = state.c.edges.find(x => edgeKey(x) === sel.key);
    if (!e) return graphInspectorHtmlEmpty();
    return `<div class="inspector-head"><div class="inspector-title">${icon("bolt")} Override edge</div><div class="inspector-sub">${e.files.length} conflicting file(s)</div></div>
      <div class="inspector-body">
        <div><div class="section-label">Winner</div><div class="file-row"><span class="tag win">WIN</span><span class="fr-path">${esc(e.from.name)}</span></div></div>
        <div><div class="section-label">Overridden</div><div class="file-row"><span class="tag loss">LOST</span><span class="fr-path">${esc(e.to.name)}</span></div></div>
        <div><div class="section-label">Files</div><div class="file-list">${e.files.map(p => `<div class="file-row"><span class="fr-path" title="${esc(p)}">${esc(p)}</span></div>`).join("")}</div></div>
        <div class="btn-row">
          <button class="btn outline sm" onclick="selectGraphNode(null,'${e.from.id}')">${icon("eye")} Winner</button>
          <button class="btn outline sm" onclick="selectGraphNode(null,'${e.to.id}')">${icon("eye")} Loser</button>
        </div>
      </div>`;
  }
  const mod = state.mods.find(m => m.id === sel.id);
  if (!mod) return graphInspectorHtmlEmpty();
  const idx = state.mods.indexOf(mod);
  const st = modStats(mod);
  const rel = (title, edges, pickOther) => {
    if (!edges.length) return "";
    const rows = edges.map(e => `<button class="rel-item" onclick="selectGraphNode(null,'${pickOther(e).id}')"><span class="rn">${esc(pickOther(e).name)}</span><span class="rc">${e.files.length} file${e.files.length > 1 ? "s" : ""}</span></button>`).join("");
    return `<div><div class="section-label">${title}</div><div class="file-list">${rows}</div></div>`;
  };
  const winEdges = state.c.edges.filter(e => e.from.id === mod.id);
  const loseEdges = state.c.edges.filter(e => e.to.id === mod.id);
  const files = [
    ...st.wins.map(p => `<div class="file-row"><span class="tag win">WIN</span><span class="fr-path" title="${esc(p)}">${esc(p)}</span></div>`),
    ...st.losses.map(p => `<div class="file-row"><span class="tag loss">LOST</span><span class="fr-path" title="${esc(p)}">${esc(p)}</span></div>`),
  ];
  return `<div class="inspector-head">
      <div class="inspector-title" style="word-break:break-word">${esc(mod.name)}</div>
      <div class="inspector-sub">Priority #${String(idx).padStart(2, "0")} · ${esc(mod.category)}</div>
    </div>
    <div class="inspector-body">
      <div class="stat-row">
        <div class="stat"><div class="sv">${mod.files.toLocaleString("en-US")}</div><div class="sl">Files</div></div>
        <div class="stat"><div class="sv win">${st.wins.length}</div><div class="sl">Wins</div></div>
        <div class="stat"><div class="sv loss">${st.losses.length}</div><div class="sl">Losses</div></div>
      </div>
      <div class="btn-row">
        <button class="btn outline sm" onclick="moveMod('${mod.id}', -1)">${icon("arrowUp")} Move up</button>
        <button class="btn outline sm" onclick="moveMod('${mod.id}', 1)">${icon("arrowDown")} Move down</button>
        <button class="btn outline sm" onclick="openDetails('${mod.id}')">${icon("info")} Details</button>
      </div>
      ${rel("Wins over", winEdges, e => e.to)}
      ${rel("Loses to", loseEdges, e => e.from)}
      ${files.length ? `<div><div class="section-label">Conflicting files</div><div class="file-list">${files.join("")}</div></div>` : `<div class="form-hint">${mod.enabled ? "This mod has no conflicting files." : "This mod is disabled and does not participate in overrides."}</div>`}
    </div>`;
}
function graphInspectorHtmlEmpty() {
  return `<div class="inspector-head"><div class="inspector-title">Override Inspector</div><div class="inspector-sub">Selection no longer exists. Pick a node.</div></div><div class="inspector-body"></div>`;
}

function graphPageHtml() {
  const nodes = graphVisibleNodes();
  const layout = graphLayout(nodes);
  state.ui.graphStage = { W: layout.W, H: layout.H };
  const sel = state.ui.graphSel;
  const q = state.ui.graphQuery.trim().toLowerCase();

  const edges = state.c.edges.filter(e => layout.positions.has(e.from.id) && layout.positions.has(e.to.id));
  let connected = null;
  if (sel && sel.type === "node") {
    connected = new Set([sel.id]);
    edges.forEach(e => { if (e.from.id === sel.id) connected.add(e.to.id); if (e.to.id === sel.id) connected.add(e.from.id); });
  }

  let edgeSvg = "";
  edges.forEach(e => {
    const key = edgeKey(e);
    const geo = edgeGeometry(layout.positions.get(e.from.id), layout.positions.get(e.to.id), layout.nw, layout.nh);
    let cls = "edge";
    if (sel && sel.type === "edge") cls += sel.key === key ? " hot" : " dim";
    else if (sel && sel.type === "node") cls += (e.from.id === sel.id || e.to.id === sel.id) ? " hot" : " dim";
    edgeSvg += `<g class="${cls}">
      <path class="edge-line" d="${geo.d}" marker-end="url(#arrow)"/>
      <path class="edge-hit" d="${geo.d}" onclick="selectGraphEdge(event,'${key}')"><title>${esc(e.from.name)} overrides ${esc(e.to.name)} (${e.files.length})</title></path>
      <g class="elabel" transform="translate(${geo.mx},${geo.my})"><rect x="-12" y="-9" width="24" height="18"/><text y="3.5">${e.files.length}</text></g>
    </g>`;
  });

  let nodeHtml = "";
  nodes.forEach(m => {
    const pos = layout.positions.get(m.id);
    const st = modStats(m);
    const w = st.wins.length, l = st.losses.length;
    const kind = w && l ? "mixed" : w ? "win" : l ? "loss" : "";
    const isSel = sel && sel.type === "node" && sel.id === m.id;
    const dim = ((sel && sel.type === "node" && !connected.has(m.id)) || (sel && sel.type === "edge" && !edgeTouches(sel.key, m.id))) ? " dim" : "";
    const prio = state.mods.indexOf(m);
    const meta = w || l
      ? `${w ? `<span class="w">+${w} won</span>` : ""}${l ? `<span class="l">−${l} lost</span>` : ""}`
      : `<span class="m">no conflicts</span>`;
    nodeHtml += `<div class="gnode ${kind}${isSel ? " selected" : ""}${dim}" style="left:${pos.x}px;top:${pos.y}px" onclick="selectGraphNode(event,'${m.id}')" title="${esc(m.name)}">
      <div class="gn-top"><span class="gn-prio">P${String(prio).padStart(2, "0")}</span><span class="gn-name">${esc(m.name)}</span></div>
      <div class="gn-meta">${meta}</div>
    </div>`;
  });

  const list = state.c.conflicts.size ? graphMatrixHtml() : "";

  return `<div class="page-inner fill" data-scroll="page">
    <div class="page-head">
      <div class="ph-text">
        <div class="title-row"><h1 class="page-title">Override Graph</h1><span class="pill ${state.c.conflicts.size ? "warn" : "good"}">${state.c.conflicts.size} conflicts</span><span class="pill">${edges.length} override edges</span></div>
        <p class="page-sub">See which mod wins each conflicting file. Click any node or arrow to inspect files and change priority.</p>
      </div>
      <div class="head-actions">
        <div class="segmented">
          <button class="${state.ui.graphMode === "graph" ? "active" : ""}" onclick="setGraphMode('graph')">${icon("graph")} Node Graph</button>
          <button class="${state.ui.graphMode === "matrix" ? "active" : ""}" onclick="setGraphMode('matrix')">${icon("grid")} Conflict Matrix</button>
        </div>
      </div>
    </div>
    ${state.ui.graphMode === "graph" ? `
    <div class="graph-layout">
      <div class="card graph-card">
        <div class="graph-toolbar">
          <div class="search">${icon("search")}<input id="graph-search" placeholder="Filter mod or file path…" value="${esc(state.ui.graphQuery)}" oninput="onGraphSearch(this.value)" autocomplete="off"></div>
          <button style="display:inline-flex;align-items:center;gap:6px;font-size:11.5px;color:var(--muted);cursor:pointer;background:none;border:0;padding:0" onclick="toggleGraphConflicting()" title="Hide mods without conflicts">
            <span class="cbox${state.ui.graphConflicting ? " on" : ""}">${icon("check")}</span> Conflicting only
          </button>
          <div class="legend"><span class="legend-pill win">Winner</span><span class="legend-pill mixed">Mixed</span><span class="legend-pill loss">Overridden</span></div>
          <div class="graph-zoom">
            <button class="icon-btn sm bordered" onclick="zoomGraph(0.88)" title="Zoom out" aria-label="Zoom out">${icon("minus")}</button>
            <button class="icon-btn sm bordered" onclick="zoomGraph(1.14)" title="Zoom in" aria-label="Zoom in">${icon("plus")}</button>
            <button class="icon-btn sm bordered" onclick="resetGraphView()" title="Fit graph" aria-label="Fit graph">${icon("refresh")}</button>
            <span class="muted mono" id="graph-zoom-label" style="font-size:10.5px;min-width:34px;text-align:right">100%</span>
          </div>
        </div>
        <div class="graph-canvas" id="graph-canvas" onmousedown="startPan(event)">
          <div class="graph-viewport" id="graph-viewport">
            <svg class="graph-svg" width="${layout.W}" height="${layout.H}" viewBox="0 0 ${layout.W} ${layout.H}">
              <defs><marker id="arrow" viewBox="0 0 10 10" refX="8.5" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0 0L10 5L0 10z" fill="context-stroke"/></marker></defs>
              ${edgeSvg}
            </svg>
            ${nodeHtml || `<div class="empty" style="position:absolute;left:50%;top:40%;transform:translate(-50%,-50%);width:280px">${icon("graph")}<div>No conflicting mods match this filter.</div></div>`}
          </div>
          <div class="graph-hint">Drag empty space to pan · Click a node or arrow to inspect</div>
        </div>
      </div>
      <aside class="card inspector">${graphInspectorHtml()}</aside>
    </div>` : `
    <div class="card table-card">
      <div class="graph-toolbar">
        <div class="search">${icon("search")}<input id="graph-search" placeholder="Filter file path or mod…" value="${esc(state.ui.graphQuery)}" oninput="onGraphSearch(this.value)" autocomplete="off"></div>
        <span class="muted" style="font-size:11.5px;margin-left:auto">${state.c.conflicts.size} conflicting file(s)</span>
      </div>
      ${list}
    </div>`}
  </div>`;
}

function edgeTouches(key, id) {
  const e = state.c.edges.find(x => edgeKey(x) === key);
  return !!e && (e.from.id === id || e.to.id === id);
}

function graphMatrixHtml() {
  const q = state.ui.graphQuery.trim().toLowerCase();
  const rows = [];
  state.c.conflicts.forEach((c, path) => {
    if (q && !(path.toLowerCase().includes(q) || c.winner.name.toLowerCase().includes(q) || c.losers.some(l => l.name.toLowerCase().includes(q)))) return;
    rows.push({ path, c });
  });
  rows.sort((a, b) => a.path.localeCompare(b.path));
  const body = rows.length ? rows.map(({ path, c }) => `<div class="matrix-row">
      <span class="matrix-path" title="${esc(path)}">${esc(path)}</span>
      <span><button class="mname" onclick="openDetails('${c.winner.id}')" title="${esc(c.winner.name)}">${esc(c.winner.name)}</button></span>
      <div class="matrix-losers">${c.losers.map(l => `<span class="matrix-loser" title="Overridden by ${esc(c.winner.name)}">${esc(l.name)}</span>`).join("")}</div>
      <button class="btn xs outline" onclick="inspectWinner('${c.winner.id}')">Inspect</button>
    </div>`).join("") : `<div class="empty">${icon("grid")}<div>No conflicting files match this filter.</div></div>`;
  return `<div class="matrix-head"><span>File path</span><span>Winning mod</span><span>Overridden mods</span><span></span></div>
    <div class="matrix-scroll" data-scroll="matrix">${body}</div>`;
}

function onGraphSearch(v) { state.ui.graphQuery = v; render(); }
function setGraphMode(mode) { state.ui.graphMode = mode; if (mode === "graph") state.ui.graphAuto = true; render(); }
function toggleGraphConflicting() { state.ui.graphConflicting = !state.ui.graphConflicting; state.ui.graphAuto = true; render(); }
function selectGraphNode(event, id) {
  if (event) event.stopPropagation();
  state.ui.graphSel = { type: "node", id };
  render();
}
function selectGraphEdge(event, key) {
  if (event) event.stopPropagation();
  state.ui.graphSel = { type: "edge", key };
  render();
}
function inspectWinner(id) { state.ui.graphMode = "graph"; state.ui.graphSel = { type: "node", id }; state.ui.graphAuto = true; render(); }

/* graph pan & zoom */
function applyGraphTransform() {
  const canvas = document.getElementById("graph-canvas");
  const vp = document.getElementById("graph-viewport");
  if (!canvas || !vp) return;
  const st = state.ui.graphStage || { W: 748, H: 568 };
  let z, x, y;
  if (state.ui.graphAuto) {
    const cw = canvas.clientWidth || 700, ch = canvas.clientHeight || 500;
    z = Math.min(1, (cw - 28) / st.W, (ch - 28) / st.H);
    if (!isFinite(z) || z <= 0) z = 0.8;
    x = (cw - st.W * z) / 2;
    y = (ch - st.H * z) / 2;
  } else {
    z = state.ui.graphZoom; x = state.ui.graphPan.x; y = state.ui.graphPan.y;
  }
  state.ui._t = { z, x, y };
  vp.style.transform = `translate(${x}px,${y}px) scale(${z})`;
  const zl = document.getElementById("graph-zoom-label");
  if (zl) zl.textContent = Math.round(z * 100) + "%";
}
function zoomGraph(factor) {
  const canvas = document.getElementById("graph-canvas");
  if (!canvas) return;
  const eff = state.ui._t || { z: 1, x: 0, y: 0 };
  const z = Math.max(0.35, Math.min(1.8, eff.z * factor));
  const cx = canvas.clientWidth / 2, cy = canvas.clientHeight / 2;
  // keep the viewport center stable while zooming
  const x = cx - (cx - eff.x) * (z / eff.z);
  const y = cy - (cy - eff.y) * (z / eff.z);
  state.ui.graphAuto = false;
  state.ui.graphZoom = z;
  state.ui.graphPan = { x, y };
  applyGraphTransform();
  render();
}
function resetGraphView() {
  state.ui.graphAuto = true;
  state.ui.graphSel = null;
  render();
}

let panState = null;
function startPan(event) {
  if (event.button !== 0) return;
  if (event.target.closest(".gnode, .edge-hit, button, input, .empty")) return;
  const canvas = document.getElementById("graph-canvas");
  if (!canvas) return;
  const eff = state.ui._t || { z: 1, x: 0, y: 0 };
  panState = { sx: event.clientX, sy: event.clientY, tx: eff.x, ty: eff.y, moved: false, canvas };
  canvas.classList.add("dragging");
  event.preventDefault();
}
function bindPanEvents() {
  document.addEventListener("mousemove", e => {
    if (!panState) return;
    const dx = e.clientX - panState.sx, dy = e.clientY - panState.sy;
    if (Math.abs(dx) + Math.abs(dy) > 3) panState.moved = true;
    state.ui.graphAuto = false;
    state.ui.graphPan = { x: panState.tx + dx, y: panState.ty + dy };
    state.ui.graphZoom = (state.ui._t || { z: 1 }).z;
    applyGraphTransform();
  });
  document.addEventListener("mouseup", () => {
    if (!panState) return;
    const moved = panState.moved;
    panState.canvas.classList.remove("dragging");
    panState = null;
    if (!moved) { state.ui.graphSel = null; render(); }
  });
}

/* ==========================================================================
   Page: Plugins & LOOT
   ========================================================================== */

function isLockedPlugin(p) { return p.base || p.fileName.toLowerCase().startsWith("cc"); }
function isLightPlugin(p) { return p.flags.indexOf("ESL") >= 0; }

function pluginSlotLabels() {
  const labels = new Map();
  let heavy = 0, light = 0;
  state.plugins.forEach(p => {
    if (!p.enabled) { labels.set(p.fileName, null); return; }
    if (isLightPlugin(p)) {
      if (light < 4096) labels.set(p.fileName, "FE " + light.toString(16).toUpperCase().padStart(3, "0"));
      light++;
    } else {
      if (heavy < 254) labels.set(p.fileName, heavy.toString(16).toUpperCase().padStart(2, "0"));
      heavy++;
    }
  });
  return labels;
}

function visiblePlugins() {
  const q = state.ui.pluginsSearch.trim().toLowerCase();
  return state.plugins.map((p, i) => ({ p, i })).filter(({ p }) => {
    if (state.ui.pluginsFilter === "enabled" && !p.enabled) return false;
    if (state.ui.pluginsFilter === "issues" && !(p.enabled && p.missing.length)) return false;
    if (!q) return true;
    return (p.fileName + " " + p.owner + " " + p.flags + " " + p.masters.join(" ") + " " + p.missing.join(" ")).toLowerCase().includes(q);
  });
}

function shortMaster(name) {
  const base = name.replace(/\.(esm|esl|esp)$/i, "");
  return base.length > 13 ? base.slice(0, 12) + "…" : base;
}

function pluginsPageHtml() {
  const labels = pluginSlotLabels();
  let heavy = 0, light = 0, active = 0, missingCount = 0;
  state.plugins.forEach(p => {
    if (!p.enabled) return;
    active++;
    if (isLightPlugin(p)) light++; else heavy++;
    if (p.missing.length) missingCount++;
  });
  const visible = visiblePlugins();
  const sel = state.ui.pluginSelected;
  const visSel = visible.filter(({ p }) => sel.has(p.fileName)).length;
  const allSel = visible.length > 0 && visSel === visible.length;
  const someSel = visSel > 0 && !allSel;

  const rows = visible.length ? visible.map(({ p, i }) => {
    const id = p.fileName;
    const slot = labels.get(id);
    const selected = sel.has(id);
    const fcls = p.flags === "ESM" ? "esm" : p.flags.indexOf("ESL") >= 0 ? "esl" : "esp";
    const masters = [];
    const showMasters = p.masters.slice(0, 2);
    showMasters.forEach(m => { masters.push(`<span class="master-chip" title="${esc(m)}">${esc(shortMaster(m))}</span>`); });
    if (p.masters.length > 2) masters.push(`<span class="master-chip" title="${esc(p.masters.join(", "))}">+${p.masters.length - 2}</span>`);
    p.missing.forEach(m => { masters.push(`<span class="master-chip missing" title="Missing master: ${esc(m)}">${esc(shortMaster(m))}</span>`); });
    const mastersHtml = masters.length ? masters.join("") : `<span class="clean">—</span>`;
    let status;
    if (p.base) status = `<span class="status-base">Base Game</span>`;
    else if (!p.enabled) status = `<span class="clean">Disabled</span>`;
    else if (p.missing.length) status = `<span class="status-miss" title="Missing: ${esc(p.missing.join(", "))}">Missing: ${esc(p.missing[0])}</span>`;
    else status = `<span class="status-ok">OK</span>`;
    return `<div class="mrow grid-plugins${p.enabled ? "" : " disabled"}${selected ? " selected" : ""}" onclick="selectPlugin(${i}, event)" oncontextmenu="openPluginMenu(event, ${i})">
      <div><span class="slot-badge${slot ? "" : " none"}">${slot || "—"}</span></div>
      <div class="c-on"><button class="switch${p.enabled ? " on" : ""}${p.base ? " locked" : ""}" role="switch" aria-checked="${p.enabled}" aria-label="Enable ${esc(p.fileName)}" ${p.base ? "disabled" : `onclick="event.stopPropagation();togglePlugin(${i})"`}></button></div>
      <div><span class="pname-text" title="${esc(p.fileName)}">${esc(p.fileName)}</span></div>
      <div><span class="flag-badge ${fcls}">${esc(p.flags)}</span></div>
      <div><span class="src-cell" title="${esc(p.owner)}">${esc(p.owner)}</span></div>
      <div class="c-masters"><div class="masters-cell">${mastersHtml}</div></div>
      <div>${status}</div>
    </div>`;
  }).join("") : `<div class="empty">${icon("search")}<div>No plugins match this filter.</div><button class="btn outline sm" onclick="resetPluginsFilter()">Clear filters</button></div>`;

  const batch = sel.size > 0 ? `<div class="batchbar">
      <span class="batch-count">${sel.size} selected</span>
      <button class="btn subtle sm" onclick="batchPluginsEnabled(true)">Enable</button>
      <button class="btn subtle sm" onclick="batchPluginsEnabled(false)">Disable</button>
      <div class="sep"></div>
      <button class="btn subtle sm" onclick="batchMovePlugins(-1)">${icon("arrowUp")} Up</button>
      <button class="btn subtle sm" onclick="batchMovePlugins(1)">${icon("arrowDown")} Down</button>
      <button class="icon-btn sm bordered" onclick="batchMovePluginsEdge(true)" title="Move to top" aria-label="Move to top">${icon("top")}</button>
      <button class="icon-btn sm bordered" onclick="batchMovePluginsEdge(false)" title="Move to bottom" aria-label="Move to bottom">${icon("bottom")}</button>
      <span class="spacer"></span>
      <button class="icon-btn sm" onclick="clearPluginSelection()" title="Clear selection" aria-label="Clear selection">${icon("x")}</button>
    </div>` : "";

  const slotPct = Math.min(100, (heavy / 254) * 100);
  const lightPct = Math.min(100, (light / 4096) * 100);

  return `<div class="page-inner fill" data-scroll="page">
    <div class="page-head">
      <div class="ph-text">
        <div class="title-row"><h1 class="page-title">Plugins &amp; LOOT</h1><span class="pill">${state.plugins.length} plugins</span><span class="pill good">${active} active</span>${missingCount ? `<span class="pill bad">${missingCount} missing master${missingCount > 1 ? "s" : ""}</span>` : ""}</div>
        <p class="page-sub">Authentic Skyrim SE load slots (00–FD for ESP/ESM, FE 000–FE FFF for ESL), master checks and LOOT sorting.</p>
      </div>
      <div class="head-actions">
        <button class="btn primary" onclick="sortLoot()" ${state.busy ? "disabled" : ""}>${icon("bolt")} Sort LOOT</button>
        <button class="btn outline" onclick="launchLootExe()">${icon("external")} LOOT.exe</button>
        <button class="btn outline" onclick="writePluginsTxt()">${icon("logs")} Write plugins.txt</button>
      </div>
    </div>
    <div class="stat-strip">
      <div class="card strip-card">
        <div class="strip-top"><span class="strip-label">Load slots</span><span class="strip-value" style="margin-left:auto">${heavy}<span class="muted" style="font-weight:500">/254</span></span></div>
        <div class="meter"><span style="width:${slotPct}%"></span></div>
        <div class="strip-sub">ESP + ESM plugins enabled · ${Math.max(0, 254 - heavy)} slots free</div>
      </div>
      <div class="card strip-card">
        <div class="strip-top"><span class="strip-label">Light plugins</span><span class="strip-value" style="margin-left:auto">${light}</span></div>
        <div class="meter"><span style="width:${Math.max(2, lightPct)}%;background:var(--win)"></span></div>
        <div class="strip-sub">ESL-flagged · FE 000 – FE FFF</div>
      </div>
      <div class="card strip-card ${missingCount ? "warn" : "good"}">
        <div class="strip-top"><span class="strip-label">Master checks</span><span class="strip-value" style="margin-left:auto">${missingCount ? missingCount + " issue" + (missingCount > 1 ? "s" : "") : "All OK"}</span></div>
        <div class="strip-sub">${missingCount ? "Click a plugin row to see its missing master" : "Every enabled plugin has its masters"}</div>
      </div>
    </div>
    <div class="toolbar">
      <div class="search">${icon("search")}<input id="plugins-search" placeholder="Filter plugins, owners or masters…" value="${esc(state.ui.pluginsSearch)}" oninput="onPluginsSearch(this.value)" autocomplete="off"></div>
      <div class="segmented">
        <button class="${state.ui.pluginsFilter === "all" ? "active" : ""}" onclick="setPluginsFilter('all')">All</button>
        <button class="${state.ui.pluginsFilter === "enabled" ? "active" : ""}" onclick="setPluginsFilter('enabled')">Enabled</button>
        <button class="${state.ui.pluginsFilter === "issues" ? "active" : ""}" onclick="setPluginsFilter('issues')">Issues ${missingCount ? `<span class="nav-badge loss">${missingCount}</span>` : ""}</button>
      </div>
      <span class="spacer"></span>
      <span class="muted" style="font-size:11px">Locked slots: base game &amp; Creation Club</span>
    </div>
    ${batch}
    <div class="card table-card">
      <div class="tbl-head-row grid-plugins">
        <div>Slot</div>
        <div class="center"><button class="cbox${allSel ? " on" : someSel ? " mixed" : ""}" onclick="toggleSelectAllPlugins()" title="Select all visible" aria-label="Select all visible">${icon(someSel ? "x" : "check")}</button></div>
        <div>Plugin</div>
        <div>Flags</div>
        <div>Owning Mod</div>
        <div class="c-masters">Masters</div>
        <div>Status</div>
      </div>
      <div class="tbl-scroll" data-scroll="plugins-table">${rows}</div>
      <div class="table-foot">
        <span>${state.plugins.length} plugins (${active} active — ${heavy} ESP+ESM, ${light} ESL)${missingCount ? ` · ${missingCount} plugin(s) missing masters` : ""}</span>
        <span class="hints"><span><b>Click</b> select</span><span><b>Right-click</b> actions</span><span><b>Space</b> toggle</span></span>
      </div>
    </div>
  </div>`;
}

function onPluginsSearch(v) { state.ui.pluginsSearch = v; render(); }
function setPluginsFilter(f) { state.ui.pluginsFilter = f; render(); }
function resetPluginsFilter() { state.ui.pluginsSearch = ""; state.ui.pluginsFilter = "all"; render(); }

function selectPlugin(idx, event) {
  if (event && event.target.closest("button")) return;
  const p = state.plugins[idx];
  if (!p) return;
  const s = state.ui.pluginSelected;
  if (s.has(p.fileName)) s.delete(p.fileName); else s.add(p.fileName);
  render();
}
function clearPluginSelection() { state.ui.pluginSelected.clear(); render(); }
function toggleSelectAllPlugins() {
  const visible = visiblePlugins();
  const allSel = visible.length > 0 && visible.every(({ p }) => state.ui.pluginSelected.has(p.fileName));
  if (allSel) visible.forEach(({ p }) => state.ui.pluginSelected.delete(p.fileName));
  else visible.forEach(({ p }) => state.ui.pluginSelected.add(p.fileName));
  render();
}

function modifyUnlockedPlugins(fn) {
  const locked = state.plugins.filter(isLockedPlugin);
  const unlocked = state.plugins.filter(p => !isLockedPlugin(p));
  fn(unlocked);
  state.plugins = locked.concat(unlocked);
}

function togglePlugin(idx) {
  if (state.busy) return;
  const p = state.plugins[idx];
  if (!p || p.base) return;
  p.enabled = !p.enabled;
  state.dirty++;
  render();
}

function movePlugin(idx, delta) {
  if (state.busy) return;
  const p = state.plugins[idx];
  if (!p || isLockedPlugin(p)) return;
  modifyUnlockedPlugins(list => {
    const i = list.indexOf(p);
    const t = i + delta;
    if (i < 0 || t < 0 || t >= list.length) return;
    list[i] = list[t]; list[t] = p;
  });
  state.dirty++;
  render();
}

function openPluginMenu(event, idx) {
  event.preventDefault();
  state.ui.pluginMenu = { x: event.clientX, y: event.clientY, idx };
  renderOverlays();
}

function batchPluginsEnabled(on) {
  if (state.busy) return;
  let n = 0;
  state.plugins.forEach(p => {
    if (state.ui.pluginSelected.has(p.fileName) && !p.base) { p.enabled = on; n++; }
  });
  state.dirty++;
  render();
  toast(`${on ? "Enabled" : "Disabled"} ${n} plugin(s)`, "", "info");
}

function batchMovePlugins(delta) {
  if (state.busy) return;
  const sel = state.ui.pluginSelected;
  if (!sel.size) return;
  modifyUnlockedPlugins(list => {
    if (delta < 0) {
      for (let i = 1; i < list.length; i++) {
        if (sel.has(list[i].fileName) && !sel.has(list[i - 1].fileName)) { const t = list[i - 1]; list[i - 1] = list[i]; list[i] = t; }
      }
    } else {
      for (let i = list.length - 2; i >= 0; i--) {
        if (sel.has(list[i].fileName) && !sel.has(list[i + 1].fileName)) { const t = list[i + 1]; list[i + 1] = list[i]; list[i] = t; }
      }
    }
  });
  state.dirty++;
  render();
}

function batchMovePluginsEdge(toTop) {
  if (state.busy) return;
  const sel = state.ui.pluginSelected;
  if (!sel.size) return;
  modifyUnlockedPlugins(list => {
    const moving = list.filter(p => sel.has(p.fileName));
    const staying = list.filter(p => !sel.has(p.fileName));
    const result = toTop ? moving.concat(staying) : staying.concat(moving);
    list.length = 0;
    result.forEach(p => list.push(p));
  });
  state.dirty++;
  render();
}

function sortLoot() {
  if (state.busy) return;
  const locked = state.plugins.filter(isLockedPlugin);
  const rest = state.plugins.filter(p => !isLockedPlugin(p));
  rest.sort((a, b) => a.fileName.toLowerCase().localeCompare(b.fileName.toLowerCase()));
  const merged = locked.concat(rest);
  for (let pass = 0; pass < 8; pass++) {
    let changed = false;
    for (let i = 0; i < merged.length; i++) {
      const p = merged[i];
      let moved = false;
      for (const m of p.masters.concat(p.missing)) {
        const mi = merged.findIndex(x => x.fileName.toLowerCase() === m.toLowerCase());
        if (mi > i) { merged.splice(i, 1); merged.splice(mi, 0, p); changed = true; moved = true; break; }
      }
      if (moved) break;
    }
    if (!changed) break;
  }
  state.plugins = merged;
  state.ui.pluginSelected.clear();
  state.dirty++;
  const warnings = merged.filter(p => p.enabled && p.missing.length).length;
  render();
  toast("Load order sorted", `Sorted ${merged.length} plugins · 6 rules applied · ${warnings} warning${warnings === 1 ? "" : "s"}`, warnings ? "warning" : "success");
}

function launchLootExe() {
  toast("LOOT.exe launched", "External LOOT opened with the Skyrim SE profile. Sort here when you are finished.", "info");
}

function writePluginsTxt() {
  const active = state.plugins.filter(p => p.enabled);
  toast("plugins.txt & loadorder.txt written", `${active.length} active plugins saved to AppData\\Local\\Skyrim Special Edition.`, "success");
}

/* ==========================================================================
   Page: Checkpoints (Git)
   ========================================================================== */

function checkpointsPageHtml() {
  const list = state.checkpoints;
  const sel = list.find(c => c.hash === state.ui.cpSel) || list[0];
  const items = list.map(c => `<button class="cp-item${sel && c.hash === sel.hash ? " selected" : ""}" onclick="selectCheckpoint('${c.hash}')">
      <div class="cp-item-top">
        <span class="cp-hash${c.kind === "manual" ? " manual" : ""}">${esc(c.hash)}</span>
        <span class="cp-kind">${c.kind === "auto" ? "Auto-Deploy" : "Manual"}</span>
        <span class="cp-time">${esc(c.time)}</span>
      </div>
      <div class="cp-msg" title="${esc(c.msg)}">${esc(c.msg)}</div>
    </button>`).join("");

  const changes = sel ? sel.summary.map(r => {
    const ic = r.kind === "add" ? "plus" : r.kind === "del" ? "x" : "wand";
    return `<div class="change-row ${r.kind}">${icon(ic)}<span>${esc(r.text)}</span></div>`;
  }).join("") : "";
  const diffLines = sel ? sel.diff.map(r => {
    const cls = r.kind === "add" ? "diff-add" : r.kind === "del" ? "diff-del" : r.kind === "hunk" ? "diff-hunk" : "diff-ctx";
    return `<div class="${cls}">${esc(r.text)}</div>`;
  }).join("") : "";

  const detail = sel ? `
    <div class="cp-detail-head">
      <div style="flex:1;min-width:0">
        <div class="cp-detail-title">${esc(sel.hash)} — ${esc(sel.msg)}</div>
        <div class="cp-detail-meta">${sel.kind === "auto" ? "Auto-Deploy" : "Manual checkpoint"} · ${esc(sel.time)}</div>
      </div>
      <label style="display:inline-flex;align-items:center;gap:6px;font-size:11.5px;color:var(--muted);cursor:pointer;white-space:nowrap">
        <button class="cbox${state.ui.cpDeployAfter ? " on" : ""}" onclick="toggleCpDeployAfter()" aria-label="Deploy after revert">${icon("check")}</button> Deploy after revert
      </label>
      <button class="btn primary" onclick="askRevert('${sel.hash}')" ${state.busy ? "disabled" : ""}>${icon("checkpoints")} Revert</button>
    </div>
    <div class="cp-detail-body" data-scroll="cp-detail">
      <div>
        <div class="section-label">What changed</div>
        <div class="change-list">${changes || `<div class="form-hint">No mod or plugin changes recorded.</div>`}</div>
      </div>
      <div>
        <div class="section-label">Raw config diff (profile.json / plugins.txt / loadorder.txt)</div>
        <div class="console">${diffLines}</div>
      </div>
    </div>` : `<div class="empty">${icon("checkpoints")}<div>No checkpoint selected.</div></div>`;

  return `<div class="page-inner fill" data-scroll="page">
    <div class="page-head">
      <div class="ph-text">
        <div class="title-row"><h1 class="page-title">Config Checkpoints</h1><span class="pill">${list.length} commits</span><span class="pill good">${icon("git")} Git ready</span></div>
        <p class="page-sub">Version history for load order, mod priorities, categories and settings. Revert any checkpoint safely.</p>
      </div>
      <div class="head-actions">
        <label style="display:inline-flex;align-items:center;gap:7px;font-size:12px;color:var(--muted);cursor:pointer;padding:0 4px">
          <button class="switch${state.settings.autoCheckpoint ? " on" : ""}" onclick="toggleAutoCheckpoint()" aria-label="Auto-checkpoint on deploy"></button> Auto-checkpoint on Deploy
        </label>
        <button class="btn outline" onclick="toast('Opened config history','%LOCALAPPDATA%\\SkylightModManager\\config-history','info')">${icon("folder")} Open Git Folder</button>
      </div>
    </div>
    <div class="card cp-new">
      <div class="search">${icon("git")}<input id="cp-input" placeholder="Checkpoint label — e.g. 'Stable 60 fps load order'" value="${esc(state.ui.cpInput)}" oninput="onCpInput(this.value)" autocomplete="off"><span class="kbd">Enter</span></div>
      <button class="btn primary" onclick="createCheckpoint()" ${state.busy ? "disabled" : ""}>${icon("plus")} Create Checkpoint</button>
    </div>
    <div class="cp-layout">
      <div class="card cp-list">
        <div class="cp-list-scroll" data-scroll="cp-list">${items}</div>
      </div>
      <div class="card cp-detail">${detail}</div>
    </div>
  </div>`;
}

function selectCheckpoint(hash) { state.ui.cpSel = hash; render(); }
function onCpInput(v) { state.ui.cpInput = v; render(); }
function toggleCpDeployAfter() { state.ui.cpDeployAfter = !state.ui.cpDeployAfter; render(); }
function toggleAutoCheckpoint() { state.settings.autoCheckpoint = !state.settings.autoCheckpoint; render(); }

function createCheckpoint() {
  if (state.busy) return;
  const msg = state.ui.cpInput.trim();
  if (!msg) { toast("Label required", "Type a label for the checkpoint first.", "warning"); return; }
  const enabled = state.mods.filter(m => m.enabled).length;
  const enabledPlugins = state.plugins.filter(p => p.enabled).length;
  const cp = normalizeCheckpoint({
    hash: randHash(), msg, kind: "manual", time: dateNow(),
    summary: [
      ["add", `Snapshot of ${state.mods.length} mods (${enabled} enabled) and ${enabledPlugins} plugins`],
      ["chg", `${state.c.conflicts.size} conflicting files recorded with current winners`],
      ["chg", "Profile name, theme and category palette saved"],
    ],
    diff: [
      ["ctx", "--- a/profile.json"], ["ctx", "+++ b/profile.json"],
      ["hunk", "@@ -1,4 +1,5 @@"],
      ["ctx", "{"],
      ["ctx", "  \"schemaVersion\": \"skylight-profile-v1\","],
      ["add", `+  "label": "${msg.replace(/"/g, "'")}",`],
      ["ctx", "  \"activeProfile\": \"" + state.profile + "\""],
    ],
  });
  state.checkpoints.unshift(cp);
  state.ui.cpSel = cp.hash;
  state.ui.cpInput = "";
  render();
  toast("Checkpoint created", `${cp.hash} — ${msg}`, "success");
}

function askRevert(hash) {
  if (state.busy) return;
  const cp = state.checkpoints.find(c => c.hash === hash);
  state.ui.modal = {
    type: "confirm", icon: "checkpoints", tone: "warn",
    title: "Revert to this checkpoint?",
    msgHtml: `Mod list, priorities, categories and plugin order return to <strong>${esc(hash)}</strong>${cp ? ` — “${esc(cp.msg)}”` : ""}.\n` + (state.ui.cpDeployAfter ? "Skylight then deploys the restored config to Skyrim Data." : "The restored config is saved but not deployed."),
    confirmText: "Revert & deploy",
    onConfirm: async () => {
      state.ui.modal = null;
      const cp2 = normalizeCheckpoint({
        hash: randHash(), msg: `Revert to ${hash}`, kind: "manual", time: dateNow(),
        summary: [["chg", `Config restored from checkpoint ${hash}`], ["chg", state.ui.cpDeployAfter ? "Restored files deployed to Skyrim Data" : "Restored config saved (not deployed)"]],
        diff: [["ctx", "--- a/plugins.txt"], ["ctx", "+++ b/plugins.txt"], ["hunk", "@@ -1,3 +1,3 @@"], ["ctx", "*Skyrim.esm"], ["add", "+Audio Overhaul Skyrim.esp"], ["del", "-Skyrim Flora Overhaul.esp"]],
      });
      state.checkpoints.unshift(cp2);
      state.ui.cpSel = cp2.hash;
      if (state.ui.cpDeployAfter) state.dirty = 0;
      render();
      toast("Config reverted", `Restored to ${hash} — new checkpoint ${cp2.hash}.`, "success");
    },
  };
  render();
}

/* ==========================================================================
   Page: Logs & Crashes
   ========================================================================== */

const SEV_LABEL = { info: "INFO", warn: "WARN", err: "ERROR" };

function logsPageHtml() {
  const src = state.logs.find(s => s.id === state.ui.logSel) || state.logs[0];
  const items = state.logs.map(s => {
    const errs = s.lines.filter(l => l[1] === "err").length;
    const warns = s.lines.filter(l => l[1] === "warn").length;
    return `<button class="log-item${s.id === src.id ? " selected" : ""}" onclick="selectLog('${s.id}')">
      <div class="log-item-top"><span class="log-cat">${esc(s.cat)}</span></div>
      <div class="lfname" title="${esc(s.fileName)}">${esc(s.fileName)}</div>
      <div class="lmeta"><span>${s.lines.length} lines</span>${errs ? `<span class="err">${errs} err</span>` : ""}${warns ? `<span class="warn">${warns} warn</span>` : ""}</div>
    </button>`;
  }).join("");

  const counts = { all: src.lines.length, info: 0, warn: 0, err: 0 };
  src.lines.forEach(l => { counts[l[1]] = (counts[l[1]] || 0) + 1; });
  const q = state.ui.logSearch.trim().toLowerCase();
  const filtered = src.lines.filter(l => {
    if (state.ui.logSev !== "all" && l[1] !== state.ui.logSev) return false;
    if (q && !(l[2] + " " + l[0]).toLowerCase().includes(q)) return false;
    return true;
  });

  const linesHtml = filtered.length ? filtered.map((l, i) => `<div class="log-line ${l[1]}">
      <span class="ln">${i + 1}</span><span class="lt">${esc(l[0])}</span><span class="lv">${SEV_LABEL[l[1]] || l[1].toUpperCase()}</span><span class="lm">${esc(l[2])}</span>
    </div>`).join("") : `<div class="empty">${icon("filter")}<div>No lines match this filter.</div><button class="btn outline sm" onclick="resetLogFilter()">Clear filter</button></div>`;

  const sevChip = (id, label, cls) => `<button class="chip${state.ui.logSev === id ? " active" : ""}" onclick="setLogSev('${id}')">${label} <span class="cnt">${counts[id] || 0}</span></button>`;

  return `<div class="page-inner fill" data-scroll="page">
    <div class="page-head">
      <div class="ph-text">
        <div class="title-row"><h1 class="page-title">Logs &amp; Crashes</h1><span class="pill">${state.logs.length} sources</span></div>
        <p class="page-sub">Read SKSE64, SKSE plugin, Papyrus, Crash Logger and Skylight audit logs. Filter by severity and search text.</p>
      </div>
      <div class="head-actions">
        <button class="btn outline" onclick="refreshLogs()">${icon("refresh")} Refresh</button>
        <button class="btn outline" onclick="copyCurrentLog()">${icon("copy")} Copy</button>
        <button class="btn outline" onclick="toast('Opened log folder','%LOCALAPPDATA%\\SkylightModManager\\logs','info')">${icon("folder")} Open Folder</button>
      </div>
    </div>
    <div class="alert-banner">
      ${icon("alert")}
      <div style="flex:1;min-width:0">
        <div class="ab-title">Startup dialog captured: ${esc(STARTUP_DIALOG.title)}</div>
        <div class="ab-sub">${esc(STARTUP_DIALOG.detail)} <code>${esc(STARTUP_DIALOG.plugin)}</code> — update the plugin or remove it from Data\\SKSE\\Plugins.</div>
      </div>
      <button class="btn xs outline" onclick="go('mods')">Open Mods</button>
    </div>
    <div class="logs-layout">
      <div class="card log-list">
        <div class="log-list-scroll" data-scroll="log-list">${items}</div>
      </div>
      <div class="card log-view">
        <div class="log-toolbar">
          ${sevChip("all", "All")}
          ${sevChip("err", "Errors")}
          ${sevChip("warn", "Warnings")}
          ${sevChip("info", "Info")}
          <div class="search">${icon("search")}<input id="log-search" placeholder="Search ${esc(src.fileName)}…" value="${esc(state.ui.logSearch)}" oninput="onLogSearch(this.value)" autocomplete="off"></div>
        </div>
        <div class="log-console" data-scroll="log-console">${linesHtml}</div>
        <div class="table-foot">
          <span class="mono">${esc(src.fileName)}</span>
          <span>Showing ${filtered.length} of ${src.lines.length} lines</span>
          <span class="hints"><span><b>Errors</b> ${counts.err}</span><span><b>Warnings</b> ${counts.warn}</span></span>
        </div>
      </div>
    </div>
  </div>`;
}

function selectLog(id) { state.ui.logSel = id; state.ui.logSeverity = "all"; state.ui.logSev = "all"; render(); }
function onLogSearch(v) { state.ui.logSearch = v; render(); }
function setLogSev(s) { state.ui.logSev = s; render(); }
function resetLogFilter() { state.ui.logSearch = ""; state.ui.logSev = "all"; render(); }
function refreshLogs() { render(); toast("Logs refreshed", `Re-read ${state.logs.length} log sources from disk.`, "success"); }
function copyCurrentLog() {
  const src = state.logs.find(s => s.id === state.ui.logSel) || state.logs[0];
  copyText(src.lines.map(l => `[${l[0]}] [${SEV_LABEL[l[1]]}] ${l[2]}`).join("\n"), `Copied ${src.fileName}`);
}

/* ==========================================================================
   Page: Nexus Mods
   ========================================================================== */

function slugify(s) {
  return String(s).toLowerCase().replace(/[^a-z0-9]+/g, "").slice(0, 16) || "mod";
}

function queueActiveCount() {
  return state.queue.filter(q => ["Pending", "Downloading", "Installing"].includes(q.status)).length;
}

function nexusPageHtml() {
  const results = state.ui.nexusResults;
  const sel = results.find(m => m.modId === state.ui.nexusSel) || NEXUS_RESULTS.find(m => m.modId === state.ui.nexusSel) || results[0];
  const pending = queueActiveCount();

  const resultRows = results.length ? results.map(m => `<button class="result-item${sel && sel.modId === m.modId ? " selected" : ""}" onclick="selectNexusResult(${m.modId})">
      <span class="avatar" style="width:30px;height:30px;border-radius:8px;font-size:12px">${esc(m.title.slice(0, 1))}</span>
      <span class="result-body">
        <span class="result-title" style="display:block">${esc(m.title)}</span>
        <span class="result-meta" style="display:block">by ${esc(m.author)} · ${esc(m.category)}</span>
        <span class="result-stats" style="display:flex"><span><b>${esc(m.downloads)}</b> downloads</span><span><b>${esc(m.endorsements)}</b> endorsements</span></span>
      </span>
      <span class="btn xs outline">View files</span>
    </button>`).join("") : `<div class="empty">${icon("search")}<div>No mods found. Try a different keyword.</div></div>`;

  const filesCard = sel ? `<div class="card" style="display:flex;flex-direction:column;min-height:0;flex:0 0 auto">
      <div class="card-head">
        <div class="ch-text"><div class="card-title">${esc(sel.title)}</div><div class="card-sub">by ${esc(sel.author)} · Mod #${sel.modId} · ${esc(sel.desc)}</div></div>
      </div>
      <div style="padding:8px 6px 10px;display:flex;flex-direction:column;gap:4px">
        ${sel.files.map((f, fi) => `<div class="file-action">
          <div class="fa-body"><div class="fa-name" title="${esc(f.name)}">${esc(f.name)}</div><div class="fa-meta">v${esc(f.version)} · ${esc(f.size)}</div></div>
          <button class="btn xs outline" onclick="queueFile(${sel.modId}, ${fi})">${icon("plus")} Queue</button>
          <button class="btn xs primary" onclick="directDownload(${sel.modId}, ${fi})">${icon("download")} Direct</button>
        </div>`).join("")}
      </div>
    </div>` : "";

  const queueRows = state.queue.length ? state.queue.map(q => {
    const actions = [];
    if (q.status === "Pending") {
      actions.push(`<button class="btn xs primary" onclick="installQueueItem('${q.id}')">${icon("download")} Install</button>`);
      actions.push(`<button class="btn xs outline" onclick="skipQueueItem('${q.id}')">Skip</button>`);
    } else if (q.status === "Failed") {
      actions.push(`<button class="btn xs primary" onclick="retryQueueItem('${q.id}')">${icon("refresh")} Retry</button>`);
    }
    return `<div class="queue-item">
      <span class="status-badge ${q.status.toLowerCase()}">${esc(q.status)}</span>
      <div class="qi-body">
        <div class="qi-name" title="${esc(q.modName)}">${esc(q.modName)}</div>
        <div class="qi-meta" title="${esc(q.fileName)}">${esc(q.fileName)} · ${esc(q.size)}</div>
        ${actions.length ? `<div class="qi-actions">${actions.join("")}</div>` : ""}
      </div>
    </div>`;
  }).join("") : `<div class="empty" style="padding:22px 12px">${icon("download")}<div>The queue is empty. Queue a file or open the Mini-Browser.</div></div>`;

  return `<div class="page-inner fill" data-scroll="page">
    <div class="page-head">
      <div class="ph-text">
        <div class="title-row"><h1 class="page-title">Nexus Mods</h1>${pending ? `<span class="pill accent">${pending} in queue</span>` : `<span class="pill good">Queue clear</span>`}</div>
        <p class="page-sub">Search Nexus Mods, inspect files and install with a Premium API key, an nxm:// link, or the isolated Mini-Browser queue for free accounts.</p>
      </div>
      <div class="head-actions">
        <button class="btn primary" onclick="openMiniBrowser()">${icon("external")} Open Mini-Browser Queue</button>
      </div>
    </div>
    <div class="card nxm-row">
      <div class="search">${icon("download")}<input id="nxm-input" placeholder="nxm://skyrimspecialedition/mods/3863/files/… — paste a Nexus download link" value="${esc(state.ui.nxmInput)}" oninput="onNxmInput(this.value)" autocomplete="off"></div>
      <button class="btn outline" onclick="installNxm()" ${state.busy ? "disabled" : ""}>${icon("bolt")} Install from link</button>
    </div>
    <div class="nexus-layout">
      <div class="card" style="display:flex;flex-direction:column;min-height:0;overflow:hidden">
        <div class="card-head" style="padding-bottom:8px">
          <div class="ch-text"><div class="card-title">Search Results</div><div class="card-sub">GraphQL v2 · works with free accounts</div></div>
        </div>
        <div class="nxm-row" style="padding:0 12px 8px">
          <div class="search">${icon("search")}<input id="nexus-query" placeholder="Search mods — e.g. grass, weather, SkyUI…" value="${esc(state.ui.nexusQuery)}" oninput="onNexusQuery(this.value)" autocomplete="off"></div>
          <button class="btn outline" onclick="searchNexus()" ${state.busy ? "disabled" : ""}>Search</button>
        </div>
        <div class="result-list" data-scroll="nexus-results">${resultRows}</div>
      </div>
      <div class="nexus-col">
        ${filesCard}
        <div class="card" style="display:flex;flex-direction:column;min-height:0;flex:1;overflow:hidden">
          <div class="card-head">
            <div class="ch-text"><div class="card-title">Download Queue</div><div class="card-sub">Synced with MCP · install each file in one click</div></div>
          </div>
          <div class="queue-scroll" data-scroll="queue">${queueRows}</div>
          <div class="table-foot">
            <button class="btn xs outline" onclick="clearQueue(false)">Clear completed</button>
            <button class="btn xs ghost" onclick="clearQueue(true)">Clear all</button>
          </div>
        </div>
      </div>
    </div>
  </div>`;
}

function onNexusQuery(v) { state.ui.nexusQuery = v; render(); }
function onNxmInput(v) { state.ui.nxmInput = v; render(); }

function searchNexus() {
  const q = state.ui.nexusQuery.trim().toLowerCase();
  if (!q) {
    state.ui.nexusResults = NEXUS_RESULTS.slice();
    render();
    toast("Showing popular mods", "Type a keyword to search Nexus Mods.", "info");
    return;
  }
  state.ui.nexusResults = NEXUS_RESULTS.filter(m => (m.title + " " + m.desc + " " + m.author + " " + m.category).toLowerCase().includes(q));
  state.ui.nexusSel = state.ui.nexusResults.length ? state.ui.nexusResults[0].modId : 0;
  render();
  const n = state.ui.nexusResults.length;
  toast(n ? `Found ${n} mod${n > 1 ? "s" : ""}` : "No results", n ? `Matching '${state.ui.nexusQuery.trim()}'` : `Nothing matched '${state.ui.nexusQuery.trim()}'. Try 'sky' or 'snow'.`, n ? "success" : "warning");
}

function selectNexusResult(id) { state.ui.nexusSel = id; render(); }

function queueFile(modId, fileIdx) {
  const m = NEXUS_RESULTS.find(x => x.modId === modId);
  if (!m) return;
  const f = m.files[fileIdx];
  if (!f) return;
  if (state.queue.some(q => q.modName === m.title && q.fileName === f.name && ["Pending", "Downloading", "Installing"].includes(q.status))) {
    toast("Already queued", `${f.name} is already waiting in the queue.`, "info");
    return;
  }
  state.queue.push({
    id: "q" + Date.now() + Math.floor(Math.random() * 100),
    modId: m.modId, modName: m.title, fileName: f.name, size: f.size, status: "Pending",
    category: m.category, author: m.author, version: f.version,
    files: 120 + Math.floor(Math.random() * 800), slug: slugify(m.title),
  });
  render();
  toast("Queued for install", `${m.title} — ${f.name}. Click Install on the queue item.`, "success");
}

function skipQueueItem(id) {
  const q = state.queue.find(x => x.id === id);
  if (!q) return;
  q.status = "Skipped";
  render();
}
function retryQueueItem(id) {
  const q = state.queue.find(x => x.id === id);
  if (!q) return;
  q.status = "Pending";
  render();
}
function clearQueue(all) {
  if (all) state.queue = [];
  else state.queue = state.queue.filter(q => ["Pending", "Downloading", "Installing"].includes(q.status));
  render();
  toast(all ? "Queue cleared" : "Cleared finished items", "", "info");
}

async function runDownload(activityMsg, onFinish) {
  if (state.busy) return;
  state.busy = true;
  state.activity = { kind: "download", pct: 8, msg: activityMsg };
  render();
  await sleep(320);
  state.activity = { kind: "download", pct: 44, msg: activityMsg + " 44%" };
  render();
  await sleep(320);
  state.activity = { kind: "download", pct: 72, msg: "Extracting & installing…" };
  render();
  await sleep(300);
  state.busy = false;
  onFinish();
}

function addInstalledMod(item) {
  if (state.mods.some(m => m.name === item.modName)) return false;
  state.mods.push({
    id: "m" + (state.mods.length + 1) + "n",
    name: item.modName, author: item.author || "Unknown", version: item.version || "1.0",
    enabled: true, category: item.category || "General", files: item.files || 120,
    source: "Nexus Mods",
    dataFiles: ["textures/" + item.slug + "/unique_01.dds", "meshes/" + item.slug + "/unique_01.nif"],
    plugins: [], notes: "Installed from Nexus queue (" + item.fileName + ").",
  });
  state.dirty++;
  return true;
}

async function installQueueItem(id) {
  const q = state.queue.find(x => x.id === id);
  if (!q || state.busy) return;
  q.status = "Installing";
  await runDownload(`Downloading '${q.modName}'…`, () => {
    const added = addInstalledMod(q);
    q.status = "Completed";
    state.activity = { kind: "idle", pct: 100, msg: `Installed '${q.modName}'.` };
    render();
    toast("Mod installed", added ? `${q.modName} (${(q.files || 0).toLocaleString("en-US")} files). It will deploy when you launch the game.` : `${q.modName} was already in the mod list.`, added ? "success" : "info");
  });
}

async function directDownload(modId, fileIdx) {
  if (state.busy) return;
  const m = NEXUS_RESULTS.find(x => x.modId === modId);
  if (!m) return;
  const f = m.files[fileIdx];
  if (!f) return;
  await runDownload(`Downloading '${m.title}'…`, () => {
    const item = { modName: m.title, author: m.author, version: f.version, category: m.category, files: 160 + Math.floor(Math.random() * 600), slug: slugify(m.title), fileName: f.name };
    const added = addInstalledMod(item);
    state.activity = { kind: "idle", pct: 100, msg: `Installed '${m.title}'.` };
    render();
    toast(added ? "Mod installed" : "Already installed", added ? `${m.title} — ${f.name}` : `${m.title} is already in the mod list.`, added ? "success" : "info");
  });
}

async function installNxm() {
  if (state.busy) return;
  const uri = state.ui.nxmInput.trim();
  if (!uri) { toast("Paste a link first", "Example: nxm://skyrimspecialedition/mods/3863/files/…", "warning"); return; }
  if (!/^nxm:\/\//i.test(uri)) { toast("Invalid nxm:// link", "The link must start with nxm://", "danger"); return; }
  const m = NEXUS_RESULTS.find(x => uri.includes("/mods/" + x.modId)) || NEXUS_RESULTS[0];
  const f = m.files[0];
  await runDownload(`Resolving nxm:// link for Mod #${m.modId}…`, () => {
    const item = { modName: m.title, author: m.author, version: f.version, category: m.category, files: 160 + Math.floor(Math.random() * 600), slug: slugify(m.title), fileName: f.name };
    const added = addInstalledMod(item);
    state.ui.nxmInput = "";
    state.activity = { kind: "idle", pct: 100, msg: `Installed '${m.title}' from nxm:// link.` };
    render();
    toast("NXM install complete", added ? `${m.title} installed with API key.` : `${m.title} is already in the mod list.`, added ? "success" : "info");
  });
}

function openMiniBrowser(modId) {
  const id = modId || (NEXUS_RESULTS.find(m => m.modId === state.ui.nexusSel) || state.ui.nexusResults[0] || NEXUS_RESULTS[0]).modId;
  const mod = NEXUS_RESULTS.find(m => m.modId === id) || state.ui.nexusResults.find(m => m.modId === id) || NEXUS_RESULTS[0];
  state.ui.modal = { type: "minibrowser", mod, fileIdx: 0, fileId: null, kind: "url", url: `https://www.nexusmods.com/skyrimspecialedition/mods/${mod.modId}` };
  render();
  toast("Mini-Browser opened", `Loaded '${mod.title}'. Closing it adds the file to the download queue.`, "info");
}

/* ==========================================================================
   Page: Import / Export
   ========================================================================== */

function buildExportJson() {
  return JSON.stringify({
    schemaVersion: "skylight-profile-v1",
    profileName: state.profile,
    exportedAtUtc: new Date().toISOString(),
    gameDomain: "skyrimspecialedition",
    mods: state.mods.map((m, i) => ({ name: m.name, enabled: m.enabled, priority: i, version: m.version, author: m.author, category: m.category })),
    plugins: state.plugins.filter(p => p.enabled).map((p, i) => ({ fileName: p.fileName, enabled: true, loadOrder: i })),
  }, null, 2);
}

function importPageHtml() {
  const enabled = state.mods.filter(m => m.enabled).length;
  const activePlugins = state.plugins.filter(p => p.enabled).length;
  const detect = state.ui.vortexDetected ? `<div class="detect-result">
      <div style="display:flex;align-items:center;gap:8px"><span class="pill good">Found</span><span class="mono" style="font-size:11px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap">C:\\Users\\tobin\\AppData\\Roaming\\Vortex\\skyrimse</span></div>
      <div class="kv-list">
        <div class="kv-row"><span class="k">Mods in Vortex deployment</span><span class="v mono">108</span></div>
        <div class="kv-row"><span class="k">Plugins in load order</span><span class="v mono">214</span></div>
        <div class="kv-row"><span class="k">Profiles · categories</span><span class="v mono">12 · 9</span></div>
        <div class="kv-row"><span class="k">Source folders</span><span class="v">Linked, not copied</span></div>
      </div>
      <div class="btn-row">
        <button class="btn primary sm" onclick="importVortex()" ${state.ui.vortexImported ? "disabled" : ""}>${icon("download")} ${state.ui.vortexImported ? "Imported" : "Import 108 mods"}</button>
        <span class="form-hint">Non-destructive: links to your existing Vortex staging folders.</span>
      </div>
    </div>` : `<div class="form-hint" style="margin-top:10px">Reads state.v2 backups, vortex.deployment.json and staging folders. Nothing is moved or changed in Vortex.</div>`;

  return `<div class="page-inner" data-scroll="page">
    <div class="page-head">
      <div class="ph-text">
        <div class="title-row"><h1 class="page-title">Import / Export</h1><span class="pill">skylight-profile-v1</span></div>
        <p class="page-sub">Move setups between machines with portable Skylight JSON profiles, or bring an existing Vortex install across.</p>
      </div>
    </div>
    <div class="two-col">
      <div class="card">
        <div class="card-head">
          <div class="ch-text"><div class="card-title">Portable Skylight JSON Profile</div><div class="card-sub">${state.mods.length} mods · ${activePlugins} active plugins · current priorities included</div></div>
        </div>
        <div class="card-pad" style="display:flex;flex-direction:column;gap:10px">
          <textarea id="import-json" class="textarea json-area" spellcheck="false" onchange="onImportJson(this.value)" oninput="onImportJson(this.value)">${esc(state.ui.importJson || buildExportJson())}</textarea>
          <div class="btn-row">
            <button class="btn outline sm" onclick="copyExportJson()">${icon("copy")} Copy JSON</button>
            <button class="btn outline sm" onclick="exportJsonFile()">${icon("upload")} Export .json</button>
            <span class="spacer"></span>
            <button class="btn primary sm" onclick="importJsonText()">${icon("download")} Import Profile</button>
          </div>
          <div class="form-hint">Paste or edit JSON above, then Import Profile. The profile is saved as a new profile and can be switched at any time.</div>
        </div>
      </div>
      <div class="stack">
        <div class="card">
          <div class="card-head">
            <div class="ch-text"><div class="card-title">Migrate from Vortex</div><div class="card-sub">Keep your existing downloads and staging folders</div></div>
          </div>
          <div class="card-pad">
            <button class="btn primary" onclick="detectVortex()">${icon("search")} Auto-Detect Vortex</button>
            ${detect}
          </div>
        </div>
        <div class="card">
          <div class="card-head"><div class="ch-text"><div class="card-title">Current Profile Snapshot</div><div class="card-sub">What is saved in state.json right now</div></div></div>
          <div class="card-pad">
            <div class="kv-list">
              <div class="kv-row"><span class="k">Active profile</span><span class="v">${esc(state.profile)}</span></div>
              <div class="kv-row"><span class="k">Theme</span><span class="v">${esc(themeDef(state.theme).name)}</span></div>
              <div class="kv-row"><span class="k">Mods enabled</span><span class="v mono">${enabled} / ${state.mods.length}</span></div>
              <div class="kv-row"><span class="k">Plugins active</span><span class="v mono">${activePlugins}</span></div>
              <div class="kv-row"><span class="k">Overrides detected</span><span class="v mono">${state.c.conflicts.size}</span></div>
              <div class="kv-row"><span class="k">Git checkpoints</span><span class="v mono">${state.checkpoints.length}</span></div>
              <div class="kv-row"><span class="k">Category palette</span><span class="v mono">${CATEGORIES.length} categories</span></div>
            </div>
          </div>
        </div>
      </div>
    </div>
  </div>`;
}

function onImportJson(v) { state.ui.importJson = v; }
function copyExportJson() {
  copyText(state.ui.importJson || buildExportJson(), "Profile JSON copied");
}
function exportJsonFile() {
  const name = `skylight-${state.profile.toLowerCase().replace(/[^a-z0-9]+/g, "-")}.json`;
  toast("Profile exported", `${name} saved to Downloads (prototype).`, "success");
}
function importJsonText() {
  const text = state.ui.importJson || buildExportJson();
  try {
    const doc = JSON.parse(text);
    const nMods = Array.isArray(doc.mods) ? doc.mods.length : 0;
    const nPlugs = Array.isArray(doc.plugins) ? doc.plugins.length : 0;
    if (!doc.schemaVersion || doc.schemaVersion !== "skylight-profile-v1") {
      toast("Unsupported profile schema", "Expected schemaVersion skylight-profile-v1.", "danger");
      return;
    }
    toast("Profile imported", `'${doc.profileName || "Imported"}' — ${nMods} mods, ${nPlugs} plugins validated (prototype preview).`, "success");
  } catch (e) {
    toast("Invalid JSON", "Fix the syntax in the editor before importing.", "danger");
  }
}
function detectVortex() {
  state.ui.vortexDetected = true;
  render();
  toast("Vortex install found", "108 mods, 214 plugins, 12 profiles. Nothing changed yet.", "success");
}
function importVortex() {
  state.ui.vortexImported = true;
  render();
  toast("Vortex import complete", "108 mods linked non-destructively to their existing staging folders.", "success");
}

/* ==========================================================================
   Page: Settings & Themes
   ========================================================================== */

function settingsPageHtml() {
  const s = state.settings;
  const themeCards = THEMES.map(t => {
    const p = t.preview;
    const style = `--pbg:${p.bg};--prail:${p.rail};--pcard:${p.card};--paccent:${p.accent};--ptext:${p.text};--pmuted:${p.muted};--pborder:${p.border}`;
    return `<button class="theme-card${state.theme === t.id ? " active" : ""}" style="${style}" onclick="setTheme('${t.id}')">
      ${state.theme === t.id ? `<span class="tc-check">${icon("check")}</span>` : ""}
      <div class="theme-preview">
        <div class="p-rail"><i></i><i></i><i></i><i></i></div>
        <div class="p-main">
          <div class="p-bar"></div>
          <div class="p-line" style="width:75%"></div>
          <div class="p-card"><span class="p-chip"></span><span class="p-dot"></span><span class="p-dot"></span></div>
        </div>
      </div>
      <div><div class="tc-name">${esc(t.name)}</div><div class="tc-sub">${t.light ? "Light theme" : "Dark theme"} · ${esc(t.sub)}</div></div>
    </button>`;
  }).join("");

  const pathRow = (label, key, detect) => `<div class="form-row">
      <label>${label}</label>
      <input class="input" value="${esc(s[key] || "")}" onchange="setSetting('${key}', this.value)" spellcheck="false">
      <div class="field-btns">${detect ? `<button class="btn outline sm" onclick="detectGamePath()">Detect</button>` : ""}<button class="btn outline sm" onclick="browseToast('${label}')">Browse</button></div>
    </div>`;

  return `<div class="page-inner" data-scroll="page">
    <div class="page-head">
      <div class="ph-text">
        <div class="title-row"><h1 class="page-title">Settings &amp; Themes</h1><span class="pill accent">${icon("palette")} ${esc(themeDef(state.theme).name)}</span></div>
        <p class="page-sub">Appearance, folders, deployment behaviour, Nexus integration and MCP server. Theme is stored per profile.</p>
      </div>
      <div class="head-actions">
        <button class="btn primary" onclick="saveSettings()">${icon("check")} Save Settings</button>
      </div>
    </div>
    <div class="stack">
      <div class="card">
        <div class="card-head">
          <div class="ch-text"><div class="card-title">Appearance &amp; Color Theme</div><div class="card-sub">Applies immediately across all pages and dialogs. Click a card to preview.</div></div>
          <label style="display:inline-flex;align-items:center;gap:7px;font-size:11.5px;color:var(--muted);cursor:pointer">
            <button class="switch${state.compactRail ? " on" : ""}" onclick="toggleCompactSetting()" aria-label="Always compact rail"></button> Always compact rail
          </label>
        </div>
        <div class="card-pad"><div class="theme-grid">${themeCards}</div></div>
      </div>

      <div class="card">
        <div class="card-head"><div class="ch-text"><div class="card-title">Skyrim &amp; Tool Paths</div><div class="card-sub">Where Skyrim, staged mods and downloads live</div></div></div>
        <div class="card-pad form-grid">
          ${pathRow("Skyrim SE Folder", "gamePath", true)}
          ${pathRow("Mod Staging", "stagingPath", false)}
          ${pathRow("Downloads", "downloadsPath", false)}
          ${pathRow("AppData (plugins)", "appDataPath", false)}
          ${pathRow("My Games (SKSE)", "myGamesPath", false)}
          ${pathRow("LOOT Executable", "lootPath", false)}
        </div>
      </div>

      <div class="card">
        <div class="card-head"><div class="ch-text"><div class="card-title">Deployment</div><div class="card-sub">How files are written to Skyrim Data</div></div></div>
        <div class="card-pad" style="display:flex;flex-direction:column;gap:8px">
          <div class="deploy-method">
            <div class="segmented">
              <button class="${s.deployMethod === "Hardlink" ? "active" : ""}" onclick="setDeployMethod('Hardlink')">${icon("bolt")} Hardlink</button>
              <button class="${s.deployMethod === "Copy" ? "active" : ""}" onclick="setDeployMethod('Copy')">${icon("copy")} Copy</button>
            </div>
            <span class="dm-note">${s.deployMethod === "Hardlink" ? "Instant, zero extra disk space. Needs Staging and Skyrim on the same NTFS drive." : "Copies every file into Skyrim Data. Works across drives but is slower and uses disk space."}</span>
          </div>
          <div class="switch-row">
            <button class="switch${s.autoCheckpoint ? " on" : ""}" onclick="toggleSetting('autoCheckpoint')" aria-label="Auto checkpoint"></button>
            <div class="sr-text"><div class="sr-title">Create a Git checkpoint on every Deploy</div><div class="sr-sub">Roll back a broken load order in one click.</div></div>
          </div>
          <div class="switch-row">
            <button class="switch${s.autoDeployOnLaunch ? " on" : ""}" onclick="toggleSetting('autoDeployOnLaunch')" aria-label="Auto deploy on launch"></button>
            <div class="sr-text"><div class="sr-title">Auto-deploy before launching SKSE64</div><div class="sr-sub">Applies pending toggles and priorities first.</div></div>
          </div>
        </div>
      </div>

      <div class="card">
        <div class="card-head"><div class="ch-text"><div class="card-title">Nexus Mods Integration</div><div class="card-sub">Premium API key enables direct nxm:// downloads and metadata</div></div></div>
        <div class="card-pad" style="display:flex;flex-direction:column;gap:9px">
          <div class="copy-row">
            <input class="input mono" style="font-size:11.5px" type="${s.showKey ? "text" : "password"}" value="${esc(s.nexusKey)}" onchange="setSetting('nexusKey', this.value)" aria-label="Nexus API key">
            <button class="icon-btn bordered" onclick="toggleSetting('showKey')" title="${s.showKey ? "Hide key" : "Show key"}" aria-label="Toggle key visibility">${icon(s.showKey ? "eyeOff" : "eye")}</button>
            <button class="btn primary" onclick="validateNexusKey()">${icon("shield")} Validate &amp; Save</button>
          </div>
          <div class="btn-row">
            <button class="btn outline sm" onclick="registerNxm()">${icon("external")} Register nxm:// Protocol</button>
            <span class="form-hint">Nexus links open Skylight directly and start the download queue.</span>
          </div>
        </div>
      </div>

      <div class="card">
        <div class="card-head">
          <div class="ch-text"><div class="card-title">MCP Server (Model Context Protocol)</div><div class="card-sub">Connect AI assistants to inspect conflicts, sort LOOT, tune INIs and read SKSE logs. 36 tools over stdio.</div></div>
          <div class="btn-row">
            <button class="btn outline sm" onclick="copyText(MCP_SNIPPET, 'MCP config JSON copied')">${icon("copy")} Copy JSON</button>
            <button class="btn primary sm" onclick="testMcp()">${icon("terminal")} Test MCP</button>
          </div>
        </div>
        <div class="card-pad">
          <div class="console" style="font-size:11px">${esc(MCP_SNIPPET)}</div>
        </div>
      </div>
    </div>
  </div>`;
}

function setSetting(key, val) { state.settings[key] = val; }
function toggleSetting(key) { state.settings[key] = !state.settings[key]; if (key === "showKey") { render(); return; } render(); }
function toggleCompactSetting() { state.compactRail = !state.compactRail; render(); }
function setDeployMethod(m) { state.settings.deployMethod = m; render(); toast("Deploy method set", m === "Hardlink" ? "Hardlinks need Staging and Skyrim on the same drive." : "Files are copied into Skyrim Data.", "info"); }
function detectGamePath() { toast("Skyrim SE detected", "Found at C:\\Program Files (x86)\\Steam\\steamapps\\common\\Skyrim Special Edition", "success"); }
function browseToast(label) { toast("Folder picker", `Native folder picker for ${label} opens in the real app.`, "info"); }
function saveSettings() { toast("Settings saved", "Paths, deployment and integration settings stored to state.json.", "success"); }
function validateNexusKey() { toast("API key validated", "Nexus user: tobin · Premium active · key saved.", "success"); }
function registerNxm() { toast("nxm:// protocol registered", "Nexus Mods links will now open in Skylight.", "success"); }
function testMcp() { toast("MCP server OK", "Handshake complete — 36 tools available over stdio.", "success"); }

/* ==========================================================================
   Keyboard shortcuts, resize, init
   ========================================================================== */

function toggleSelectedMods() {
  if (state.busy) return;
  const ids = state.ui.modsSelected;
  if (!ids.size) return;
  const list = state.mods.filter(m => ids.has(m.id));
  const turnOn = list.some(m => !m.enabled);
  list.forEach(m => {
    m.enabled = turnOn;
    state.plugins.forEach(p => { if (p.modId === m.id && !p.base) p.enabled = turnOn; });
  });
  state.dirty++;
  render();
}

function onKeyDown(e) {
  const t = e.target;
  const tag = (t && t.tagName) || "";
  const typing = tag === "INPUT" || tag === "TEXTAREA" || (t && t.isContentEditable);

  if (e.key === "Escape") {
    if (state.ui.modal) {
      if (state.ui.modal.type === "minibrowser") closeMiniBrowser(); else closeModal();
      e.preventDefault(); return;
    }
    if (state.ui.profileMenuOpen || state.ui.modsMenu || state.ui.pluginMenu || state.ui.catMenu) { closeMenus(); e.preventDefault(); return; }
    if (state.ui.modsDetails) { closeDetails(); e.preventDefault(); return; }
    if (state.page === "graph" && state.ui.graphSel) { state.ui.graphSel = null; render(); e.preventDefault(); return; }
    return;
  }

  if (e.key === "Enter" && typing) {
    if (t.id === "cp-input") { e.preventDefault(); createCheckpoint(); return; }
    if (t.id === "nexus-query") { e.preventDefault(); searchNexus(); return; }
    if (t.id === "nxm-input") { e.preventDefault(); installNxm(); return; }
    if (t.id === "install-link") { e.preventDefault(); installFromLink(); return; }
    if (t.id === "mods-search" || t.id === "plugins-search" || t.id === "graph-search" || t.id === "log-search") { e.preventDefault(); return; }
  }

  if (typing || e.ctrlKey || e.metaKey || e.altKey) return;

  if (e.key === "/") {
    const id = { mods: "mods-search", plugins: "plugins-search", graph: "graph-search", logs: "log-search", nexus: "nexus-query" }[state.page];
    const el = id && document.getElementById(id);
    if (el) { e.preventDefault(); el.focus(); if (el.select) el.select(); }
    return;
  }

  if (e.key === " " && state.page === "mods" && state.ui.modsSelected.size > 0) {
    e.preventDefault();
    toggleSelectedMods();
    return;
  }

  if (e.key === " " && state.page === "plugins" && state.ui.pluginSelected.size > 0) {
    e.preventDefault();
    const names = Array.from(state.ui.pluginSelected);
    const anyOff = state.plugins.some(p => names.includes(p.fileName) && !p.enabled && !p.base);
    batchPluginsEnabled(anyOff);
    return;
  }
}

let resizeRaf = 0;
function init() {
  try {
    const params = new URLSearchParams(location.hash.replace(/^#/, ""));
    const pg = params.get("page");
    if (pg && ["mods", "graph", "plugins", "checkpoints", "logs", "nexus", "import", "settings"].includes(pg)) state.page = pg;
    const th = params.get("theme");
    if (th && THEMES.some(t => t.id === th)) {
      state.theme = th;
      const prof = PROFILES.find(p => p.name === state.profile);
      if (prof) prof.theme = th;
    }
    if (params.get("mode") === "matrix") state.ui.graphMode = "matrix";
    if (state.page === "import") state.ui.importJson = buildExportJson();
  } catch (e) { /* hash is optional */ }
  bindPanEvents();
  document.addEventListener("keydown", onKeyDown);
  window.addEventListener("resize", () => {
    if (resizeRaf) return;
    resizeRaf = requestAnimationFrame(() => {
      resizeRaf = 0;
      render();
    });
  });
  window.addEventListener("beforeunload", () => { /* prototype */ });
  render();
}

init();

