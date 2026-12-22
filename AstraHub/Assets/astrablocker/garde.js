// AstraBlocker — anti pop-up (dans la page, chaque cadre).
// Une fenêtre ou un onglet ne s'ouvre que si l'on a vraiment cliqué sur ce qui le demande : rien au clic sur une
// zone vide, sur un calque invisible posé sur la page, ni à la place du lien cliqué ; une seule fenêtre par clic.
// Sont aussi stoppés : les pop-unders (fenêtre glissée derrière), la redirection de l'onglet juste après un pop-up,
// les liens de pub du site lui-même (« murs de pubs », sauf le clic de l'utilisateur sur ce lien en mode « mur de
// pubs »), les demandes de notifications sans clic et les rafales de boîtes d'alerte. Rien n'est envoyé nulle part.
// Page de vérification Cloudflare (« Vérification de sécurité en cours ») : le script s'en retire entièrement, le
// navigateur y est tel quel. Et quand AstraBlocker a fermé une fenêtre de la page (cookies, lettre d'information),
// les écouteurs qu'elle laisse derrière elle ne peuvent plus empêcher d'écrire dans un champ.
(() => {
  'use strict';
  if (window.__astraGarde) return;
  // Cadre vide d'une page de vérification : la page répond qu'AstraBlocker s'en est retiré, rien n'est posé ici non plus.
  try {
    if (window.parent !== window && !window.parent.document.dispatchEvent(new window.parent.CustomEvent('astrablocker-verif', { cancelable: true }))) return;
  } catch (_) { /* cadre d'un autre site */ }

  // ───────── Page de vérification Cloudflare ─────────
  // Elle contrôle que le navigateur est bien d'origine : les fonctions remplacées ici la feraient tourner sans fin.
  // Reconnue avant l'exécution de son premier script ; tout est alors remis comme à l'origine.
  const origine = [];
  const garder = (o, noms) => { for (const p of noms) origine.push([o, p, Object.getOwnPropertyDescriptor(o, p)]); };
  const SOURIS = ['onclick', 'onmousedown', 'onmouseup', 'onpointerdown'];
  garder(window, ['__astraGarde', 'open', 'focus', 'alert', 'confirm', 'prompt', ...SOURIS]);
  garder(Window.prototype, SOURIS);
  garder(Document.prototype, SOURIS);
  garder(Node.prototype, ['appendChild', 'insertBefore', 'replaceChild']);
  garder(Element.prototype, ['append', 'prepend', 'replaceChildren', 'after', 'before', 'replaceWith', 'insertAdjacentElement', 'insertAdjacentHTML', 'innerHTML']);
  garder(EventTarget.prototype, ['addEventListener', 'removeEventListener', 'dispatchEvent']);
  garder(HTMLElement.prototype, ['click']);
  garder(HTMLIFrameElement.prototype, ['contentWindow']);
  if (window.Notification) garder(Notification, ['requestPermission']);
  if (window.PushManager) garder(PushManager.prototype, ['subscribe']);
  const ecoute = new AbortController(); // écouteurs posés ici : retirés d'un coup
  let retire = false;
  const seRetirer = () => {
    retire = true;
    ecoute.abort();
    for (const [o, p, d] of origine) {
      try { if (d) Object.defineProperty(o, p, d); else delete o[p]; } catch (_) { /* rien */ }
    }
  };
  document.addEventListener('astrablocker-verif', (e) => { if (retire) { e.preventDefault(); e.stopImmediatePropagation(); } });
  if (document.readyState === 'loading') {
    const vus = new Set();
    const guet = new MutationObserver((recs) => {
      for (const r of recs) {
        for (const n of [r.target, ...r.addedNodes]) {
          if (n.nodeName !== 'SCRIPT') continue;
          vus.add(n);
          const t = n.textContent;
          if (t.includes('_cf_chl_opt') && t.includes('/cdn-cgi/challenge-platform/')) { guet.disconnect(); seRetirer(); return; }
        }
      }
      if (vus.size > 6) guet.disconnect(); // une page de vérification n'a qu'un script, au tout début
    });
    guet.observe(document, { childList: true, subtree: true });
    document.addEventListener('DOMContentLoaded', () => guet.disconnect(), { once: true });
  }
  try { Object.defineProperty(window, '__astraGarde', { value: true, configurable: true }); } catch (_) { return; }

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

  // ───────── Quel script a fait ça ? ─────────
  // L'adresse du script fautif se lit dans la pile d'appels. Les bibliothèques partagées (CDN publics) et les
  // services intégrés courants ne sont jamais tenus pour responsables.
  const LIB = new Set(['googleapis.com', 'gstatic.com', 'google.com', 'jsdelivr.net', 'cloudflare.com', 'unpkg.com', 'jquery.com',
    'bootstrapcdn.com', 'fontawesome.com', 'amazonaws.com', 'githubusercontent.com', 'github.io', 'youtube.com', 'ytimg.com',
    'facebook.net', 'facebook.com', 'twitter.com', 'twimg.com', 'x.com', 'instagram.com', 'recaptcha.net', 'hcaptcha.com',
    'stripe.com', 'paypal.com', 'paypalobjects.com', 'vimeo.com', 'dailymotion.com', 'spotify.com', 'disqus.com', 'tiktok.com',
    'microsoft.com', 'apple.com', 'jsdelivr.com', 'cdnjs.com', 'polyfill.io', 'wp.com', 'wordpress.com', 'shopify.com']);
  const culprit = () => {
    const lim = Error.stackTraceLimit;
    Error.stackTraceLimit = 40;
    const st = new Error().stack || '';
    Error.stackTraceLimit = lim;
    for (const m of st.matchAll(/(https?:\/\/[^\s()]+?):\d+:\d+/g)) {
      let h;
      try { h = new URL(m[1]).hostname; } catch (_) { continue; }
      const s = siteOf(h);
      if (s && s !== mySite && !LIB.has(s)) return h;
    }
    return '';
  };
  const learn = (strong) => { const h = culprit(); if (h) tell('appris:' + h + (strong ? ':fort' : '')); };

  // Éléments insérés par un script d'un autre site : on note lequel (attribut lu par le détecteur de pubs).
  // Sont suivis : cadres, liens vers un nouvel onglet, éléments posés directement sur la page ou fixés à l'écran
  // (fausses notifications, bulles flottantes) et feuilles de style ajoutées.
  const TAG = 'data-astra-by';
  const INSIDE = 'iframe,a[target="_blank"],[style*="fixed"]';
  const onPage = (p) => !!p && (p === document.body || p === document.documentElement);
  const worth = (n, parent) => {
    if (!n || typeof n !== 'object') return false;
    if (n.nodeType === 1) {
      const t = n.tagName;
      if (t === 'IFRAME' || t === 'LINK' || (t === 'A' && n.target === '_blank')) return true;
      if (t === 'SCRIPT' || t === 'STYLE') return false;
      if (onPage(parent) || (n.style && n.style.position === 'fixed')) return true;
      return !!n.querySelector(INSIDE);
    }
    return n.nodeType === 11 && (onPage(parent) ? n.children.length > 0 : !!n.querySelector(INSIDE));
  };
  const mark = (n, h) => {
    try {
      if (n.nodeType === 1) n.setAttribute(TAG, h);
      else if (n.nodeType === 11) for (const c of n.children) c.setAttribute(TAG, h);
    } catch (_) { /* rien */ }
  };
  const watchInsert = (proto, name, pick, where) => {
    const real = proto[name];
    if (typeof real !== 'function') return;
    proto[name] = native(function () {
      try {
        const nodes = pick(arguments);
        const parent = where ? where(this, arguments) : this;
        if (nodes.some((n) => worth(n, parent))) { const h = culprit(); if (h) nodes.forEach((n) => mark(n, h)); }
      } catch (_) { /* jamais bloquant */ }
      return real.apply(this, arguments);
    }, name);
  };
  const outer = (t) => t.parentNode;
  watchInsert(Node.prototype, 'appendChild', (a) => [a[0]]);
  watchInsert(Node.prototype, 'insertBefore', (a) => [a[0]]);
  watchInsert(Node.prototype, 'replaceChild', (a) => [a[0]]);
  for (const name of ['append', 'prepend', 'replaceChildren']) watchInsert(Element.prototype, name, (a) => Array.from(a));
  for (const name of ['after', 'before', 'replaceWith']) watchInsert(Element.prototype, name, (a) => Array.from(a), outer);
  watchInsert(Element.prototype, 'insertAdjacentElement', (a) => [a[1]], (t, a) => (/^(beforebegin|afterend)$/i.test(a[0]) ? t.parentNode : t));
  const htmlWorth = (s) => typeof s === 'string' && /<iframe|target\s*=\s*["']?_blank|position\s*:\s*fixed/i.test(s);
  try {
    const d = Object.getOwnPropertyDescriptor(Element.prototype, 'innerHTML');
    Object.defineProperty(Element.prototype, 'innerHTML', {
      configurable: true, enumerable: d.enumerable, get: d.get,
      set: native(function (v) {
        d.set.call(this, v);
        try { if (htmlWorth(v)) { const h = culprit(); if (h) mark(this, h); } } catch (_) { /* rien */ }
      }, 'set innerHTML'),
    });
    const ia = Element.prototype.insertAdjacentHTML;
    Element.prototype.insertAdjacentHTML = native(function (pos, html) {
      const r = ia.apply(this, arguments);
      try { if (htmlWorth(html)) { const h = culprit(); if (h) mark(/^(afterbegin|beforeend)$/i.test(pos) || !this.parentElement ? this : this.parentElement, h); } } catch (_) { /* rien */ }
      return r;
    }, 'insertAdjacentHTML');
  } catch (_) { /* rien */ }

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

  // ───────── Caches invisibles posés sur les boutons ─────────
  // Certaines régies posent un bloc vide et transparent, tout au premier plan, exactement sur chaque bouton, lien et
  // champ : le clic part dans la pub, le menu ne s'ouvre pas et le champ ne reçoit rien. Reconnus à leur forme (vide,
  // sans couleur, premier plan extrême, calqué sur un élément cliquable), ils sont rendus traversables dès que la souris
  // arrive dessus : le clic suivant touche le vrai bouton.
  const perces = new WeakSet();
  const caches = (e) => {
    if (perces.has(e)) return true;
    if (!(e instanceof HTMLElement) || !/^(DIV|SPAN|INS|SECTION)$/.test(e.tagName) || e.childNodes.length || e.shadowRoot) return false;
    if (e.matches('[role],[tabindex],[title],[aria-label],[draggable="true"],[contenteditable]')) return false;
    const cs = getComputedStyle(e);
    if (!/^(fixed|absolute)$/.test(cs.position) || !(parseInt(cs.zIndex, 10) >= 1000000)) return false;
    return (parseFloat(cs.opacity) < 0.05 || (/^(transparent|rgba\(.*, 0(\.0\d*)?\))$/.test(cs.backgroundColor) && cs.backgroundImage === 'none'))
      && cs.boxShadow === 'none' && !(parseFloat(cs.borderTopWidth) > 0) && cs.backdropFilter === 'none';
  };
  const cliquable = (e) => e.matches(INTERACTIVE) || getComputedStyle(e).cursor === 'pointer';
  // Ce qui se trouve dessous : le vrai élément, si le cache a bien été calqué sur un élément cliquable.
  const dessous = (cache, x, y) => {
    const c = cache.getBoundingClientRect();
    const pile = document.elementsFromPoint(x, y).filter((e) => e !== cache && !caches(e));
    const ok = pile.slice(0, 6).some((e) => {
      const r = e.getBoundingClientRect();
      const commun = Math.max(0, Math.min(c.right, r.right) - Math.max(c.left, r.left)) * Math.max(0, Math.min(c.bottom, r.bottom) - Math.max(c.top, r.top));
      return commun > 0.7 * Math.max(c.width * c.height, r.width * r.height) && cliquable(e);
    });
    return ok ? pile[0] : null;
  };
  let perce = false;
  const percer = (e) => {
    const el = e.isTrusted && e.target;
    if (!el || !caches(el)) return null;
    const vrai = dessous(el, e.clientX, e.clientY);
    if (!vrai && !perces.has(el)) return null;
    perces.add(el);
    el.style.setProperty('pointer-events', 'none', 'important');
    if (!perce) { perce = true; tell('popup'); }
    return vrai;
  };
  for (const type of ['pointerover', 'pointermove']) window.addEventListener(type, percer, { capture: true, passive: true, signal: ecoute.signal });
  // Appui sans survol avant (écran tactile, cache apparu à l'instant) : l'appui est retiré à la pub et rendu au vrai élément.
  let rendu = null;
  const appui = (e) => {
    if (!e.isTrusted) return;
    if (e.type === 'pointerdown') { const vrai = percer(e); rendu = vrai ? { t: now(), vrai } : null; }
    if (!rendu || now() - rendu.t > 1500) { rendu = null; return; }
    const { vrai } = rendu;
    if (e.type === 'click' && e.composedPath().includes(vrai)) { rendu = null; return; }
    if (e.cancelable && !/^(pointer|touch)/.test(e.type)) e.preventDefault();
    e.stopImmediatePropagation();
    if (e.type !== 'click') return;
    rendu = null;
    act = { t: now(), el: vrai, hit: vrai.closest(INTERACTIVE), cover: null, opens: 0 };
    if (champ(vrai)) vrai.focus();
    if (vrai.click) vrai.click(); else vrai.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, composed: true, view: window }));
  };
  for (const type of ['pointerdown', 'mousedown', 'touchstart', 'pointerup', 'mouseup', 'touchend', 'click']) window.addEventListener(type, appui, { capture: true, signal: ecoute.signal });

  for (const type of ['pointerdown', 'mousedown', 'mouseup', 'click', 'auxclick', 'touchend', 'keydown']) window.addEventListener(type, gesture, { capture: true, signal: ecoute.signal });

  // Écouteurs de clic posés sur toute la page (les scripts de pop-under s'y accrochent) : on sait quand l'un d'eux s'exécute.
  let inGlobal = 0;
  let inCapture = 0; // écouteur de toute la page, exécuté avant l'élément visé
  const MOUSE = /^(click|auxclick|mousedown|mouseup|pointerdown|pointerup|touchstart|touchend)$/;
  // Clavier : suivi pour la même raison par « Champs de saisie » plus bas, sans compter comme un clic.
  const KEYS = /^(keydown|keypress)$/;
  const isGlobal = (o) => o === window || o === document || o === document.documentElement || o === document.body;
  const wrappers = new WeakMap();
  const wrap = (fn) => {
    if (!fn || (typeof fn !== 'function' && typeof fn.handleEvent !== 'function')) return fn;
    let w = wrappers.get(fn);
    if (!w) {
      w = function (e) {
        const clic = !e || !KEYS.test(e.type), avant = !!e && e.eventPhase === 1;
        if (clic) inGlobal++;
        if (avant) inCapture++;
        try { return typeof fn === 'function' ? fn.call(this, e) : fn.handleEvent(e); } finally { if (clic) inGlobal--; if (avant) inCapture--; }
      };
      wrappers.set(fn, w);
    }
    return w;
  };
  const realAdd = EventTarget.prototype.addEventListener, realRemove = EventTarget.prototype.removeEventListener;
  // « unload » interdit par la page (règle Permissions-Policy) : Chrome l'ignorerait de toute façon, mais l'erreur
  // serait rangée sous AstraBlocker parce que l'appel passe par ici. Même résultat, sans le bruit.
  const noUnload = (() => {
    try { const p = document.featurePolicy; return !!p && p.features().includes('unload') && !p.allowsFeature('unload'); } catch (_) { return false; }
  })();
  EventTarget.prototype.addEventListener = native(function addEventListener(type, fn) {
    if (noUnload && type === 'unload' && this === window) return undefined;
    if (isGlobal(this) && (MOUSE.test(type) || KEYS.test(type))) { const a = Array.from(arguments); a[1] = wrap(fn); return realAdd.apply(this, a); }
    return realAdd.apply(this, arguments);
  }, 'addEventListener');
  EventTarget.prototype.removeEventListener = native(function removeEventListener(type, fn) {
    if (isGlobal(this) && (MOUSE.test(type) || KEYS.test(type)) && fn && wrappers.has(fn)) { const a = Array.from(arguments); a[1] = wrappers.get(fn); return realRemove.apply(this, a); }
    return realRemove.apply(this, arguments);
  }, 'removeEventListener');
  for (const [proto, owner] of [[Document.prototype, document], [Window.prototype, window]]) {
    for (const name of SOURIS) {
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

  // ───────── Champs de saisie ─────────
  // Une fenêtre de cookies ou d'inscription garde le clavier et la souris pour elle tant qu'on n'y a pas répondu : ses
  // écouteurs, posés sur toute la page, annulent les clics et les touches faits ailleurs. Une fois cette fenêtre fermée
  // par AstraBlocker, ils ne peuvent plus annuler un clic dans un champ de texte ni une lettre tapée dedans. Ce que le
  // champ lui-même refuse (chiffres seulement…) reste refusé.
  let libre = false;
  document.addEventListener('astrablocker-libre', () => { libre = true; });
  const TEXTE = /^(text|search|email|url|tel|password|number|)$/;
  const champ = (n) => (n instanceof HTMLInputElement ? TEXTE.test(n.getAttribute('type') || '') : n instanceof HTMLTextAreaElement || (n instanceof HTMLElement && n.isContentEditable));
  const proteger = (e) => {
    if (!libre || !e.isTrusted) return;
    if (/^key/.test(e.type) && (e.ctrlKey || e.metaKey || e.altKey || !(e.key.length === 1 || /^(Backspace|Delete|Arrow(Left|Right)|Home|End)$/.test(e.key)))) return;
    if (!champ(e.composedPath()[0])) return;
    const annuler = e.preventDefault;
    e.preventDefault = function preventDefault() { if (!inCapture) annuler.call(e); };
  };
  for (const type of ['pointerdown', 'mousedown', 'touchstart', 'click', 'keydown', 'keypress']) window.addEventListener(type, proteger, { capture: true, passive: true, signal: ecoute.signal });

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
  window.addEventListener('click', trap, { capture: true, signal: ecoute.signal });
  window.addEventListener('auxclick', trap, { capture: true, signal: ecoute.signal });

  // ───────── Liens de pub du site lui-même (« murs de pubs ») ─────────
  // Avant une vidéo ou un téléchargement, certains sites font passer des pubs par leurs propres liens : un bouton
  // « Continuer » qui ouvre dans un nouvel onglet /go/<jeton>, aussitôt renvoyé vers une régie. Ces liens (connus pour
  // ce site, ou appris par le service de fond) n'ouvrent plus rien : le site compte alors la pub comme bloquée par le
  // navigateur, et rien ne s'ouvre. Seuls les liens du site lui-même suivis d'un jeton sont concernés.
  // Mode « mur de pubs » (site qui vérifie que ses pubs s'ouvrent, sinon la vidéo reste bloquée) : le clic réel de
  // l'utilisateur sur ce lien, visible, ouvre sa pub, une seule par clic ; tout autre moyen de l'ouvrir reste bloqué.
  let redirs = [];
  let mur = false;
  document.addEventListener('astrablocker-redirs', (e) => {
    try {
      const v = JSON.parse(String(e.detail));
      const p = Array.isArray(v) ? v : v && Array.isArray(v.p) ? v.p : [];
      redirs = p.filter((x) => typeof x === 'string' && /^\/[\w-]{1,24}\/$/.test(x)).slice(0, 8);
      mur = !Array.isArray(v) && !!v && v.mur === true;
    } catch (_) { /* rien */ }
  });
  const TOKEN = /^[A-Za-z0-9_-]{20,}/;
  const adLink = (u) => {
    if (!redirs.length || !u) return false;
    const x = urlOf(u);
    if (!x || !/^https?:$/.test(x.protocol) || siteOf(x.hostname) !== mySite) return false;
    return redirs.some((p) => x.pathname.startsWith(p) && TOKEN.test(x.pathname.slice(p.length)));
  };
  const adClick = (e) => {
    if (!e.isTrusted || !redirs.length) return;
    const a = (e.composedPath ? e.composedPath() : [e.target]).find((n) => n instanceof HTMLAnchorElement);
    if (!a || !adLink(a.href)) return;
    // Mode « mur de pubs » : le lien cliqué ouvre sa pub (annoncé au service de fond, qui garde l'onglet), sauf s'il
    // est posé en calque invisible sur la page.
    if (mur && act && !act.cover) { act.wall = bare(a.href); tell('mur'); return; }
    e.preventDefault(); // le site garde son clic (il saura que rien ne s'est ouvert), l'onglet ne s'ouvre pas
    if (act) act.ad = true;
    tell('popup');
  };
  window.addEventListener('click', adClick, { capture: true, signal: ecoute.signal });
  window.addEventListener('auxclick', adClick, { capture: true, signal: ecoute.signal });
  const adGesture = () => !!act && !!act.ad && now() - act.t < 5000;
  // Le site ouvre lui-même, par script, le lien de pub que l'utilisateur vient de cliquer (mode « mur de pubs »).
  const wallOk = (u) => mur && !!act && !!act.wall && !act.cover && act.opens < 1 && now() - act.t < 5000 && act.wall === bare(u);

  // ───────── Décision : ouverture autorisée ? ─────────
  let lastTry = -1e9;
  let quiet = false; // refus déjà compté (clic sur un lien de pub du site)
  const refused = () => { if (!quiet) tell('popup'); quiet = false; };
  // Adresse sans l'ancre (#…).
  const bare = (u) => { const x = urlOf(u); return x && /^https?:$/.test(x.protocol) ? x.origin + x.pathname + x.search : ''; };
  // « Tab-under » : la page s'ouvre elle-même dans un nouvel onglet, demandé par un script d'un autre site ou par un
  // écouteur posé sur toute la page, pour que la régie remplace l'onglet d'origine par sa pub. Un lien cliqué qui mène
  // à cette même page, ou un bouton du site qui le fait lui-même, reste libre.
  const selfCopy = (target) => {
    const t = bare(target);
    if (!t || t !== bare(location.href)) return false;
    const link = act.hit && act.hit.closest('a[href]');
    if (link && bare(link.href) === t) return false;
    return inGlobal > 0 || !!culprit();
  };
  // Refus : le script fautif est appris (« fort » quand le geste ne laisse aucun doute : clic dans le vide,
  // sur un calque, ou lien détourné).
  const allowed = (target, anchor) => {
    lastTry = now();
    if (wallOk(target)) { act.opens++; tell('mur'); return true; } // pub du mur demandée par le clic : ouverte
    if (adGesture()) { quiet = true; return false; } // clic sur un lien de pub du site : rien ne s'ouvre
    if (adLink(target)) return false;
    const dest = webSite(target || 'about:blank');
    const fresh = act && (navigator.userActivation ? navigator.userActivation.isActive : now() - act.t < 5000);
    if (!fresh) { learn(false); return false; } // aucun clic récent
    if (act.opens >= 1) { learn(false); return false; } // un clic, une fenêtre
    let ok;
    if (anchor && act.hit && (act.hit === anchor || act.hit.contains(anchor))) ok = true; // le lien cliqué lui-même
    else if (!thirdParty && selfCopy(target)) { learn(true); ok = false; } // la page qui s'ouvre elle-même : tab-under
    else if (dest && dest === mySite && !thirdParty) ok = true;
    else if (act.cover || !act.hit) { learn(true); ok = false; } // clic sur un calque ou dans le vide
    else {
      const link = act.hit.closest('a[href]');
      const linkSite = link ? webSite(link.href) : '';
      if (linkSite) { ok = linkSite === dest; if (!ok) learn(true); } // un lien qui mène ailleurs que ce qui s'ouvre : détournement
      else if (thirdParty) { learn(false); ok = false; } // bouton dans un cadre de pub
      // Bouton, mais l'ouverture vient d'un écouteur posé sur toute la page : c'est la signature des pop-unders.
      else if (inGlobal > 0 && dest && !trusted(dest)) { learn(false); ok = false; }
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
    if (!allowed(url)) { refused(); return null; }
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
    if (adLink(a.href)) {
      if (wallOk(a.href)) { act.opens++; tell('mur'); return true; }
      if (adGesture()) quiet = true;
      return false;
    }
    if (!newWindow(a) && webSite(a.href) === mySite) return true;
    if (!newWindow(a) && !thirdParty) return true; // même onglet : géré par la garde de navigation
    return allowed(a.href, a);
  };
  const realClick = HTMLElement.prototype.click;
  HTMLElement.prototype.click = native(function click() {
    if (this instanceof HTMLAnchorElement && !anchorOk(this)) { refused(); return; }
    return realClick.apply(this, arguments);
  }, 'click');
  const realDispatch = EventTarget.prototype.dispatchEvent;
  EventTarget.prototype.dispatchEvent = native(function dispatchEvent(ev) {
    if (this instanceof HTMLAnchorElement && ev && ev.type === 'click' && !anchorOk(this)) { refused(); return false; }
    return realDispatch.apply(this, arguments);
  }, 'dispatchEvent');

  // ───────── Redirection de l'onglet juste après un pop-up ─────────
  if (window.top === window && window.navigation) {
    navigation.addEventListener('navigate', (e) => {
      // Lien de pub du site ouvert dans l'onglet même : la page reste où elle est.
      if (e.cancelable && e.navigationType !== 'traverse' && adLink(e.destination.url)) { e.preventDefault(); if (!adGesture()) tell('popup'); return; }
      if (e.userInitiated || !e.cancelable || e.navigationType === 'traverse' || e.navigationType === 'reload') return;
      if (now() - lastTry > 2500) return;
      const dest = webSite(e.destination.url);
      if (!dest || dest === mySite) return;
      const link = act && act.hit && act.hit.closest('a[href]');
      if (link && webSite(link.href) === dest) return;
      e.preventDefault();
      learn(false);
      tell('popup');
    }, { signal: ecoute.signal });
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
