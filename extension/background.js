// TUNAS Download Manager – Browser-Erweiterung (Chrome, Edge, Firefox).
// Texte in _locales (de, en); der Browser wählt nach seiner Sprache.
// Übernimmt Downloads mit bekannten Dateitypen und reicht sie über den Native-Messaging-Host
// (com.tunas.dm → TunasDM.Host.exe → Named Pipe) an die App weiter.

const HOST = "com.tunas.dm";
const PROTOCOL = 1;

let port = null;
let config = null;      // von der App: { enabled, extensions, excludedSites }
let lastError = null;
let enabled = true;     // Schalter über das Symbol in der Leiste

// ---------- Verbindung zur App ----------

function connect() {
  if (port) return port;
  try {
    port = chrome.runtime.connectNative(HOST);
  } catch (e) {
    lastError = String(e);
    port = null;
    updateBadge();
    scheduleRetry();
    return null;
  }
  const current = port;
  port.onMessage.addListener(onAppMessage);
  port.onDisconnect.addListener(() => {
    if (port !== current) return; // alte Verbindung nach „Neu verbinden“
    lastError = chrome.runtime.lastError?.message ?? t("disconnected");
    port = null;
    config = null;
    updateBadge();
    scheduleRetry();
  });
  port.postMessage({ type: "hello", v: PROTOCOL, browser: browserName(), extVersion: chrome.runtime.getManifest().version });
  return port;
}

// Wer vor der ersten Antwort der App fragt (z. B. das Video-Symbol beim Seitenstart), wartet hier.
let configWaiters = [];

function waitForConfig(ms) {
  if (config) return Promise.resolve(config);
  connect();
  return new Promise((resolve) => {
    configWaiters.push(resolve);
    setTimeout(() => resolve(config), ms);
  });
}

// Verbindung verwerfen und neu aufbauen; liefert die Einstellungen der App oder null.
async function reconnect() {
  const old = port;
  port = null;
  config = null;
  try { old?.disconnect(); } catch { }
  return waitForConfig(4000);
}

// Ohne Verbindung jede Minute neu versuchen (App beendet, Browser vor der App gestartet …).
const RETRY_ALARM = "tunas-reconnect";

function scheduleRetry() {
  if (enabled) chrome.alarms.create(RETRY_ALARM, { periodInMinutes: 1 });
}

chrome.alarms.onAlarm.addListener((alarm) => {
  if (alarm.name !== RETRY_ALARM) return;
  if (!enabled || config) chrome.alarms.clear(RETRY_ALARM);
  else if (!port) connect();
});

function onAppMessage(message) {
  if (message.type === "config") {
    config = message;
    lastError = null;
    chrome.alarms.clear(RETRY_ALARM);
    configWaiters.forEach((resolve) => resolve(config));
    configWaiters = [];
  } else if (message.type === "error") {
    lastError = message.message;
  }
  updateBadge();
}

function send(message) {
  const p = connect();
  if (!p) return false;
  try {
    p.postMessage({ v: PROTOCOL, ...message });
    return true;
  } catch (e) {
    lastError = String(e);
    return false;
  }
}

function t(key) {
  return chrome.i18n.getMessage(key) || key;
}

function browserName() {
  if (navigator.userAgent.includes("Firefox/")) return "firefox";
  return navigator.userAgent.includes("Edg/") ? "edge" : "chrome";
}

// ---------- Downloads übernehmen ----------

function extensionOf(name) {
  const base = (name || "").split(/[\\/]/).pop();
  const dot = base.lastIndexOf(".");
  return dot > 0 ? base.slice(dot + 1).toLowerCase() : "";
}

function nameFromUrl(url) {
  try {
    return decodeURIComponent(new URL(url).pathname.split("/").pop() || "");
  } catch {
    return "";
  }
}

function globToRegExp(pattern) {
  const escaped = pattern.trim().toLowerCase().replace(/[.+?^${}()|[\]\\]/g, "\\$&").replace(/\*/g, ".*");
  return new RegExp(`^${escaped}$`);
}

function isExcluded(url) {
  if (!config?.excludedSites?.length) return false;
  let host;
  try {
    host = new URL(url).hostname.toLowerCase();
  } catch {
    return true;
  }
  return config.excludedSites.some((site) => globToRegExp(site).test(host));
}

function shouldCapture(item, fileName) {
  if (!enabled || !config?.enabled) return false;       // App nicht verbunden: Browser lädt selbst
  if (item.incognito) return false;                       // privates Fenster bleibt privat
  if (item.byExtensionId) return false;                   // Downloads anderer Erweiterungen nicht anfassen
  const url = item.finalUrl || item.url;
  if (!/^https?:/i.test(url)) return false;               // blob:, data:, file: kann die App nicht laden
  if (!config.extensions.includes(extensionOf(fileName))) return false;
  return !isExcluded(url);
}

async function cookiesFor(url) {
  try {
    const cookies = await chrome.cookies.getAll({ url });
    return cookies.map((c) => `${c.name}=${c.value}`).join("; ");
  } catch {
    return "";
  }
}

async function takeOver(item, fileName) {
  const url = item.finalUrl || item.url;
  // Erst abbrechen und aus der Browser-Liste entfernen, dann an die App geben.
  try {
    await chrome.downloads.cancel(item.id);
    await chrome.downloads.erase({ id: item.id });
  } catch {
    // Schon beendet; trotzdem übergeben.
  }
  const sent = send({
    type: "download",
    url,
    fileName,
    fileSize: item.fileSize > 0 ? item.fileSize : item.totalBytes > 0 ? item.totalBytes : null,
    mime: item.mime || null,
    referrer: item.referrer || null,
    cookies: await cookiesFor(url),
    userAgent: navigator.userAgent,
  });
  if (!sent) {
    // App nicht erreichbar: der Browser lädt doch selbst.
    chrome.downloads.download({ url, filename: fileName || undefined });
  }
}

if (chrome.downloads.onDeterminingFilename) {
  // Chrome/Edge: onDeterminingFilename kennt Dateiname, Typ und Größe – der richtige Moment für die Entscheidung.
  chrome.downloads.onDeterminingFilename.addListener((item, suggest) => {
    const fileName = (item.filename || "").split(/[\\/]/).pop();
    if (shouldCapture(item, fileName)) {
      takeOver(item, fileName);
    }
    suggest();
  });
} else {
  // Firefox kennt onDeterminingFilename nicht; bei onCreated steht der Zielpfad (und damit der Name) schon fest.
  chrome.downloads.onCreated.addListener((item) => {
    const fileName = (item.filename || "").split(/[\\/]/).pop() || nameFromUrl(item.url);
    if (shouldCapture(item, fileName)) {
      takeOver(item, fileName);
    }
  });
}

// ---------- Kontextmenü ----------

function createMenus() {
  chrome.contextMenus.removeAll(() => {
    chrome.contextMenus.create({ id: "tunas-link", title: t("menuLink"), contexts: ["link", "image", "video", "audio"] });
    chrome.contextMenus.create({ id: "tunas-all", title: t("menuAll"), contexts: ["page", "selection"] });
    chrome.contextMenus.create({ id: "tunas-grab", title: t("menuGrab"), contexts: ["page"] });
  });
}

chrome.runtime.onInstalled.addListener(createMenus);
chrome.runtime.onStartup.addListener(createMenus);

chrome.contextMenus.onClicked.addListener(async (info, tab) => {
  if (info.menuItemId === "tunas-link") {
    const url = info.linkUrl || info.srcUrl;
    if (!url || !DOWNLOAD_URL.test(url)) return;
    send({ type: "download", url, referrer: info.pageUrl || null, cookies: await cookiesFor(url), userAgent: navigator.userAgent });
  } else if (info.menuItemId === "tunas-all" && tab?.id != null) {
    const results = await chrome.scripting.executeScript({
      target: { tabId: tab.id },
      func: collectLinks,
      args: [Boolean(info.selectionText)],
    });
    const links = results?.[0]?.result ?? [];
    if (links.length) {
      // Vorschlag für den Ordnernamen: die Überschrift auf der Seite, sonst der Titel des Tabs.
      const heading = await chrome.scripting.executeScript({ target: { tabId: tab.id }, func: pageHeading }).catch(() => null);
      send({ type: "links", links, title: heading?.[0]?.result || tab.title || null, referrer: tab.url, userAgent: navigator.userAgent });
    }
  } else if (info.menuItemId === "tunas-grab") {
    const url = info.pageUrl || tab?.url;
    if (url && /^https?:/i.test(url)) send({ type: "grab", url });
  }
});

const DOWNLOAD_URL = /^(https?|ftpe?s?):/i;

// Läuft in der Seite: ihre sichtbare Hauptüberschrift, oder null. Viele Seiten setzen auch ihr Logo als <h1>:
// der Name der Website zählt darum nicht, und eine Überschrift, die auch im Titel steht, geht vor.
function pageHeading() {
  const clean = (text) => (text || "").replace(/\s+/g, " ").trim();
  const meta = (name) => clean(document.querySelector(`meta[property="${name}"]`)?.content);
  const simple = (text) => text.toLowerCase().replace(/^www\./, "").replace(/[^\p{L}\p{N}]/gu, "");
  const host = location.hostname.replace(/^www\./, "");
  const site = new Set([meta("og:site_name"), host, host.split(".").slice(0, -1).join(".")].map(simple));
  const usable = (text) => simple(text) !== "" && !site.has(simple(text));
  const visible = (el) => el.getClientRects().length > 0 && getComputedStyle(el).visibility !== "hidden";

  const headings = [...document.querySelectorAll("h1")].filter(visible).map((h) => clean(h.innerText)).filter(usable);
  const title = simple(document.title);
  const inTitle = headings.filter((h) => title.includes(simple(h))).sort((a, b) => b.length - a.length);
  return inTitle[0] || headings[0] || [meta("og:title")].find(usable) || null;
}

// Läuft in der Seite: alle Links sammeln (bei Auswahl nur die markierten).
function collectLinks(selectionOnly) {
  const selection = window.getSelection();
  const ranges = [];
  if (selectionOnly && selection) {
    for (let i = 0; i < selection.rangeCount; i++) ranges.push(selection.getRangeAt(i));
  }
  const inSelection = (node) => !ranges.length || ranges.some((r) => r.intersectsNode(node));
  const seen = new Set();
  const links = [];
  const add = (url, text, node) => {
    // Eigene Kopie des Musters: die Funktion läuft in der Seite und sieht DOWNLOAD_URL nicht.
    if (!url || seen.has(url) || !/^(https?|ftpe?s?):/i.test(url) || !inSelection(node)) return;
    seen.add(url);
    links.push({ url, text: (text || "").trim().slice(0, 200) || null });
  };
  for (const a of document.querySelectorAll("a[href]")) add(a.href, a.textContent, a);
  for (const m of document.querySelectorAll("img[src], video[src], audio[src], source[src]")) add(m.src, m.alt || m.title, m);
  return links.slice(0, 5000);
}

// ---------- Videos: Symbol über dem Video und Stream-Erkennung ----------

// HLS-/DASH-Listen pro Tab merken; YouTube braucht sie nicht (yt-dlp nimmt die Seiten-URL),
// andere Seiten liefern so die eigentliche Stream-Adresse.
// Mit dem Frame, der sie geladen hat: Ein Klick auf „Video laden“ nimmt die Streams seines Players,
// nicht die eines früher geöffneten Players im selben Tab.
const streams = new Map(); // tabId → [{ url, kind, frameId }]

function addStream(tabId, frameId, url, kind) {
  if (tabId < 0 || /googlevideo\.com/i.test(url)) return;
  const list = streams.get(tabId) ?? [];
  if (list.some((s) => s.url === url)) return;
  list.push({ url, kind, frameId });
  streams.set(tabId, list.slice(-20));
}

chrome.webRequest.onBeforeRequest.addListener((details) => {
  const match = /\.(m3u8|mpd)(\?|$)/i.exec(details.url);
  if (match) addStream(details.tabId, details.frameId, details.url, match[1].toLowerCase() === "mpd" ? "dash" : "hls");
}, { urls: ["<all_urls>"], types: ["media", "xmlhttprequest", "other"] });

// Dateien, die ein <video>/<audio> direkt abspielt (MP4, WebM …), mit Größe und Typ aus der Antwort.
// Kennt yt-dlp eine Seite nicht oder lehnt sie ab, lädt TUNAS genau diese Datei. Stream-Listen ohne
// .m3u8/.mpd in der Adresse erkennt erst der Content-Type.
const files = new Map(); // tabId → [{ url, size, mime }]

chrome.webRequest.onHeadersReceived.addListener((details) => {
  if (details.tabId < 0 || /googlevideo\.com/i.test(details.url)) return;
  const header = (name) => details.responseHeaders?.find((h) => h.name.toLowerCase() === name)?.value ?? "";
  const mime = header("content-type").split(";")[0].trim().toLowerCase();
  if (/mpegurl|dash\+xml/.test(mime)) {
    addStream(details.tabId, details.frameId, details.url, mime.includes("dash") ? "dash" : "hls");
    return;
  }
  if (details.type !== "media" || !/^(video|audio)\//.test(mime)) return;
  // Bei Teilanfragen steht die Gesamtgröße in Content-Range („bytes 0-1023/52428800“).
  const total = /\/(\d+)\s*$/.exec(header("content-range"))?.[1] ?? header("content-length");
  const list = files.get(details.tabId) ?? [];
  const known = list.find((f) => f.url === details.url);
  if (known) { known.size ||= Number(total) || 0; return; }
  list.push({ url: details.url, size: Number(total) || 0, mime, frameId: details.frameId });
  files.set(details.tabId, list.slice(-10));
}, { urls: ["<all_urls>"], types: ["media", "xmlhttprequest", "other"] }, ["responseHeaders"]);

chrome.webNavigation.onCommitted.addListener((details) => {
  if (details.frameId === 0) {
    streams.delete(details.tabId);
    files.delete(details.tabId);
    return;
  }
  // Ein Player-Frame lädt etwas Neues (anderer Server, anderes Video): seine alten Streams verwerfen.
  for (const map of [streams, files]) {
    const list = map.get(details.tabId);
    if (list) map.set(details.tabId, list.filter((s) => s.frameId !== details.frameId));
  }
});
chrome.tabs.onRemoved.addListener((tabId) => {
  streams.delete(tabId);
  files.delete(tabId);
});

// Hinweise ins App-Protokoll, damit sich ein fehlendes Video-Symbol ohne Entwicklertools klären lässt.
function diag(sender, text) {
  let host = "?";
  try { host = new URL(sender.url || sender.tab?.url).hostname; } catch { }
  send({ type: "diag", text: `${host}: ${text}` });
}

// Hat der angeklickte Player eigene Streams/Dateien, nur diese; sonst alle des Tabs.
function ofFrame(list, frameId) {
  const own = list.filter((s) => s.frameId === frameId);
  return own.length ? own : list;
}

async function sendMedia(message, sender) {
  const frameId = message.frameId ?? sender.frameId ?? 0;
  const tabStreams = ofFrame(streams.get(sender.tab?.id) ?? [], frameId);
  // Die angeklickte Quelle zuerst, falls der Player sie direkt abspielt (kein blob:).
  const tabFiles = [...ofFrame(files.get(sender.tab?.id) ?? [], frameId)]
    .sort((a, b) => (b.url === message.src) - (a.url === message.src) || b.size - a.size);
  const withCookies = await Promise.all(tabFiles.map(async (f) => ({ ...f, cookies: await cookiesFor(f.url) })));
  if (!tabFiles.length && !tabStreams.length) diag(sender, "Keine Videodatei und kein Stream im Netzverkehr gesehen");
  return send({
    type: "media",
    src: message.src,                      // direkte Quelle des angeklickten Videos, falls vorhanden
    url: message.url,                      // Seite oder eingebetteter Frame (z. B. youtube.com/embed/…)
    pageUrl: sender.tab?.url ?? null,
    // Titel des Tabs: im Player-Frame steht oft nur eine Nummer.
    title: sender.tab?.title || message.title || null,
    // Der Player-Frame lädt die Streams; CDNs prüfen oft genau diesen Referer.
    referrer: message.url || sender.tab?.url || null,
    userAgent: navigator.userAgent,
    streams: tabStreams.map((s) => s.url),
    files: withCookies,
  });
}

chrome.runtime.onMessage.addListener((message, sender, reply) => {
  if (message?.type === "tunas-video-config") {
    waitForConfig(3000).then((c) => {
      const on = Boolean(enabled && c?.enabled && c?.videoButton);
      if (!on) diag(sender, `Video-Symbol aus (Leiste ${enabled ? "an" : "aus"}, App ${c ? (c.enabled ? "an" : "aus") : "nicht verbunden"}, Symbol ${c?.videoButton ? "an" : "aus"})`);
      reply({ videoButton: on });
    });
    return true; // Antwort kommt asynchron
  }
  // Hilfeseite: Zustand abfragen und neu verbinden.
  if (message?.type === "tunas-status") {
    reply({ enabled, connected: Boolean(config), error: lastError, browser: browserName(), version: chrome.runtime.getManifest().version });
    return;
  }
  if (message?.type === "tunas-reconnect") {
    enabled = true;
    chrome.storage.local.set({ enabled });
    reconnect().then((c) => {
      updateBadge();
      reply({ connected: Boolean(c), error: lastError });
    });
    return true;
  }
  if (message?.type === "tunas-diag") {
    diag(sender, message.text);
    return;
  }
  // Video in einem Unterframe: das Hauptfenster soll das Symbol über dem Frame zeigen.
  if (message?.type === "tunas-frame-video") {
    if (!sender.tab || !sender.frameId) { reply({ shown: false }); return; }
    const info = { ...message.info, frameId: sender.frameId };
    chrome.tabs.sendMessage(sender.tab.id, { ...message, info, type: "tunas-show-frame", frameUrl: sender.url }, { frameId: 0 },
      (answer) => reply({ shown: !chrome.runtime.lastError && Boolean(answer?.shown) }));
    return true;
  }
  if (message?.type === "tunas-video") {
    sendMedia(message, sender).then((sent) => reply({ ok: sent }));
    return true;
  }
});

// ---------- Symbol in der Leiste: Übernahme ein/aus ----------

function updateBadge() {
  let text = "";
  let title = "TUNAS Download Manager";
  if (!enabled) {
    text = t("badgeOff");
    title += ` – ${t("titleOffClick")}`;
  } else if (!config) {
    text = "!";
    title += ` – ${t("titleNotConnected")}${lastError ? `: ${lastError}` : ""} (${t("titleRetryClick")})`;
  } else if (!config.enabled) {
    text = t("badgeOff");
    title += ` – ${t("titleOffInApp")}`;
  } else {
    title += ` – ${t("titleActive")}`;
  }
  chrome.action.setBadgeText({ text });
  chrome.action.setBadgeBackgroundColor({ color: text === "!" ? "#FF6464" : "#6C6C72" });
  chrome.action.setTitle({ title });
}

// Rotes „!“: erst neu verbinden; klappt es nicht, erklärt die Hilfeseite die nächsten Schritte.
// Sonst schaltet der Klick die Übernahme ein und aus.
chrome.action.onClicked.addListener(async () => {
  if (enabled && !config) {
    chrome.action.setBadgeText({ text: "…" });
    const c = await reconnect();
    updateBadge();
    if (!c) chrome.tabs.create({ url: chrome.runtime.getURL("help.html") });
    return;
  }
  enabled = !enabled;
  await chrome.storage.local.set({ enabled });
  if (enabled) connect();
  updateBadge();
});

// ---------- Start ----------

chrome.storage.local.get({ enabled: true }).then((state) => {
  enabled = state.enabled;
  connect();
  updateBadge();
});
