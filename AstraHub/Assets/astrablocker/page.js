// AstraBlocker — Pubs YouTube.
// 1. Retire les publicités de la réponse du lecteur YouTube avant qu'il ne la lise.
// 2. Quand une vidéo devait commencer par une pub, le serveur de YouTube retient la vidéo pendant la durée de la pub
//    (consigne d'attente signée, vérifiée de son côté). Pendant cette attente, les morceaux de vidéo sont demandés au
//    serveur du client iOS de YouTube, qui sert le début des mêmes fichiers sans pub ; ensuite tout repasse par le
//    serveur web, comme d'habitude. En cas d'échec, rien n'est forcé : le lecteur attend comme avant.
// 3. Filet de sécurité : si une pub passe malgré tout, son coupé, pub sautée et bouton « Passer » cliqué.
// Rien n'est envoyé ailleurs qu'à YouTube.
(() => {
  'use strict';
  if (window.__astrahubYt) return;
  window.__astrahubYt = true;

  // ───────── Réponse du lecteur : retrait des pubs ─────────
  const AD_KEYS = ['adPlacements', 'adSlots', 'playerAds', 'adBreakHeartbeatParams', 'adBreakParams', 'no_ads'];
  const AD_TEXT = /adPlacements|adSlots|playerAds|adBreak|bkaEnforcement|no_ads/;

  // Compteur du panneau d'AstraBlocker (relayé par relais.js, rien ne sort du navigateur).
  const tell = (k) => { try { document.dispatchEvent(new CustomEvent('astrablocker', { detail: k })); } catch (_) { /* rien */ } };
  const counted = new Set();

  const prune = (o) => {
    const had = AD_KEYS.some((k) => k in o);
    for (const k of AD_KEYS) if (k in o) delete o[k];
    const vid = had && o.videoDetails && o.videoDetails.videoId;
    if (vid && !counted.has(vid)) { counted.add(vid); tell('pub'); }
    // Le message « les bloqueurs de pub ne sont pas autorisés » reste dans la réponse : la page de YouTube vérifie
    // ses champs (liste signée dans responseContext) et, s'il manque, couvre le lecteur d'une fausse erreur.
    // La fenêtre est fermée plus bas, au moment où YouTube l'affiche.
    // Vidéo qui avait des pubs : le relais iOS est préparé pour l'attente qui va suivre.
    if (had && o.videoDetails && o.streamingData && o.streamingData.serverAbrStreamingUrl) prepareRelay(o.videoDetails.videoId, o.streamingData.serverAbrStreamingUrl);
  };

  const clean = (o) => {
    if (!o || typeof o !== 'object') return o;
    try {
      if (Array.isArray(o)) { for (const x of o) clean(x); return o; }
      prune(o);
      if (o.playerResponse) prune(o.playerResponse);
      if (o.response && o.response.playerResponse) prune(o.response.playerResponse);
    } catch (_) { /* une structure inattendue ne doit jamais casser la page */ }
    return o;
  };

  // ───────── Format UMP et protobuf des réponses de streaming (SABR) ─────────
  const uvar = (b, i) => {
    const x = b[i];
    if (x < 128) return [x, i + 1];
    if (x < 192) return [(x & 0x3f) + b[i + 1] * 64, i + 2];
    if (x < 224) return [(x & 0x1f) + (b[i + 1] + b[i + 2] * 256) * 32, i + 3];
    if (x < 240) return [(x & 0x0f) + (b[i + 1] + b[i + 2] * 256 + b[i + 3] * 65536) * 16, i + 4];
    return [(b[i + 1] | (b[i + 2] << 8) | (b[i + 3] << 16)) + b[i + 4] * 16777216, i + 5];
  };
  const uenc = (v) => {
    if (v < 128) return [v];
    if (v < 16384) return [0x80 | (v & 0x3f), v >> 6];
    if (v < 2097152) return [0xc0 | (v & 0x1f), (v >> 5) & 0xff, (v >> 13) & 0xff];
    if (v < 268435456) return [0xe0 | (v & 0x0f), (v >> 4) & 0xff, (v >> 12) & 0xff, (v >> 20) & 0xff];
    return [0xf0, v & 0xff, (v >> 8) & 0xff, (v >> 16) & 0xff, (v >>> 24) & 0xff];
  };
  const cat = (arr) => {
    const o = new Uint8Array(arr.reduce((a, c) => a + c.length, 0));
    let k = 0;
    for (const c of arr) { o.set(c, k); k += c.length; }
    return o;
  };
  // Parties UMP complètes ; « media » vaut vrai dès qu'un morceau de vidéo apparaît.
  const parts = (b) => {
    const list = [];
    let i = 0, media = false;
    while (i < b.length) {
      const st = i;
      let t, n;
      try { [t, i] = uvar(b, i); [n, i] = uvar(b, i); } catch (_) { return { list, media, rest: b.subarray(st) }; }
      if (t === 20 || t === 21) media = true;
      if (i + n > b.length || isNaN(n)) return { list, media, rest: b.subarray(st) };
      list.push({ t, p: b.subarray(i, i + n) });
      i += n;
    }
    return { list, media, rest: null };
  };
  const join = (list) => cat(list.map((x) => cat([Uint8Array.from([...uenc(x.t), ...uenc(x.p.length)]), x.p])));

  const pvar = (b, i) => { let r = 0, s = 0, x; do { x = b[i++]; r += (x & 0x7f) * 2 ** s; s += 7; } while (x >= 128); return [r, i]; };
  const venc = (v) => { const o = []; while (v >= 128) { o.push((v % 128) | 128); v = Math.floor(v / 128); } o.push(v); return o; };
  const fields = (b) => {
    const list = [];
    let i = 0;
    while (i < b.length) {
      const st = i;
      const [key, j] = pvar(b, i);
      i = j;
      const f = Math.floor(key / 8), t = key & 7;
      let v = null, d = null;
      if (t === 0) [v, i] = pvar(b, i);
      else if (t === 2) { let n; [n, i] = pvar(b, i); d = b.subarray(i, i + n); i += n; }
      else if (t === 5) i += 4;
      else if (t === 1) i += 8;
      else throw new Error('protobuf');
      list.push({ f, t, v, d, raw: b.subarray(st, i) });
    }
    return list;
  };
  const field = (f, x) => {
    if (typeof x === 'number') return Uint8Array.from([...venc(f * 8), ...venc(x)]);
    const d = typeof x === 'string' ? new TextEncoder().encode(x) : x;
    return cat([Uint8Array.from([...venc(f * 8 + 2), ...venc(d.length)]), d]);
  };
  const without = (b, drop) => cat(fields(b).filter((x) => !drop.includes(x.f)).map((x) => x.raw));
  const b64 = (s) => {
    s = s.replace(/-/g, '+').replace(/_/g, '/');
    const bin = atob(s + '='.repeat((4 - (s.length % 4)) % 4));
    return Uint8Array.from(bin, (c) => c.charCodeAt(0));
  };
  const bytes = async (body) => {
    if (body instanceof Uint8Array) return body;
    if (body instanceof ArrayBuffer) return new Uint8Array(body);
    if (ArrayBuffer.isView(body)) return new Uint8Array(body.buffer, body.byteOffset, body.byteLength);
    return new Uint8Array(await new Response(body).arrayBuffer());
  };

  // ───────── Relais iOS pendant l'attente imposée par le serveur web ─────────
  const IOS = { clientName: 'IOS', clientVersion: '20.10.4', deviceMake: 'Apple', deviceModel: 'iPhone16,2', osName: 'iPhone', osVersion: '18.3.2.22D82' };
  const IOS_NAME = 5;
  const realFetch = window.fetch;
  const origJson = Response.prototype.json;
  const relay = { vid: null, webId: null, webBase: null, url: null, cfg: null, pending: null, until: 0, broken: false };

  const idOf = (u) => { try { return new URL(u, location.href).searchParams.get('id'); } catch (_) { return null; } };

  function prepareRelay(vid, webBase) {
    if (relay.vid === vid && relay.webId === idOf(webBase)) return;
    Object.assign(relay, { vid, webId: idOf(webBase), webBase, url: null, cfg: null, until: 0, broken: false });
    relay.pending = (async () => {
      try {
        const cfg = window.ytcfg;
        if (!cfg || !cfg.get) return;
        const ctx = JSON.parse(JSON.stringify(cfg.get('INNERTUBE_CONTEXT')));
        Object.assign(ctx.client, IOS);
        const r = await realFetch('/youtubei/v1/player?prettyPrint=false', {
          method: 'POST', credentials: 'include', headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ context: ctx, videoId: vid, contentCheckOk: true, racyCheckOk: true,
            playbackContext: { contentPlaybackContext: { html5Preference: 'HTML5_PREF_WANTS', signatureTimestamp: cfg.get('STS') } } }),
        });
        const j = await origJson.call(r);
        const url = j.streamingData && j.streamingData.serverAbrStreamingUrl;
        const ucfg = j.playerConfig && j.playerConfig.mediaCommonConfig && j.playerConfig.mediaCommonConfig.mediaUstreamerRequestConfig
          && j.playerConfig.mediaCommonConfig.mediaUstreamerRequestConfig.videoPlaybackUstreamerConfig;
        if (relay.vid === vid && url && ucfg) { relay.url = url; relay.cfg = ucfg; }
      } catch (_) { /* pas de relais : le lecteur attendra comme d'habitude */ }
    })();
  }

  // Corps de requête du lecteur web, adapté au serveur iOS : sa configuration, son identité, sans les jetons du web.
  const iosBody = (body) => {
    const out = [];
    for (const x of fields(body)) {
      if (x.f === 5 && x.t === 2) { out.push(field(5, b64(relay.cfg))); continue; }
      if (x.f === 19 && x.t === 2) {
        const ctx = [];
        for (const y of fields(x.d)) {
          if (y.f === 1 && y.t === 2) {
            const ci = fields(y.d).map((z) => z.f === 16 ? field(16, IOS_NAME) : z.f === 17 ? field(17, IOS.clientVersion)
              : z.f === 18 ? field(18, IOS.osName) : z.f === 19 ? field(19, IOS.osVersion) : z.raw);
            ctx.push(field(1, cat(ci)));
          } else if (!(y.f === 5 && y.t === 2)) ctx.push(y.raw);
        }
        out.push(field(19, cat(ctx)));
        continue;
      }
      out.push(x.raw);
    }
    return cat(out);
  };

  const relayFetch = async (url, input, init) => {
    const asked = new URL(url, location.href);
    const base = new URL(relay.webBase);
    const src = init && init.body != null ? init.body : await input.clone().arrayBuffer();
    const body = iosBody(await bytes(src));
    const headers = (init && init.headers) || (input && input.headers) || undefined;
    let r, list;
    for (let tries = 0; ; tries++) {
      const target = new URL(relay.url);
      for (const [k, v] of asked.searchParams) if (!base.searchParams.has(k)) target.searchParams.set(k, v);
      r = await realFetch(target.toString(), { method: 'POST', body, credentials: 'include', mode: 'cors', headers });
      if (!r.ok) throw new Error('HTTP ' + r.status);
      ({ list } = parts(new Uint8Array(await r.arrayBuffer())));
      if (list.some((x) => x.t === 44)) throw new Error('SABR');
      // Redirection vers un autre serveur iOS : suivie ici, une fois ; le lecteur web ne doit jamais la voir.
      const redirect = list.find((x) => x.t === 43);
      if (!redirect) break;
      const to = fields(redirect.p).find((f) => f.f === 1 && f.t === 2);
      if (!to || tries > 0) throw new Error('redirection');
      relay.url = new TextDecoder().decode(to.d);
    }
    // Les jetons et l'état de protection propres à iOS ne doivent pas se mêler à ceux du web.
    const kept = list.filter((x) => x.t !== 57 && x.t !== 58).map((x) => (x.t === 35 ? { t: 35, p: without(x.p, [7]) } : x));
    const out = new Response(join(kept), { status: 200, headers: r.headers });
    Object.defineProperty(out, 'url', { value: url });
    return out;
  };

  // Lit le début d'une réponse web sans retarder la vidéo : s'arrête dès qu'un morceau de vidéo apparaît.
  const peekControl = async (res) => {
    if (!res.body) return null;
    const rd = res.clone().body.getReader();
    let buf = new Uint8Array(0);
    try {
      for (;;) {
        const { value, done } = await rd.read();
        if (done) return buf;
        buf = cat([buf, value]);
        if (parts(buf).media || buf.length > 65536) { rd.cancel().catch(() => {}); return null; }
      }
    } catch (_) { return null; }
  };

  window.fetch = async function (input, init) {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : (input && input.url) || '';
    const method = ((init && init.method) || (input && input.method) || 'GET').toUpperCase();
    if (method !== 'POST' || url.indexOf('/videoplayback') === -1) return realFetch.apply(this, arguments);
    const reqId = idOf(url);
    let sameVideo = reqId !== null && reqId === relay.webId;

    if (sameVideo && relay.url && !relay.broken && Date.now() < relay.until) {
      try { return await relayFetch(url, input, init); } catch (_) { relay.broken = true; }
    }

    const res = await realFetch.apply(this, arguments);
    if (!reqId || !res.ok || (sameVideo && relay.broken)) return res;
    const head = await peekControl(res);
    if (!head) return res;
    const { list, rest } = parts(head);
    if (rest) return res;
    const gate = list.some((x) => x.t === 57 && x.p[0] === 8 && x.p[1] === 5);
    if (!gate) return res;
    // Attente imposée sans pub annoncée dans la réponse du lecteur : le relais est préparé maintenant.
    if (!sameVideo) {
      const mp = document.querySelector('#movie_player');
      const pr = mp && mp.getPlayerResponse && mp.getPlayerResponse();
      const abr = pr && pr.streamingData && pr.streamingData.serverAbrStreamingUrl;
      if (!abr || !pr.videoDetails || idOf(abr) !== reqId) return res;
      prepareRelay(pr.videoDetails.videoId, abr);
      sameVideo = true;
    }
    if (!relay.url && relay.pending) await Promise.race([relay.pending, new Promise((r) => setTimeout(r, 2000))]);
    if (!relay.url) return res;
    let wait = 0;
    const edited = list.map((x) => {
      if (x.t !== 35) return x;
      const w = fields(x.p).find((f) => f.f === 4 && f.t === 0);
      if (!w || !w.v) return x;
      wait = w.v;
      return { t: 35, p: without(x.p, [4]) };
    });
    if (!wait) return res;
    relay.until = Date.now() + wait;
    const out = new Response(join(edited), { status: res.status, headers: res.headers });
    Object.defineProperty(out, 'url', { value: res.url });
    return out;
  };

  // ───────── Branchements sur les réponses du lecteur ─────────
  // Réponses lues avec JSON.parse (navigation interne, requêtes XHR).
  const parse = JSON.parse;
  JSON.parse = function (text, reviver) {
    const r = parse.call(this, text, reviver);
    return typeof text === 'string' && text.length > 200 && AD_TEXT.test(text) ? clean(r) : r;
  };

  // Réponses lues avec fetch(...).json() (lecteur, /youtubei/v1/player, /next et Shorts).
  Response.prototype.json = function () {
    return origJson.call(this).then((r) => (/\/youtubei\/v1\/(player|next|reel)/.test(this.url || '') ? clean(r) : r));
  };

  // Réponse intégrée à la page au premier chargement (ytInitialPlayerResponse).
  try {
    let value;
    Object.defineProperty(window, 'ytInitialPlayerResponse', {
      configurable: true,
      get: () => value,
      set: (v) => { value = clean(v); },
    });
  } catch (_) { /* déjà défini : le filet de sécurité prend le relais */ }

  // ───────── Filet de sécurité ─────────
  const SKIP = '.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-ad-skip-button-modern, .ytp-ad-skip-button-slot button';
  let muted = false;
  let shortPos = NaN, shortDir = 1, shortSkipAt = 0, shortMuted = false;
  // Shorts : un Short publicitaire est passé aussitôt, dans le sens où l'on défile, son coupé le temps du passage.
  const skipShortAd = () => {
    const inner = document.querySelector('#shorts-inner-container');
    if (!inner) return;
    const reel = inner.querySelector('ytd-reel-video-renderer');
    const host = reel && reel.closest('#shorts-inner-container > div');
    const pos = host ? parseInt(host.id, 10) : NaN;
    if (isNaN(pos)) return;
    // Sens du défilement retenu dès que le Short change : l'étiquette de pub n'arrive qu'un instant après.
    if (pos !== shortPos) { if (!isNaN(shortPos)) shortDir = pos > shortPos ? 1 : -1; shortPos = pos; }
    const sv = reel.querySelector('video') || document.querySelector('ytd-shorts video');
    if (host.querySelector('#ads-overlay ytd-ad-slot-renderer, reels-ad-metadata-view-model')) {
      if (sv && !sv.muted) { sv.muted = true; shortMuted = true; }
      if (Date.now() - shortSkipAt < 800) return;
      shortSkipAt = Date.now();
      const btn = (sel) => { const b = document.querySelector(sel); return b && !b.disabled ? b : null; };
      const up = btn('#navigation-button-up button'), down = btn('#navigation-button-down button');
      const go = shortDir < 0 ? (up || down) : (down || up);
      if (go) { go.click(); if (!counted.has('short' + pos)) { counted.add('short' + pos); tell('pub'); } }
      return;
    }
    if (shortMuted) { if (sv) sv.muted = false; shortMuted = false; }
  };
  const watch = () => {
    skipShortAd();
    const player = document.querySelector('#movie_player, .html5-video-player');
    const video = player && player.querySelector('video');
    if (!video) return;
    if (player.classList.contains('ad-showing') || player.classList.contains('ad-interrupting')) {
      if (!video.muted) { video.muted = true; muted = true; tell('pub'); }
      if (isFinite(video.duration) && video.duration > 0 && video.currentTime < video.duration - 0.1) {
        try { video.currentTime = video.duration; } catch (_) { /* rien */ }
      }
      const skip = document.querySelector(SKIP);
      if (skip) skip.click();
    } else if (muted) {
      video.muted = false;
      muted = false;
    }
    // Message anti-bloqueur affiché malgré tout : fermé, et la vidéo reprend.
    const enforcement = document.querySelector('ytd-enforcement-message-view-model');
    if (enforcement) {
      const dialog = enforcement.closest('tp-yt-paper-dialog');
      (dialog || enforcement).remove();
      document.querySelectorAll('tp-yt-iron-overlay-backdrop').forEach((b) => b.remove());
      if (video.paused) video.play().catch(() => {});
    }
  };
  setInterval(watch, 250);
})();
