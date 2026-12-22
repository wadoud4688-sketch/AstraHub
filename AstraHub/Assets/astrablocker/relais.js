// AstraBlocker — relais (monde isolé de l'extension, chaque cadre).
// - Transmet au service de fond ce que les scripts de la page ont bloqué (compteurs).
// - Replie les cadres et images de pub bloqués par les règles réseau.
// - Donne à l'anti pop-up de la page les liens de pub du site lui-même connus pour ce site (« murs de pubs ») et le mode
//   « mur de pubs » du site ; annonce au service de fond le clic de l'utilisateur sur un tel lien dans ce mode.
// - Page principale : retire les fenêtres « désactivez votre bloqueur » et les fenêtres d'inscription à une lettre
//   d'information qui s'ouvrent d'elles-mêmes, puis rend le défilement de la page. Rien n'est envoyé nulle part.
(() => {
  'use strict';
  if (window.__astraRelais) return;
  window.__astraRelais = true;

  // ───────── Compteurs ─────────
  let pending = { pub: 0, popup: 0 };
  let timer = 0;
  const flush = () => {
    timer = 0;
    const p = pending;
    pending = { pub: 0, popup: 0 };
    try { chrome.runtime.sendMessage({ compte: p }).catch(() => {}); } catch (_) { /* extension rechargée */ }
  };
  // Script ou régie repérés en flagrant délit : transmis une fois au service de fond, qui apprend.
  // Jamais un domaine qui sert aussi la mise en page du site (feuilles de style d'origine, polices) : c'est le site
  // lui-même sous un autre nom, le bloquer le casserait.
  const siteOf = (host) => {
    const p = String(host || '').toLowerCase().split('.');
    if (p.length <= 2) return p.join('.');
    return p.slice(p[p.length - 2].length <= 3 && p[p.length - 1].length <= 2 ? -3 : -2).join('.');
  };
  // Preuves relevées dès le début du chargement et gardées : un site qui remplace ensuite ses feuilles de style par
  // script (React…) ou qui vide la liste des ressources chargées reste reconnu. Les cadres secondaires ne voient pas
  // la page principale : le service de fond lui pose la question (« partenaire »).
  const top = window.top === window;
  const mine = siteOf(location.hostname);
  const partners = { sites: new Set(), hosts: new Set() };
  const ORIGIN = 'link[rel~="stylesheet"][href]:not([data-astra-by]),link[rel="modulepreload"][href]:not([data-astra-by]),script[type="module"][src]:not([data-astra-by])';
  const note = (u) => {
    let h = '';
    try { const x = new URL(u, location.href); if (/^https?:$/.test(x.protocol)) h = x.hostname.toLowerCase(); } catch (_) { return; }
    if (!h || siteOf(h) === mine) return;
    partners.hosts.add(h);
    partners.sites.add(siteOf(h));
  };
  const collect = () => {
    for (const e of document.querySelectorAll(ORIGIN)) note(e.href || e.src);
    for (const e of performance.getEntriesByType('resource')) if (e.initiatorType === 'css' && /\.(woff2?|ttf|otf|eot)(\?|#|$)/i.test(e.name)) note(e.name);
  };
  const partner = (host) => {
    if (!top) return false;
    const s = siteOf(host);
    if (s === mine) return true;
    if (!partners.sites.has(s)) collect();
    return partners.sites.has(s);
  };
  if (top) {
    // Balises écrites dans la page elle-même (jamais marquées : seules les insertions par script le sont).
    const mo = new MutationObserver((recs) => {
      for (const r of recs) for (const n of r.addedNodes) if (n.nodeType === 1 && (n.tagName === 'LINK' || n.tagName === 'SCRIPT') && n.matches(ORIGIN)) note(n.href || n.src);
    });
    mo.observe(document, { childList: true, subtree: true });
    const ready = () => {
      mo.disconnect();
      collect();
      // Un domaine du site appris par erreur (avant cette protection) est oublié : le service de fond recharge alors
      // la page une fois, ses scripts n'étant plus bloqués.
      setTimeout(() => {
        collect();
        if (!partners.sites.size) return;
        const msg = { partenaires: { sites: [...partners.sites].slice(0, 40), hosts: [...partners.hosts].slice(0, 80) } };
        try { chrome.runtime.sendMessage(msg).catch(() => {}); } catch (_) { /* extension rechargée */ }
      }, 2000);
    };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', ready, { once: true }); else ready();
    window.__astraPartenaire = partner; // pour le détecteur de pubs (même monde isolé)
    // Liens de pub du site lui-même (« murs de pubs ») connus pour ce site : donnés à l'anti pop-up de la page.
    try {
      chrome.runtime.sendMessage({ redirs: 1 }).then((wall) => {
        if (!wall || !Array.isArray(wall.p) || !wall.p.length) return;
        giveRedirs(wall);
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', () => giveRedirs(wall), { once: true });
      }, () => {});
    } catch (_) { /* extension rechargée */ }
  }
  function giveRedirs(wall) {
    const detail = JSON.stringify({ p: wall.p.slice(0, 8), mur: wall.mur === true });
    try { document.dispatchEvent(new CustomEvent('astrablocker-redirs', { detail })); } catch (_) { /* rien */ }
  }
  const learned = new Set();
  const add = (k) => {
    // Clic sur la pub d'un mur, en mode « mur de pubs » : annoncé tout de suite (l'onglet s'ouvre dans l'instant).
    if (k === 'mur') { if (top) try { chrome.runtime.sendMessage({ murOuvert: 1 }).catch(() => {}); } catch (_) { /* extension rechargée */ } return; }
    const m = /^appris:([a-z0-9.-]+)(:fort)?$/.exec(k);
    if (m) {
      if (learned.has(k)) return;
      learned.add(k);
      if (partner(m[1])) return;
      try { chrome.runtime.sendMessage({ appris: { host: m[1], fort: !!m[2] } }).catch(() => {}); } catch (_) { /* extension rechargée */ }
      return;
    }
    if (k === 'notif') k = 'popup';
    if (!(k in pending)) return;
    pending[k]++;
    if (!timer) timer = setTimeout(flush, 400);
  };
  document.addEventListener('astrablocker', (e) => add(String(e.detail)));
  // État des couches YouTube (page.js), page principale seulement : affiché dans le panneau de l'extension.
  if (top) {
    if (/(^|\.)youtube(?:-nocookie)?\.com$/.test(location.hostname)) {
      const envoyer = regles => document.dispatchEvent(new CustomEvent('astra-regles-yt', {
        detail: JSON.stringify(regles || { badges: [], cles: [] })
      }));
      const iphone = voulu => document.dispatchEvent(new CustomEvent('astra-iphone-yt', { detail: voulu === false ? 'non' : 'oui' }));
      chrome.storage.local.get(['reglesYT', 'iphoneYT']).then(r => { envoyer(r.reglesYT); iphone(r.iphoneYT); }).catch(() => {});
      chrome.storage.onChanged.addListener((changes, zone) => {
        if (zone !== 'local') return;
        if (changes.reglesYT) envoyer(changes.reglesYT.newValue);
        if (changes.iphoneYT) iphone(changes.iphoneYT.newValue);
      });
    }
    document.addEventListener('astrablocker-sante', (e) => {
      try { chrome.runtime.sendMessage({ sante: JSON.parse(String(e.detail)) }).catch(() => {}); } catch (_) { /* extension rechargée */ }
    });
  }

  // ───────── Cadres et images de pub bloqués ─────────
  chrome.runtime.onMessage.addListener((m, _s, reply) => {
    if (m && typeof m.partenaire === 'string') { if (top) reply(partner(m.partenaire)); return; }
    if (m && m.redirs && Array.isArray(m.redirs.p)) { if (top) giveRedirs(m.redirs); return; } // lien appris ou mode changé
    if (!m || typeof m.masquer !== 'string') return;
    const hide = () => {
      for (const el of document.querySelectorAll('iframe,frame,img,embed,object')) {
        const src = el.src || el.data || '';
        if (src === m.masquer) el.style.setProperty('display', 'none', 'important');
      }
    };
    hide();
    setTimeout(hide, 300);
  });

  // YouTube a son propre traitement (page.js) ; ailleurs, seule la page principale est surveillée.
  if (window.top !== window || /(^|\.)youtube\.com$/.test(location.hostname)) return;

  // ───────── Fenêtres qui couvrent la page ─────────
  // Message anti-bloqueur : il parle d'un bloqueur de pub ET demande quelque chose. Un seul de ces mots ne suffit pas
  // (recherche, forum ou article qui parle d'un bloqueur).
  const ANTI = /\bad\s?-?block|bloqueurs?\s+(de\s+|d')?(contenus?\s+)?(pub|annonce)|bloqueurs? publicitaires?|\banti-?pub|disable\s+(your\s+)?ad\b/i;
  const ASK = /désactiv|disable|turn(ed)? off|whitelist|liste blanche|autoris|allow|détect|detect|support|souten|exception|pause|\busing\b|utilise/i;
  // Partie utile de la page : jamais retirée (menus, contenu principal, recherche), ni le champ où l'on est en train d'écrire.
  const PAGE = 'main,[role="main"],nav,[role="navigation"],input[type="search"],[role="search"],[role="searchbox"],[role="combobox"]';
  const EDIT = 'input:not([type="checkbox"]):not([type="radio"]):not([type="button"]):not([type="submit"]),textarea,[contenteditable=""],[contenteditable="true"]';
  const useful = (root) => {
    const a = document.activeElement;
    return root.matches(PAGE) || !!root.querySelector(PAGE) || (!!a && root.contains(a) && a.matches(EDIT) && performance.now() - lastClick < 60000);
  };
  const NEWS = /newsletter|lettre d'information|infolettre|inscrivez-vous|abonnez-vous à|subscribe to (our|the)|sign up for (our|the)/i;
  let lastClick = -1e9;
  window.addEventListener('pointerdown', (e) => { if (e.isTrusted) lastClick = performance.now(); }, true);
  window.addEventListener('keydown', (e) => { if (e.isTrusted) lastClick = performance.now(); }, true);

  let posCache = new Map();
  const fixed = (n) => {
    let v = posCache.get(n);
    if (v === undefined) { v = getComputedStyle(n).position === 'fixed'; posCache.set(n, v); }
    return v;
  };
  const fixedRoot = (el) => {
    let found = null;
    for (let n = el; n && n !== document.body && n !== document.documentElement; n = n.parentElement) if (fixed(n)) found = n;
    return found;
  };
  const covers = (el, share) => {
    const r = el.getBoundingClientRect();
    return r.width * r.height >= innerWidth * innerHeight * share;
  };

  let removed = false;
  const scan = () => {
    if (!document.body) return;
    posCache = new Map();
    const vw = innerWidth, vh = innerHeight;
    const seen = new Set();
    const stack = document.elementsFromPoint(vw / 2, vh / 2).slice(0, 8);
    let hit = false;
    for (const el of stack) {
      const root = fixedRoot(el) || (el.matches && el.matches('dialog[open]') ? el : null);
      if (!root || seen.has(root)) continue;
      seen.add(root);
      const text = (root.innerText || '').slice(0, 4000);
      if (!text || useful(root)) continue;
      const anti = text.length < 2500 && ANTI.test(text) && ASK.test(text);
      const news = !anti && NEWS.test(text) && root.querySelector('input[type="email"]') && !root.querySelector('input[type="password"]')
        && performance.now() - lastClick > 2000;
      if (!anti && !news) continue;
      root.remove();
      hit = true;
    }
    if (!hit) return;
    // Voile sombre resté derrière : retiré aussi s'il ne contient rien.
    posCache = new Map();
    for (const el of document.elementsFromPoint(vw / 2, vh / 2).slice(0, 6)) {
      const root = fixedRoot(el);
      if (root && covers(root, 0.8) && !(root.innerText || '').trim() && !root.querySelector('img,video,canvas,iframe,input,textarea,select,button') && !useful(root)) root.remove();
    }
    removed = true;
    document.dispatchEvent(new CustomEvent('astrablocker', { detail: 'popup' }));
    document.dispatchEvent(new CustomEvent('astrablocker-libre')); // garde.js : les champs de la page sont rendus
    unlock();
  };
  const unlock = () => {
    if (!removed) return;
    for (const el of [document.documentElement, document.body]) {
      if (!el) continue;
      const cs = getComputedStyle(el);
      if (cs.overflow === 'hidden' || cs.overflowY === 'hidden') el.style.setProperty('overflow', 'auto', 'important');
    }
  };

  let queued = false;
  const later = () => {
    if (queued) return;
    queued = true;
    setTimeout(() => { queued = false; try { scan(); unlock(); } catch (_) { /* rien */ } }, 800);
  };
  const start = () => {
    later();
    new MutationObserver(later).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['class', 'style', 'open'] });
  };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, { once: true });
  else start();
})();
