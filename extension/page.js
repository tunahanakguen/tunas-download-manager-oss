// TUNAS Download Manager – läuft in der Seite selbst (MAIN world), nicht isoliert.
// Manche Player tarnen ihre HLS-Liste (Adresse ohne .m3u8, falscher Content-Type). Der Inhalt verrät sie:
// Er beginnt mit „#EXTM3U“. Gefundene Adressen gehen per postMessage an content.js im selben Frame.
(() => {
  if (window.__tunasPage) return;
  window.__tunasPage = true;

  const seen = new Set();
  function report(url) {
    try { url = new URL(url, location.href).href; } catch { return; }
    if (!/^https?:/i.test(url) || seen.has(url) || /\.m3u8(\?|$)/i.test(url)) return; // mit Endung erkennt es schon webRequest
    seen.add(url);
    window.postMessage({ __tunasStream: url }, "*");
  }
  const isPlaylist = (text) => typeof text === "string" && text.trimStart().startsWith("#EXTM3U");

  const open = XMLHttpRequest.prototype.open;
  XMLHttpRequest.prototype.open = function (method, url, ...rest) {
    this.__tunasUrl = url;
    return open.call(this, method, url, ...rest);
  };
  const send = XMLHttpRequest.prototype.send;
  XMLHttpRequest.prototype.send = function (...args) {
    this.addEventListener("load", () => {
      try {
        if (this.responseType === "" || this.responseType === "text") {
          if (isPlaylist(this.responseText.slice(0, 64))) report(this.responseURL || this.__tunasUrl);
        } else if (this.responseType === "arraybuffer" && this.response?.byteLength < 2_000_000) {
          if (isPlaylist(new TextDecoder().decode(new Uint8Array(this.response, 0, Math.min(64, this.response.byteLength)))))
            report(this.responseURL || this.__tunasUrl);
        }
      } catch { }
    });
    return send.apply(this, args);
  };

  const fetchOriginal = window.fetch;
  window.fetch = async function (...args) {
    const response = await fetchOriginal.apply(this, args);
    try {
      // Nur den Anfang lesen, dann abbrechen: Segmente und große Dateien bleiben unberührt.
      if (response.ok && response.body && !/^(video|audio)\//i.test(response.headers.get("content-type") || "")) {
        const reader = response.clone().body.getReader();
        reader.read().then(({ value }) => {
          reader.cancel().catch(() => { });
          if (value && isPlaylist(new TextDecoder().decode(value.subarray(0, 64)))) report(response.url);
        }).catch(() => { });
      }
    } catch { }
    return response;
  };
})();
