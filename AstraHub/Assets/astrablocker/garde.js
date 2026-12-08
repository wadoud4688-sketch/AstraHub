// AstraBlocker — anti pop-up (dans la page, chaque cadre).
// Une fenêtre ou un onglet ne s'ouvre que si l'on a vraiment cliqué sur ce qui le demande : rien au clic sur une
// zone vide, sur un calque invisible posé sur la page, ni à la place du lien cliqué ; une seule fenêtre par clic.
// Sont aussi stoppés : les pop-unders (fenêtre glissée derrière), la redirection de l'onglet juste après un pop-up,
// les demandes de notifications sans clic et les rafales de boîtes d'alerte. Rien n'est envoyé nulle part.
(() => {
  'use strict';
  if (window.__astraGarde) return;
  try { Object.defineProperty(window, '__astraGarde', { value: true }); } catch (_) { return; }

  const tell = (k) => { try { document.dispatchEvent(new CustomEvent('astrablocker', { detail: k })); } catch (_) { /* rien */ } };
  const now = () => performance.now();
  const native = (fn, name) => {
    try { Object.defineProperty(fn, 'toString', { value: () => `function ${name}() { [native code] }` }); } catch (_) { /* rien */ }
    return fn;
  };

  // Site approximatif : deux derniers niveaux du nom (trois pour co.uk, com.au…).
  const siteOf = (host) => {
    host = String(host || '').toLowerCase().replace(/\.$/, '');
    if (!host || /^[\d.]+$/.test(host) || host.includes(':')) return host;
    const p = host.split('.');
    if (p.length <= 2) return host;
    const n = p[p.length - 2].length <= 3 && p[p.length - 1].length <= 2 ? 3 : 2;
    return p.slice(-n).join('.');
  };
  const urlOf = (u) => { try { return new URL(String(u), location.href); } catch (_) { return null; } };
  const webSite = (u) => {
    let x = urlOf(u);
    if (x && x.protocol === 'blob:') x = urlOf(x.pathname);
    return x && /^https?:$/.test(x.protocol) ? siteOf(x.hostname) : '';
  };
  // Connexions et partages courants, ouverts par des boutons gérés au niveau de la page.
  const TRUSTED = new Set(['google.com', 'youtube.com', 'facebook.com', 'instagram.com', 'twitter.com', 'x.com', 'linkedin.com',
    'pinterest.com', 'reddit.com', 'whatsapp.com', 'telegram.org', 't.me', 'apple.com', 'microsoft.com', 'microsoftonline.com',
    'live.com', 'discord.com', 'github.com', 'paypal.com', 'steampowered.com', 'steamcommunity.com', 'twitch.tv', 'tiktok.com',
    'spotify.com', 'epicgames.com', 'battle.net', 'amazon.com', 'amazon.fr']);
  const trusted = (site) => TRUSTED.has(site) || /^google\.[a-z.]+$/.test(site);
  const myHost = (() => { try { return new URL(self.origin).hostname; } catch (_) { return location.hostname; } })();
  const mySite = siteOf(myHost);
  // Cadre d'un autre site (pub ou widget intégré) : règles plus strictes.
  const thirdParty = (() => {
    if (window.top === window) return false;
    try { const o = location.ancestorOrigins; return !o.length || siteOf(new URL(o[o.length - 1]).hostname) !== mySite; } catch (_) { return true; }
  })();

  // ───────── Le dernier geste réel de l'utilisateur ─────────
  const INTERACTIVE = 'a[href],button,input,select,textarea,label,summary,option,[role="button"],[role="link"],[role="menuitem"],'
    + '[role="tab"],[role="option"],[role="checkbox"],[role="switch"],[onclick],[contenteditable=""],[contenteditable="true"]';
  const firstElement = (path) => path.find((n) => n instanceof Element) || null;
  const interactiveIn = (path) => {
    for (const n of path) {
      if (!(n instanceof Element)) continue;
      if (n === document.body || n === document.documentElement) break;
      if (n.matches(INTERACTIVE)) return n;
    }
    return null;
  };
  // Calque posé sur la page : grand, positionné par-dessus, sans contenu visible.
  const overlay = (el) => {
    for (let n = el, i = 0; n && i < 4 && n !== document.body; n = n.parentElement, i++) {
      const r = n.getBoundingClientRect();
      if (r.width * r.height < innerWidth * innerHeight * 0.45) continue;
      const cs = getComputedStyle(n);
      if (cs.position !== 'fixed' && cs.position !== 'absolute') continue;
      const empty = (n.innerText || '').trim().length < 3 && !n.querySelector('img,video,canvas,svg,picture,iframe');
      if (empty || parseFloat(cs.opacity) < 0.1) return n;
    }
    return null;
  };

  let act = null;
  const gesture = (e) => {
    if (!e.isTrusted) return;
    if (e.type === 'keydown' && e.key !== 'Enter' && e.key !== ' ') return;
    const path = e.composedPath ? e.composedPath() : [e.target];
    const el = firstElement(path);
    if (act && act.el === el && now() - act.t < 800) { act.t = now(); return; }
    act = { t: now(), el, hit: interactiveIn(path), cover: el ? overlay(el) : null, opens: 0 };
  };
  for (const type of ['pointerdown', 'mousedown', 'mouseup', 'click', 'auxclick', 'touchend', 'keydown']) window.addEventListener(type, gesture, true);

  // Écouteurs de clic posés sur toute la page (les scripts de pop-under s'y accrochent) : on sait quand l'un d'eux s'exécute.
  let inGlobal = 0;
  const MOUSE = /^(click|auxclick|mousedown|mouseup|pointerdown|pointerup|touchstart|touchend)$/;
  const isGlobal = (o) => o === window || o === document || o === document.documentElement || o === document.body;
  const wrappers = new WeakMap();
  const wrap = (fn) => {
    if (!fn || (typeof fn !== 'function' && typeof fn.handleEvent !== 'function')) return fn;
    let w = wrappers.get(fn);
    if (!w) {
      w = function (e) {
        inGlobal++;
        try { return typeof fn === 'function' ? fn.call(this, e) : fn.handleEvent(e); } finally { inGlobal--; }
      };
      wrappers.set(fn, w);
    }
    return w;
  };
  const realAdd = EventTarget.prototype.addEventListener, realRemove = EventTarget.prototype.removeEventListener;
  EventTarget.prototype.addEventListener = native(function addEventListener(type, fn) {
    if (isGlobal(this) && MOUSE.test(type)) { const a = Array.from(arguments); a[1] = wrap(fn); return realAdd.apply(this, a); }
    return realAdd.apply(this, arguments);
  }, 'addEventListener');
  EventTarget.prototype.removeEventListener = native(function removeEventListener(type, fn) {
    if (isGlobal(this) && MOUSE.test(type) && fn && wrappers.has(fn)) { const a = Array.from(arguments); a[1] = wrappers.get(fn); return realRemove.apply(this, a); }
    return realRemove.apply(this, arguments);
  }, 'removeEventListener');
  for (const [proto, owner] of [[Document.prototype, document], [Window.prototype, window]]) {
    for (const name of ['onclick', 'onmousedown', 'onmouseup', 'onpointerdown']) {
      const d = Object.getOwnPropertyDescriptor(proto, name) || Object.getOwnPropertyDescriptor(owner, name);
      if (!d || !d.set || !d.configurable) continue;
      try {
        Object.defineProperty(proto === Window.prototype && !Object.getOwnPropertyDescriptor(proto, name) ? owner : proto, name, {
          configurable: true, enumerable: d.enumerable, get: d.get,
          set: native(function (fn) { return d.set.call(this, typeof fn === 'function' && isGlobal(this) ? wrap(fn) : fn); }, 'set ' + name),
        });
      } catch (_) { /* rien */ }
    }
  }

  // Lien géant et invisible posé sur la page qui mène ailleurs : le clic est rendu à la page.
  const trap = (e) => {
    if (!e.isTrusted || !act || !act.cover) return;
    const a = act.el && act.el.closest && act.el.closest('a[href]');
    if (!a || webSite(a.href) === mySite || !webSite(a.href)) return;
    e.preventDefault();
    e.stopImmediatePropagation();
    act.cover.remove();
    tell('popup');
  };
  window.addEventListener('click', trap, true);
  window.addEventListener('auxclick', trap, true);

  // ───────── Décision : ouverture autorisée ? ─────────
  let lastTry = -1e9;
  const allowed = (target, anchor) => {
    lastTry = now();
    const dest = webSite(target || 'about:blank');
    const fresh = act && (navigator.userActivation ? navigator.userActivation.isActive : now() - act.t < 5000);
    if (!fresh) return false; // aucun clic récent
    if (act.opens >= 1) return false; // un clic, une fenêtre
    let ok;
    if (anchor && act.hit && (act.hit === anchor || act.hit.contains(anchor))) ok = true; // le lien cliqué lui-même
    else if (dest && dest === mySite && !thirdParty) ok = true;
    else if (act.cover || !act.hit) ok = false; // clic sur un calque ou dans le vide
    else {
      const link = act.hit.closest('a[href]');
      const linkSite = link ? webSite(link.href) : '';
      if (linkSite) ok = linkSite === dest; // un lien qui mène ailleurs que ce qui s'ouvre : détournement
      else if (thirdParty) ok = false; // bouton dans un cadre de pub
      // Bouton, mais l'ouverture vient d'un écouteur posé sur toute la page : c'est la signature des pop-unders.
      else if (inGlobal > 0 && dest && !trusted(dest)) ok = false;
      else ok = true;
    }
    if (ok) act.opens++;
    return ok;
  };

  // ───────── window.open ─────────
  const realOpen = window.open;
  const realFocus = window.focus;
  let under = null; // fenêtre ouverte à surveiller (pop-under)
  const killUnder = () => {
    if (!under || now() - under.t > 1500) { under = null; return; }
    try { under.w.close(); } catch (_) { /* rien */ }
    under = null;
    tell('popup');
  };
  const guardedOpen = native(function open(url) {
    if (!allowed(url)) { tell('popup'); return null; }
    const w = realOpen.apply(window, arguments);
    if (w && webSite(url) !== mySite) {
      under = { w, t: now() };
      try { w.blur = native(function blur() { killUnder(); }, 'blur'); } catch (_) { /* fenêtre d'un autre site */ }
    }
    return w;
  }, 'open');
  window.open = guardedOpen;
  window.focus = native(function focus() {
    if (under && this === window) killUnder();
    return realFocus.apply(this, arguments);
  }, 'focus');

  // Fenêtre d'un cadre vide fraîchement créé : son window.open passe aussi par le contrôle.
  try {
    const cw = Object.getOwnPropertyDescriptor(HTMLIFrameElement.prototype, 'contentWindow');
    Object.defineProperty(HTMLIFrameElement.prototype, 'contentWindow', {
      configurable: true, enumerable: cw.enumerable,
      get: native(function contentWindow() {
        const w = cw.get.call(this);
        try { if (w && w.open !== guardedOpen) w.open = guardedOpen; } catch (_) { /* autre site */ }
        return w;
      }, 'get contentWindow'),
    });
  } catch (_) { /* rien */ }

  // ───────── Liens cliqués par un script ─────────
  const newWindow = (a) => { const t = (a.target || '').toLowerCase(); return t && t !== '_self' && t !== '_top' && t !== '_parent'; };
  const anchorOk = (a) => {
    if (!(a instanceof HTMLAnchorElement) || !a.href || a.hasAttribute('download')) return true;
    if (!newWindow(a) && webSite(a.href) === mySite) return true;
    if (!newWindow(a) && !thirdParty) return true; // même onglet : géré par la garde de navigation
    return allowed(a.href, a);
  };
  const realClick = HTMLElement.prototype.click;
  HTMLElement.prototype.click = native(function click() {
    if (this instanceof HTMLAnchorElement && !anchorOk(this)) { tell('popup'); return; }
    return realClick.apply(this, arguments);
  }, 'click');
  const realDispatch = EventTarget.prototype.dispatchEvent;
  EventTarget.prototype.dispatchEvent = native(function dispatchEvent(ev) {
    if (this instanceof HTMLAnchorElement && ev && ev.type === 'click' && !anchorOk(this)) { tell('popup'); return false; }
    return realDispatch.apply(this, arguments);
  }, 'dispatchEvent');

  // ───────── Redirection de l'onglet juste après un pop-up ─────────
  if (window.top === window && window.navigation) {
    navigation.addEventListener('navigate', (e) => {
      if (e.userInitiated || !e.cancelable || e.navigationType === 'traverse' || e.navigationType === 'reload') return;
      if (now() - lastTry > 2500) return;
      const dest = webSite(e.destination.url);
      if (!dest || dest === mySite) return;
      const link = act && act.hit && act.hit.closest('a[href]');
      if (link && webSite(link.href) === dest) return;
      e.preventDefault();
      tell('popup');
    });
  }

  // ───────── Notifications : demande refusée si elle ne suit pas un clic ─────────
  const noGesture = () => navigator.userActivation && !navigator.userActivation.isActive;
  try {
    const N = window.Notification;
    if (N && N.requestPermission) {
      const real = N.requestPermission;
      N.requestPermission = native(function requestPermission(cb) {
        if (N.permission === 'default' && noGesture()) {
          tell('popup');
          if (typeof cb === 'function') setTimeout(() => cb('denied'));
          return Promise.resolve('denied');
        }
        return real.apply(N, arguments);
      }, 'requestPermission');
    }
    if (window.PushManager && PushManager.prototype.subscribe) {
      const real = PushManager.prototype.subscribe;
      PushManager.prototype.subscribe = native(function subscribe() {
        if (N && N.permission === 'default' && noGesture()) {
          tell('popup');
          return Promise.reject(new DOMException('Permission denied', 'NotAllowedError'));
        }
        return real.apply(this, arguments);
      }, 'subscribe');
    }
  } catch (_) { /* rien */ }

  // ───────── Rafales de boîtes d'alerte (« votre PC est infecté ») ─────────
  const shown = [];
  const burst = () => {
    const t = now();
    while (shown.length && t - shown[0] > 10000) shown.shift();
    shown.push(t);
    return shown.length > 3;
  };
  for (const [name, blocked] of [['alert', undefined], ['confirm', false], ['prompt', null]]) {
    const real = window[name];
    if (typeof real !== 'function') continue;
    window[name] = native(function () {
      if (burst()) { tell('popup'); return blocked; }
      return real.apply(window, arguments);
    }, name);
  }
})();
