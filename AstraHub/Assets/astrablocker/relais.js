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

  // Clé donnée par l'anti pop-up (garde.js) avant le premier script de la page : prouve que les réglages viennent d'ici.
  let cle = '';
  document.addEventListener('astrablocker-cle', (e) => {
    if (cle) return;
    cle = String(e.detail);
    document.dispatchEvent(new CustomEvent('astrablocker-cle-ok'));
  });
  document.dispatchEvent(new CustomEvent('astrablocker-cle?'));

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
        if (!wall || !Array.isArray(wall.p) || !(wall.p.length || wall.mur || wall.libre || wall.strict)) return;
        giveRedirs(wall);
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', () => giveRedirs(wall), { once: true });
      }, () => {});
    } catch (_) { /* extension rechargée */ }
  }
  function giveRedirs(wall) {
    const detail = JSON.stringify({ cle, p: wall.p.slice(0, 8), mur: wall.mur === true, libre: wall.libre === true, strict: wall.strict === true });
    try { document.dispatchEvent(new CustomEvent('astrablocker-redirs', { detail })); } catch (_) { /* rien */ }
  }
  // ───────── Avis « pop-up bloqué » ─────────
  // Petit message en bas de la page, hors de portée de ses scripts (racine fermée, clic arrêté avant eux).
  let avis = 0, pieges = 0, boite = null;
  const vus = new Set();
  function montrerAvis(url, mur) {
    if (boite) boite.fin();
    montrerSuite('');
    let site = '';
    try { site = new URL(url).hostname.replace(/^www\./, ''); } catch (_) { return; }
    const hote = document.createElement('div');
    hote.setAttribute('data-astra-avis', '');
    hote.style.cssText = 'all:initial!important;position:fixed!important;right:16px!important;bottom:16px!important;z-index:2147483647!important';
    const r = hote.attachShadow({ mode: 'closed' });
    const style = document.createElement('style');
    style.textContent = 'div{font:13px/1.45 "Segoe UI",system-ui,sans-serif;color:#f4f4f7;background:#1c1c24;border:1px solid #3a3a48;border-radius:10px;padding:12px 14px;max-width:320px;box-shadow:0 8px 28px rgba(0,0,0,.45)}p{margin:0 0 10px;overflow-wrap:anywhere}b{font-weight:600}button{font:inherit;color:#f4f4f7;background:#30303d;border:0;border-radius:7px;padding:6px 11px;margin:0 6px 0 0;cursor:pointer}button:hover{background:#3d3d4d}button:focus-visible{outline:2px solid #a89dff}button:first-of-type{background:#6d5df6}button:first-of-type:hover{background:#7f70ff}';
    const d = document.createElement('div');
    d.setAttribute('role', 'status');
    const p = document.createElement('p');
    const b = document.createElement('b');
    b.textContent = mur ? 'La pub de ce site est bloquée.' : 'Fenêtre bloquée : ' + site.slice(0, 60);
    p.append(b);
    if (mur) p.append(document.createTextNode(' S\'il n\'avance pas sans elle, vous pouvez l\'ouvrir, ou laisser ce site ouvrir les siennes.'));
    d.append(p);
    for (const [act, texte] of [...(url.endsWith('#astra-sans') ? [] : [['ouvrir', mur ? 'Ouvrir la pub' : 'Ouvrir']]), mur ? ['mur', 'Laisser ce site ouvrir ses pubs'] : ['toujours', 'Toujours autoriser ici'], ['fermer', 'Fermer']]) {
      const x = document.createElement('button');
      x.type = 'button'; x.dataset.act = act; x.textContent = texte;
      d.append(x);
    }
    r.append(style, d);
    const fin = () => { clearTimeout(t); hote.remove(); for (const k of TYPES) window.removeEventListener(k, geste, true); boite = null; };
    const TYPES = ['pointerdown', 'mousedown', 'pointerup', 'mouseup', 'touchstart', 'touchend', 'click', 'auxclick'];
    const geste = (e) => {
      if (e.target !== hote) return;
      e.stopImmediatePropagation();
      if (e.type !== 'click' || !e.isTrusted) return;
      const x = e.detail === 0 ? r.activeElement : r.elementFromPoint(e.clientX, e.clientY);
      const quoi = x && x.dataset && x.dataset.act;
      if (!quoi) return;
      if (quoi === 'mur') try { chrome.runtime.sendMessage({ murIci: 1 }).catch(() => {}); } catch (_) { /* extension rechargée */ }
      else if (quoi !== 'fermer') try { chrome.runtime.sendMessage({ ouvrir: url, toujours: quoi === 'toujours' }).catch(() => {}); } catch (_) { /* extension rechargée */ }
      fin();
    };
    for (const k of TYPES) window.addEventListener(k, geste, true);
    const t = setTimeout(fin, 9000);
    boite = { fin };
    (document.body || document.documentElement).append(hote);
  }
  // Mur de pubs (garde.js) : ce que devient chaque clic de l'utilisateur, tant que le mur dure.
  let suite = null, suiteFin = 0;
  function montrerSuite(texte) {
    clearTimeout(suiteFin);
    if (!texte || boite) { if (suite) suite.hote.remove(); suite = null; return; } // un avis attend une réponse : il garde la place
    if (!suite) {
      const hote = document.createElement('div');
      hote.setAttribute('data-astra-suite', '');
      hote.style.cssText = 'all:initial!important;position:fixed!important;right:16px!important;bottom:16px!important;z-index:2147483647!important;pointer-events:none!important';
      const r = hote.attachShadow({ mode: 'closed' });
      const d = document.createElement('div');
      d.setAttribute('role', 'status');
      d.style.cssText = 'font:13px/1.45 "Segoe UI",system-ui,sans-serif;color:#f4f4f7;background:#1c1c24;border:1px solid #3a3a48;border-radius:10px;padding:12px 14px;max-width:320px;box-shadow:0 8px 28px rgba(0,0,0,.4)';
      r.append(d);
      suite = { hote, d };
      (document.body || document.documentElement).append(hote);
    }
    suite.d.textContent = texte;
    suiteFin = setTimeout(() => montrerSuite(''), 20000);
  }
  const learned = new Set();
  const add = (k) => {
    const mur = /^mur-etat:(attente|garde|compte|refuse):(\d{1,2}):(\d{1,3}\/\d{1,3})?$/.exec(k);
    if (mur) {
      const ou = mur[3] ? ' : ' + mur[3] : '', n = +mur[2];
      const garde = n ? ' ' + (n > 1 ? n + ' clics gardés, ils passeront' : 'Clic gardé, il passera') + ' juste après.' : '';
      if (top) montrerSuite(mur[1] === 'compte' ? 'Pub bloquée et comptée' + ou + '. Vous pouvez recliquer.'
        : mur[1] === 'refuse' ? 'Le site n\'a pas compté ce clic. Recliquez, la pub reste bloquée.'
          : 'Pub bloquée' + ou + '. Le site vérifie votre clic…' + garde);
      return;
    }
    if (k === 'mur-fin') { if (top) montrerSuite(''); return; }

    // Clic sur la pub d'un mur, en mode « mur de pubs » : annoncé tout de suite (l'onglet s'ouvre dans l'instant).
    if (k === 'mur') { if (top) try { chrome.runtime.sendMessage({ murOuvert: 1 }).catch(() => {}); } catch (_) { /* extension rechargée */ } return; }
    const dire = (m) => { try { return chrome.runtime.sendMessage(m).catch(() => null); } catch (_) { return Promise.resolve(null); } };
    const t = /^temoin:(ok|pub)(:court)?$/.exec(k); // vidéo vue sans pub, ou pub passée (alerte de panne)
    if (t) { if (top) dire({ temoin: { ok: t[1] === 'ok', court: !!t[2] } }); return; }
    if (k === 'piege') { if (top && pieges++ < 5) dire({ piege: 1 }); return; }
    if (k.startsWith('mur-vu:')) { if (top) dire({ murVu: k.slice(7) }); return; }
    const a = /^avis(-mur)?:(https?:\/\/.+)$/.exec(k);
    if (a) {
      // Au plus deux avis par page ; le service de fond l'évite pour une régie connue ou un site déjà pris à piéger.
      if (!top || a[2].length > 4000 || avis >= 2 || (vus.has(a[2]) && !a[1])) return;
      vus.add(a[2]);
      dire({ avis: a[2], mur: !!a[1] }).then((r) => { if (r && r.montrer) { avis++; montrerAvis(a[2], !!a[1]); } });
      return;
    }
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
      // Demande sans pub : marques trouvées par fond.js, et marque qui marche.
      const marques = m => { if (m) document.dispatchEvent(new CustomEvent('astra-marques-yt', { detail: JSON.stringify({ liste: m.liste || [], bonne: m.bonne || null }) })); };
      document.addEventListener('astra-marque-etat', (e) => {
        try { chrome.runtime.sendMessage({ marque: JSON.parse(String(e.detail)) }).catch(() => {}); } catch (_) { /* extension rechargée */ }
      });
      // Règles du fil : celles de l'utilisateur, plus celles des réparations publiées.
      const fil = () => chrome.storage.local.get(['reglesYT', 'reparations']).then(r => {
        const u = r.reglesYT || { badges: [], cles: [] }, p = r.reparations?.youtube || {};
        envoyer({ badges: [...new Set([...u.badges, ...(p.badges || [])])].slice(0, 32), cles: [...new Set([...u.cles, ...(p.cles || [])])].slice(0, 32) });
      }).catch(() => {});
      fil();
      chrome.storage.local.get(['iphoneYT', 'marquesYT']).then(r => { iphone(r.iphoneYT); marques(r.marquesYT); }).catch(() => {});
      chrome.storage.onChanged.addListener((changes, zone) => {
        if (zone !== 'local') return;
        if (changes.reglesYT || changes.reparations) fil();
        if (changes.iphoneYT) iphone(changes.iphoneYT.newValue);
        if (changes.marquesYT) marques(changes.marquesYT.newValue);
      });
    }
    document.addEventListener('astrablocker-sante', (e) => {
      try { chrome.runtime.sendMessage({ sante: JSON.parse(String(e.detail)) }).catch(() => {}); } catch (_) { /* extension rechargée */ }
    });
  }

  // ───────── Cadres et images de pub bloqués ─────────
  chrome.runtime.onMessage.addListener((m, _s, reply) => {
    if (m && typeof m.partenaire === 'string') { if (top) reply(partner(m.partenaire)); return; }
    if (m && typeof m.avis === 'string') { if (top && avis < 2 && /^https?:\/\//.test(m.avis)) { avis++; montrerAvis(m.avis, false); } return; }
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
  const ANTI = /\bad\s?-?block|bloqueurs?\s+(de\s+|d')?(contenus?\s+)?(pub|annonce)|bloqueurs? publicitaires?|\banti-?pub|disable\s+(your\s+)?ad\b|\b(votre|ton|vos|tes)\s+bloqueurs?\b(?!\s+(de|des|d')\s*(pop|fen|appel|script))|\byour\s+(content\s+)?blocker\b(?!\s+for\s+pop)/i;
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

  // Fenêtre rangée dans une racine fantôme (composant isolé) : le navigateur ne montre que son hôte. L'extension peut la lire.
  const ombre = (el) => { try { return chrome.dom.openOrClosedShadowRoot(el); } catch (_) { return el.shadowRoot || null; } };
  const dedans = (sr) => [...sr.children].map((c) => (c.tagName === 'STYLE' || c.tagName === 'SCRIPT' ? '' : c.innerText || '')).join(' ');
  const hoteFixe = (el) => {
    const sr = el === document.body || el === document.documentElement ? null : ombre(el);
    if (!sr || sr.querySelector(PAGE)) return null;
    return [...sr.querySelectorAll('*')].slice(0, 300).some((n) => getComputedStyle(n).position === 'fixed' && covers(n, 0.1)) ? el : null;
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
      const root = fixedRoot(el) || (el.matches && el.matches('dialog[open]') ? el : null) || hoteFixe(el);
      if (!root || seen.has(root)) continue;
      seen.add(root);
      const sr = ombre(root) || (el !== root && ombre(el));
      const text = ((root.innerText || '') + (sr ? ' ' + dedans(sr) : '')).trim().slice(0, 4000);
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
    // Texte de la page laissé flou ou impossible à toucher derrière la fenêtre : rendu lisible.
    let rang = document.body ? [document.body] : [], n = 0;
    for (let i = 0; i < 5 && rang.length; i++) {
      const suite = [];
      for (const el of rang) {
        if (++n > 400) return;
        const cs = getComputedStyle(el);
        if (/blur\(/.test(cs.filter) && covers(el, 0.2) && (el.textContent || '').length > 200) {
          for (const [p, v] of [['filter', 'none'], ['user-select', 'auto'], ['pointer-events', 'auto']]) el.style.setProperty(p, v, 'important');
        }
        suite.push(...el.children);
      }
      rang = suite;
    }
  };

  // Onglet caché : rien à y voir, le tour est fait dès qu'il est regardé. Page lourde : tours espacés selon ce qu'ils coûtent.
  let queued = false, du = false, pause = 800;
  const tour = () => {
    if (document.hidden) { du = true; return; }
    const t = performance.now();
    try { scan(); unlock(); } catch (_) { /* rien */ }
    pause = Math.min(3000, Math.max(800, (performance.now() - t) * 100));
  };
  const later = () => {
    if (queued || du) return;
    queued = true;
    setTimeout(() => { queued = false; tour(); }, pause);
  };
  document.addEventListener('visibilitychange', () => { if (du && !document.hidden) { du = false; tour(); } });
  const start = () => {
    later();
    new MutationObserver(later).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['class', 'style', 'open'] });
  };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, { once: true });
  else start();
})();
