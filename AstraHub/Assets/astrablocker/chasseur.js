// AstraBlocker — détecteur de pubs (monde isolé de l'extension, chaque cadre).
// Les régies agressives changent de nom de domaine sans arrêt : aucune liste ne les suit. Ici, une pub est reconnue
// à sa forme et à son comportement, où qu'elle vienne :
// - cadre d'un autre site aux dimensions d'un emplacement publicitaire standard (300×250, 728×90, 160×600…) ;
// - image cliquable de ces dimensions qui mène vers un autre site ;
// - bloc de vignettes inséré par le script d'un autre site, dont les liens passent par un traceur de clics ;
// - tout ce qui vient d'une régie déjà apprise, et les éléments bloqués à la main (« Bloquer un élément »).
// Chaque régie prise sur le fait est apprise (service de fond) : ses scripts ne se chargent plus.
// Les vidéos intégrées, cartes, captchas, paiements et réseaux sociaux ne sont jamais touchés. Rien ne sort du navigateur.
(() => {
  'use strict';
  if (window.__astraChasseur) return;
  window.__astraChasseur = true;
  if (/(^|\.)youtube\.com$/.test(location.hostname)) return; // YouTube : géré par page.js

  const siteOf = (host) => {
    host = String(host || '').toLowerCase().replace(/\.$/, '');
    if (!host || /^[\d.]+$/.test(host) || host.includes(':')) return host;
    const p = host.split('.');
    if (p.length <= 2) return host;
    const n = p[p.length - 2].length <= 3 && p[p.length - 1].length <= 2 ? 3 : 2;
    return p.slice(-n).join('.');
  };
  const urlOf = (u) => { try { return new URL(String(u), location.href); } catch (_) { return null; } };
  const hostOf = (u) => { if (!u) return ''; const x = urlOf(u); return x && /^https?:$/.test(x.protocol) ? x.hostname.toLowerCase() : ''; }; // adresse vide : aucune (pas la page)
  const myHost = (() => { try { return new URL(self.origin).hostname; } catch (_) { return location.hostname; } })();
  const mySite = siteOf(myHost);
  const top = window.top === window;
  const topSite = (() => {
    if (top) return mySite;
    try { const o = location.ancestorOrigins; return o.length ? siteOf(new URL(o[o.length - 1]).hostname) : ''; } catch (_) { return ''; }
  })();
  const tell = (k) => { try { document.dispatchEvent(new CustomEvent('astrablocker', { detail: k })); } catch (_) { /* rien */ } };

  // Contenus intégrés légitimes : jamais traités comme des pubs.
  const CONTENT = new Set(['youtube.com', 'youtube-nocookie.com', 'ytimg.com', 'vimeo.com', 'dailymotion.com', 'twitch.tv',
    'spotify.com', 'soundcloud.com', 'deezer.com', 'google.com', 'gstatic.com', 'googleapis.com', 'recaptcha.net', 'hcaptcha.com',
    'cloudflare.com', 'stripe.com', 'stripe.network', 'paypal.com', 'paypalobjects.com', 'disqus.com', 'twitter.com', 'x.com',
    'twimg.com', 'facebook.com', 'facebook.net', 'instagram.com', 'tiktok.com', 'reddit.com', 'redditmedia.com', 'streamable.com',
    'openstreetmap.org', 'mapbox.com', 'apple.com', 'microsoft.com', 'live.com', 'office.com', 'github.com', 'codepen.io',
    'jsfiddle.net', 'discord.com', 'steampowered.com', 'archive.org', 'wikipedia.org', 'gfycat.com', 'imgur.com', 'giphy.com']);
  const isContent = (host) => { const s = siteOf(host); return CONTENT.has(s) || /^google\.[a-z.]+$/.test(s); };
  // Fenêtres flottantes légitimes : discussion avec le support, consentement aux cookies, lecteurs vidéo.
  const WIDGET = new Set(['intercom.io', 'intercomcdn.com', 'crisp.chat', 'tawk.to', 'zendesk.com', 'zdassets.com', 'zopim.com',
    'drift.com', 'driftt.com', 'hubspot.com', 'hs-scripts.com', 'hsforms.net', 'hscollectedforms.net', 'livechatinc.com',
    'livechat.com', 'olark.com', 'freshchat.com', 'freshworks.com', 'tidio.co', 'tidiochat.com', 'smartsupp.com', 'userlike.com',
    'chatra.io', 'gorgias.chat', 'gorgias.io', 'helpscout.net', 'onetrust.com', 'cookielaw.org', 'cookiebot.com', 'didomi.io',
    'privacy-center.org', 'quantcast.com', 'consensu.org', 'trustarc.com', 'usercentrics.eu', 'axeptio.eu', 'iubenda.com',
    'termly.io', 'osano.com', 'sirdata.com', 'sp-prod.net', 'privacymanager.io', 'cookieyes.com', 'trustpilot.com',
    'jwplayer.com', 'jwpcdn.com', 'jwplatform.com', 'brightcove.net', 'brightcove.com', 'kaltura.com', 'wistia.com', 'wistia.net',
    'vidyard.com', 'dmcdn.net', 'rumble.com', 'ok.ru', 'vk.com', 'zoom.us', 'calendly.com', 'typeform.com']);
  const safe = (host) => !host || isContent(host) || WIDGET.has(siteOf(host));
  // Domaines qui servent aussi la mise en page du site (feuilles de style d'origine, polices) : le site lui-même,
  // sous un autre nom (CDN maison). Jamais appris ni traités comme une régie.
  let partnerSet = null, partnerAt = 0;
  const partner = (host) => {
    if (!top || !host) return false;
    const s = siteOf(host);
    if (s === mySite) return true;
    if (!partnerSet || performance.now() - partnerAt > 2000) {
      partnerSet = new Set();
      partnerAt = performance.now();
      const add = (u) => { const h = hostOf(u); if (h) partnerSet.add(siteOf(h)); };
      for (const l of document.querySelectorAll('link[rel~="stylesheet"][href]:not([data-astra-by])')) add(l.href);
      for (const e of performance.getEntriesByType('resource')) if (e.initiatorType === 'css' && /\.(woff2?|ttf|otf|eot)(\?|#|$)/i.test(e.name)) add(e.name);
    }
    return partnerSet.has(s);
  };

  // Formats publicitaires standard (IAB), à 4 pixels près.
  const SIZES = [[300, 250], [336, 280], [728, 90], [970, 90], [970, 250], [160, 600], [120, 600], [300, 600], [320, 50],
    [320, 100], [468, 60], [234, 60], [250, 250], [200, 200], [180, 150], [125, 125], [300, 100], [300, 50], [970, 66],
    [300, 1050], [240, 400], [250, 360], [580, 400], [930, 180], [980, 120], [750, 200], [750, 100], [728, 250], [320, 480]];
  const adSize = (w, h) => SIZES.some(([a, b]) => Math.abs(w - a) <= 4 && Math.abs(h - b) <= 4);

  // Lien de traceur : jeton aléatoire long (majuscules, minuscules et chiffres mêlés) dans l'adresse.
  const trackerish = (u) => {
    const x = urlOf(u);
    if (!x) return false;
    for (const m of (x.pathname + x.search).matchAll(/[A-Za-z0-9_\-+=%.]{28,}/g)) {
      const s = m[0];
      if (/[A-Z]/.test(s) && /[a-z]/.test(s) && /\d/.test(s)) return true;
    }
    return false;
  };

  // Régies apprises (pour ce site et partout), éléments bloqués à la main.
  let known = new Set();
  const knownAd = (h) => {
    for (let x = h; x;) {
      if (known.has(x)) return true;
      const i = x.indexOf('.');
      if (i < 0) break;
      x = x.slice(i + 1);
    }
    return false;
  };
  const HIDE = '[data-astra-cache]';
  let style = null;
  const load = async () => {
    try {
      const { appris = {}, caches = {} } = await chrome.storage.local.get(['appris', 'caches']);
      known = new Set(Object.entries(appris).filter(([, v]) => v.f || v.s.length >= 2 || v.s.includes(topSite)).map(([h]) => h));
      settled = new WeakSet(); // nouvelles régies connues : tous les liens sont rejugés
      if (top) {
        const sel = (caches[topSite] || []).filter((s) => { try { document.createDocumentFragment().querySelector(s); return true; } catch (_) { return false; } });
        if (!style) { style = document.createElement('style'); (document.head || document.documentElement).appendChild(style); }
        style.textContent = [HIDE, ...sel].join(',\n') + ' { display: none !important; }';
      }
      later();
    } catch (_) { /* extension rechargée */ }
  };
  load();
  try { chrome.storage.onChanged.addListener((c, area) => { if (area === 'local' && (c.appris || c.caches)) load(); }); } catch (_) { /* rien */ }

  const learn = (host) => {
    if (!host || siteOf(host) === topSite || siteOf(host) === mySite || safe(host) || partner(host)) return;
    tell('appris:' + host);
  };

  // ───────── Masquage ─────────
  const hidden = new WeakSet();
  const hide = (el) => {
    if (hidden.has(el)) return;
    hidden.add(el);
    el.style.setProperty('display', 'none', 'important');
    el.setAttribute('data-astra-cache', ''); // tient même si la régie réécrit le style de l'élément
    tell('pub');
    // Enveloppe restée vide (« Publicité », marge…) : repliée aussi.
    let p = el.parentElement;
    for (let i = 0; i < 3 && p && p !== document.body && p !== document.documentElement; i++, p = p.parentElement) {
      const visible = [...p.children].some((c) => !hidden.has(c) && c.offsetParent !== null && c.tagName !== 'SCRIPT' && c.tagName !== 'STYLE');
      if (visible || (p.innerText || '').trim().length > 24) break;
      hidden.add(p);
      p.style.setProperty('display', 'none', 'important');
    }
  };
  const by = (el) => { const t = el.closest && el.closest('[data-astra-by]'); return t ? t.getAttribute('data-astra-by') : ''; };
  const imageIn = (a) => {
    if (a.querySelector('img,picture,svg,video,canvas')) return true;
    for (const e of [a, ...a.querySelectorAll('div,span')].slice(0, 12)) if (getComputedStyle(e).backgroundImage !== 'none') return true;
    return false;
  };

  // Cartes flottantes : petit bloc fixé à l'écran, à la taille d'une notification ou d'une bulle.
  const card = (r) => r.width >= 120 && r.width <= 520 && r.height >= 40 && r.height <= 320;
  const fixedUp = (el) => {
    for (let e = el, i = 0; e && e !== document.body && i < 8; e = e.parentElement, i++) if (getComputedStyle(e).position === 'fixed') return true;
    return false;
  };
  const partsOf = (el) => {
    const out = [el];
    const add = (root) => { for (const e of root.querySelectorAll('*')) { if (out.length >= 80) return; out.push(e); } };
    add(el);
    let sr = null;
    try { sr = el.shadowRoot || (chrome.dom && chrome.dom.openOrClosedShadowRoot ? chrome.dom.openOrClosedShadowRoot(el) : null); } catch (_) { /* rien */ }
    if (sr) add(sr);
    return out;
  };
  const fixedCard = (e) => getComputedStyle(e).position === 'fixed' && card(e.getBoundingClientRect());
  const pictured = (e) => /^(img|picture|svg|canvas)$/i.test(e.tagName) || getComputedStyle(e).backgroundImage !== 'none';
  const tries = new WeakMap(); // cartes candidates : regardées pendant une vingtaine de secondes, le temps qu'elles s'affichent

  // Fausse notification dans un cadre sans adresse, écrit par le code du site (régie qui se fond dans le site) :
  // cadre fixé à l'écran tout au-dessus du reste (z-index énorme), à la taille d'une notification, avec un lien ou
  // une image d'un autre site, sans champ à remplir. Discussions, cookies, captchas et lecteurs exclus par leur nom.
  const WNAME = /chat|intercom|zendesk|tawk|crisp|drift|hubspot|livechat|tidio|freshchat|freshworks|olark|smartsupp|gorgias|helpscout|cookie|consent|cmp|gdpr|privacy|didomi|onetrust|captcha|support|messenger|launcher|webwidget|player|video/i;
  const named = (e) => [e.id, typeof e.className === 'string' ? e.className : '', e.getAttribute('title') || '', e.getAttribute('name') || '', e.getAttribute('aria-label') || ''].join(' ');
  let blankWait = false;
  const blankShape = (f) => {
    const src = (f.getAttribute('src') || '').trim();
    if (src && !/^(about:blank|javascript:)/i.test(src)) return false;
    let fixed = false, z = 0;
    for (let e = f, i = 0; e && e !== document.body && e !== document.documentElement && i < 6; e = e.parentElement, i++) {
      if (WNAME.test(named(e))) return false;
      const cs = getComputedStyle(e);
      z = Math.max(z, parseInt(cs.zIndex, 10) || 0);
      if (cs.position === 'fixed') fixed = true;
    }
    if (!fixed || z < 100000) return false;
    const r = f.getBoundingClientRect();
    return r.width >= 120 && r.width <= 520 && r.height >= 40 && r.height <= 480;
  };
  const awayUrl = (u) => { const h = hostOf(u); return !!h && siteOf(h) !== mySite; };
  // Verdict : 'pub', 'non', ou 'attendre' tant que la régie n'a pas encore écrit le contenu du cadre.
  const blankVerdict = (f) => {
    if (!blankShape(f)) return 'non';
    let d = null;
    try { d = f.contentDocument; } catch (_) { /* cadre fermé */ }
    if (!d || !d.body) return 'pub'; // contenu illisible : la forme suffit
    if (d.querySelector('input,textarea,select,form,video')) return 'non';
    if ([...d.querySelectorAll('a[href],img[src]')].some((x) => awayUrl(x.href || x.src))) return 'pub';
    const els = [...d.body.querySelectorAll('*')].slice(0, 40);
    if (els.some((e) => { const m = /url\(["']?([^"')]+)/.exec(getComputedStyle(e).backgroundImage); return !!m && awayUrl(m[1]); })) return 'pub';
    const n = (tries.get(f) || 0) + 1;
    tries.set(f, n);
    const written = els.some((e) => !/^(SCRIPT|STYLE|LINK|META)$/.test(e.tagName)) || (d.body.innerText || '').trim();
    if (written || n > 20) return 'non';
    blankWait = true;
    return 'attendre';
  };
  // Cadre suspect tenu invisible dès son insertion, le temps du verdict : la fausse notification ne s'affiche
  // jamais, et un cadre légitime réapparaît aussitôt jugé.
  const veiled = new WeakMap();
  const veil = (f) => {
    if (veiled.has(f) || hidden.has(f)) return;
    veiled.set(f, [f.style.getPropertyValue('visibility'), f.style.getPropertyPriority('visibility')]);
    f.style.setProperty('visibility', 'hidden', 'important');
  };
  const unveil = (f) => {
    const v = veiled.get(f);
    if (!v) return;
    veiled.delete(f);
    if (v[0]) f.style.setProperty('visibility', v[0], v[1]); else f.style.removeProperty('visibility');
  };
  const quick = (records) => {
    if (!top) return;
    for (const m of records) {
      for (const n of m.addedNodes) {
        if (n.nodeType !== 1) continue;
        const frames = n.tagName === 'IFRAME' ? [n] : n.querySelector('iframe') ? n.querySelectorAll('iframe') : [];
        for (const f of frames) if (!hidden.has(f) && !by(f) && blankShape(f)) veil(f);
      }
    }
  };
  // Calque vide posé au même endroit (piège à clics) : retiré avec.
  const twins = (f) => {
    const r = f.getBoundingClientRect();
    for (const e of [...document.documentElement.children, ...(document.body ? document.body.children : [])]) {
      if (e === f || hidden.has(e) || e.children.length || (e.textContent || '').trim() || getComputedStyle(e).position !== 'fixed') continue;
      const q = e.getBoundingClientRect();
      if (Math.abs(q.left - r.left) <= 4 && Math.abs(q.top - r.top) <= 4 && Math.abs(q.width - r.width) <= 4) {
        hidden.add(e);
        e.style.setProperty('display', 'none', 'important');
        e.setAttribute('data-astra-cache', '');
      }
    }
  };

  // Liens déjà jugés (même site, contenu intégré, lien sans image, image chargée hors format) : plus regardés,
  // jusqu'à ce qu'une nouvelle régie soit apprise. Les très grosses pages restent fluides.
  let settled = new WeakSet();
  const tries3 = new WeakMap();
  // Un cadre : 'pub', 'non' ou 'attendre'.
  const judgeFrame = (f) => {
    const host = hostOf(f.src);
    if (host && (siteOf(host) === mySite || safe(host))) return 'non';
    const author = by(f);
    // Cadre sans adresse (about:blank, srcdoc) : seulement s'il a été inséré par le script d'un autre site,
    // ou s'il a tout d'une fausse notification (régie cachée dans le code du site lui-même).
    if (!host && (!author || isContent(author))) {
      if (author || !top) return 'non';
      const v = blankVerdict(f);
      if (v === 'pub') twins(f);
      return v;
    }
    if ((host && knownAd(host)) || (author && knownAd(author))) return 'pub';
    const r = f.getBoundingClientRect();
    if (!r.width || !r.height) return 'non';
    // Hors format standard : seulement un petit cadre fixé à l'écran (fausse notification, bulle flottante).
    if (!adSize(r.width, r.height) && !(card(r) && fixedUp(f) && (host ? !safe(host) && !partner(host) : !safe(author) && !partner(author)))) return 'non';
    learn(host);
    learn(author);
    return 'pub';
  };
  const scan = () => {
    if (!document.documentElement) return;
    blankWait = false;
    const t0 = performance.now();
    let more = false;
    const over = () => { if (performance.now() - t0 > 12) more = true; return more; };
    // 1. Cadres aux formats publicitaires, ou venant d'une régie connue.
    for (const f of document.querySelectorAll('iframe,frame')) {
      if (hidden.has(f)) continue;
      const v = judgeFrame(f);
      if (v === 'pub') hide(f);
      else if (v === 'non') unveil(f);
    }
    // 2. Images cliquables aux formats publicitaires vers un autre site, liens vers une régie connue.
    for (const a of document.querySelectorAll('a[href]')) {
      if (hidden.has(a) || settled.has(a)) continue;
      if (over()) break;
      const host = hostOf(a.href);
      if (!host || siteOf(host) === mySite || isContent(host)) { settled.add(a); continue; }
      if (knownAd(host)) { hide(a); continue; }
      const img = a.querySelector('img');
      if (!img) { settled.add(a); continue; }
      const r = img.getBoundingClientRect();
      if (r.width && adSize(r.width, r.height)) { hide(a); learn(by(a)); } else if (img.complete && r.width) settled.add(a);
    }
    // 3. Blocs insérés par le script d'un autre site, dont les vignettes passent par un traceur de clics.
    for (const box of document.querySelectorAll('[data-astra-by]')) {
      if (hidden.has(box)) continue;
      const author = box.getAttribute('data-astra-by');
      if (!author || safe(author) || partner(author)) continue;
      if (knownAd(author)) { hide(box); continue; }
      const n3 = (tries3.get(box) || 0) + 1;
      if (n3 > 20 || over()) continue;
      tries3.set(box, n3);
      const links = [...box.querySelectorAll('a[href]')].filter((a) => {
        const h = hostOf(a.href);
        return h && siteOf(h) !== mySite && !isContent(h) && imageIn(a)
          && (siteOf(h) === siteOf(author) || knownAd(h) || trackerish(a.href));
      });
      if (!links.length) continue;
      hide(box);
      learn(author);
    }
    // 4. Cadre d'un autre site rempli de vignettes qui passent par un traceur de clics (bloc « sponsorisé ») :
    //    vidé ici, et sa régie apprise pour ce site.
    if (!top && !frameDone && topSite && mySite !== topSite && !isContent(myHost) && document.body) {
      const tiles = [...document.querySelectorAll('a[href]')].filter((a) => {
        const h = hostOf(a.href);
        return h && siteOf(h) !== topSite && trackerish(a.href) && imageIn(a);
      });
      if (tiles.length >= 2) {
        frameDone = true;
        document.documentElement.style.setProperty('visibility', 'hidden', 'important');
        tell('pub');
        tell('appris:' + myHost);
      }
    }
    // 5. Carte flottante posée par le script d'un autre site (fausse notification « Get a Free VPN », bulle « Skip Ad ») :
    //    petite, fixée à l'écran, avec une image, sans champ à remplir ni vidéo. Discussions, cookies et lecteurs exclus.
    if (top) {
      let waiting = false;
      for (const el of document.querySelectorAll('[data-astra-by]')) {
        if (hidden.has(el) || /^(IFRAME|A|LINK)$/.test(el.tagName)) continue;
        const author = el.getAttribute('data-astra-by');
        if (safe(author) || partner(author)) continue;
        const n = (tries.get(el) || 0) + 1;
        if (n > 20 || over()) continue;
        tries.set(el, n);
        const parts = partsOf(el);
        if (!parts.some(fixedCard)) { waiting = true; continue; }
        if (parts.some((e) => /^(INPUT|TEXTAREA|SELECT|VIDEO)$/.test(e.tagName) || (e.tagName === 'IFRAME' && hostOf(e.src) && safe(hostOf(e.src))))) { tries.set(el, 99); continue; }
        if (!parts.some(pictured)) { waiting = true; continue; }
        hide(el);
        learn(author);
      }
      if (waiting || blankWait) setTimeout(later, 1000);
    }
    if (more) setTimeout(later, 100); // temps de passage dépassé : la suite au prochain tour
  };
  let frameDone = false;

  let queued = false;
  const later = () => {
    if (queued) return;
    queued = true;
    setTimeout(() => { queued = false; try { scan(); } catch (_) { /* jamais bloquant */ } }, 300);
  };
  // Surveillance dès le début du chargement : les cadres suspects sont voilés avant même d'être affichés.
  let started = false, watching = false;
  const mo = new MutationObserver((records) => {
    try { quick(records); } catch (_) { /* jamais bloquant */ }
    if (started) later();
  });
  const watch = () => {
    if (watching || !document.documentElement) return;
    watching = true;
    mo.observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['src', 'width', 'height', 'data-astra-by'] });
  };
  watch();
  const start = () => {
    started = true;
    watch();
    later();
    // Les cadres prennent leur taille un peu après leur insertion.
    let n = 0;
    const t = setInterval(() => { later(); if (++n >= 15) clearInterval(t); }, 1000);
  };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, { once: true });
  else start();
})();
