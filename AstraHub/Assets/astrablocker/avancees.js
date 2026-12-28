// AstraBlocker — règles avancées des listes publiques (chargé par le service de fond). Coupées d'office, à activer dans le panneau.
// Certaines pubs et certains murs ne sont ni un domaine ni un emplacement : il faut neutraliser un petit bout du script du site.
// Les listes d'uBlock Origin décrivent ces cas site par site : « rends cette variable fausse », « arrête le script qui lit ce nom ».
// AstraBlocker lit ces descriptions et les applique avec ses propres fonctions, écrites ici. Une liste ne peut que choisir
// une fonction et ses réglages : les règles qui apporteraient du code à exécuter ou à réécrire sont laissées de côté.
// Rien n'est ajouté à un site qui n'a pas de règle à son nom.
'use strict';
const AVANCEES_NOMS = (() => {
  const m = {};
  const n = (vrai, ...autres) => { for (const a of [vrai, ...autres]) m[a] = vrai; };
  n('set-constant', 'set');
  n('abort-on-property-read', 'aopr');
  n('abort-on-property-write', 'aopw');
  n('abort-current-script', 'acs', 'acis', 'abort-current-inline-script');
  n('abort-on-stack-trace', 'aost');
  n('prevent-setTimeout', 'nostif', 'no-setTimeout-if', 'setTimeout-defuser');
  n('prevent-setInterval', 'nosiif', 'no-setInterval-if', 'setInterval-defuser');
  n('adjust-setTimeout', 'nano-stb', 'nano-setTimeout-booster');
  n('adjust-setInterval', 'nano-sib', 'nano-setInterval-booster');
  n('prevent-requestAnimationFrame', 'norafif', 'no-requestAnimationFrame-if');
  n('prevent-addEventListener', 'aeld', 'addEventListener-defuser');
  n('prevent-fetch', 'no-fetch-if');
  n('prevent-xhr', 'no-xhr-if');
  n('json-prune');
  n('json-prune-fetch-response');
  n('json-prune-xhr-response');
  n('noeval-if', 'prevent-eval-if');
  n('noeval');
  n('nowebrtc');
  n('remove-attr', 'ra');
  n('remove-class', 'rc');
  n('remove-node-text', 'rmnt');
  n('set-cookie');
  n('remove-cookie', 'cookie-remover');
  n('set-local-storage-item');
  n('set-session-storage-item');
  return m;
})();
// « nom, a, 'b, c' » -> [nom, a, « b, c »]
const argumentsDe = (texte) => {
  const r = [];
  let i = 0;
  while (i <= texte.length) {
    while (texte[i] === ' ') i++;
    const g = texte[i];
    let x = '';
    const j = /['"`]/.test(g || '') ? texte.indexOf(g, i + 1) : -1;
    if (j > 0 && /^\s*(,|$)/.test(texte.slice(j + 1))) { x = texte.slice(i + 1, j); i = texte.indexOf(',', j); if (i < 0) i = texte.length; } else {
      while (i < texte.length && texte[i] !== ',') { if (texte[i] === '\\' && texte[i + 1] === ',') i++; x += texte[i++]; }
      x = x.trim();
    }
    r.push(x);
    i++;
  }
  return r;
};
const PROC = /^(.*?):(has-text|upward|remove|remove-attr|remove-class|style|matches-path)\(((?:[^()\\]|\\.|\((?:[^()\\]|\\.)*\))*)\)/;
// « sel:has-text(x):upward(2) » -> [sel, [op, arg]…] ; null si une étape n'est pas connue.
const etapesDe = (sel) => {
  const m = PROC.exec(sel);
  if (!m) return null;
  const e = [m[1].trim() || '*'];
  let reste = sel.slice(m[1].length);
  while (reste) {
    const x = PROC.exec(reste);
    if (x && x[1] === '') { e.push([x[2], x[3]]); reste = reste.slice(x[0].length); continue; }
    if (/^[\s>+~.#\[:a-z*]/i.test(reste)) { // suite en CSS après une étape
      const i = reste.search(/:(has-text|upward|remove|remove-attr|remove-class|style|matches-path)\(/);
      e.push(['css', i < 0 ? reste : reste.slice(0, i)]);
      reste = i < 0 ? '' : reste.slice(i);
      continue;
    }
    return null;
  }
  return e;
};
const compilerAvancees = async (textes) => {
  const HOTE = /^(?=.{3,253}$)(?:[a-z0-9_](?:[a-z0-9_-]{0,61}[a-z0-9_])?\.)+(?:[a-z0-9-]{2,63}|\*)$/;
  const HOTE_COURT = /^[a-z0-9-]{2,63}\.\*$/;
  const m = new Map();
  let nb = 0, n = 0;
  const ranger = (h, k, v) => { let e = m.get(h); if (!e) m.set(h, (e = { s: [], x: [], p: [], y: [] })); e[k].push(v); };
  for (const texte of textes) for (let l of texte.split('\n')) {
    if (!(++n % 300)) await souffler();
    const i = l.search(/#@?#/);
    if (i < 1 || l[0] === '!') continue;
    l = l.trim();
    const exc = l[i + 1] === '@', corps = l.slice(i + (exc ? 3 : 2));
    let genre = '', val = null;
    const js = /^\+js\((.*)\)$/.exec(corps);
    if (js) {
      if (js[1].length > 1500) continue;
      const a = argumentsDe(js[1]);
      a[0] = a[0].replace(/\.js$/, '');
      if (exc) { genre = 'x'; val = js[1].trim() ? JSON.stringify([AVANCEES_NOMS[a[0]] || a[0], ...a.slice(1)]) : ''; } else {
        if (!Object.hasOwn(AVANCEES_NOMS, a[0])) continue;
        genre = 's'; val = [AVANCEES_NOMS[a[0]], ...a.slice(1)];
      }
    } else if (/:(has-text|upward|remove|remove-attr|remove-class|style|matches-path)\(/.test(corps) && !exc) {
      if (corps[0] === '^' || corps.length > 600 || /:(others|xpath|matches-css|matches-attr|matches-media|watch-attr|min-text-length|matches-prop|shadow)[-a-z]*\(/.test(corps)) continue;
      const st = /^([^{}]+):style\(([^{}<>@;\\]*(?:;[^{}<>@\\]*)*)\)$/.exec(corps);
      if (st && !PROC.exec(st[1])) { if (/url\s*\(|expression|import/i.test(st[2])) continue; genre = 'y'; val = [st[1], st[2]]; } else { val = etapesDe(corps); if (!val) continue; genre = 'p'; }
    } else continue;
    const ou = l.slice(0, i).toLowerCase().split(',').map((h) => h.trim());
    const sauf = ou.filter((h) => h[0] === '~').map((h) => h.slice(1));
    for (const h of ou) {
      if (h[0] === '~' || !(HOTE.test(h) || HOTE_COURT.test(h)) || /(^|\.)(youtube(-nocookie)?\.(com|\*)|twitch\.tv)$/.test(h)) continue;
      ranger(h, genre, val);
      if (genre !== 'x') nb++;
    }
    if (genre === 's') for (const h of sauf) if (HOTE.test(h)) ranger(h, 'x', JSON.stringify(val));
  }
  return { m, nb };
};
// Règles d'un hôte : les siennes et celles de ses parents, sans les exceptions.
const reunirAvancees = (l) => {
  const e = l.filter(Boolean), x = new Set(e.flatMap((r) => r.x));
  if (!e.length) return null;
  const s = [...new Map(e.flatMap((r) => r.s).map((v) => [JSON.stringify(v), v])).entries()].filter(([k]) => !x.has(k)).map(([, v]) => v);
  return { s: x.has('') ? [] : s, p: e.flatMap((r) => r.p).slice(0, 80), y: e.flatMap((r) => r.y).slice(0, 80) };
};

// ───────── Dans la page ─────────
// Envoyée telle quelle dans la page, avant ses scripts : ne doit rien utiliser d'extérieur à elle-même.
function jouerAvancees(regles) {
  const marque = Symbol.for('astra-avancees');
  if (window[marque]) return;
  Object.defineProperty(window, marque, { value: true });
  const CODE = 'astra' + Math.random().toString(36).slice(2);
  const arret = () => { throw new ReferenceError(CODE); };
  window.addEventListener('error', (e) => { if (String(e.message).includes(CODE)) { e.stopImmediatePropagation(); e.preventDefault(); } }, true);
  // Motif d'une règle : vide (tout), « /expression/ » ou texte simple ; « ! » devant : l'inverse.
  const motif = (t) => {
    t = t || '';
    const non = t[0] === '!';
    if (non) t = t.slice(1);
    let f;
    if (!t || t === '*') f = () => true;
    else {
      const m = /^\/(.+)\/([imsu]*)$/.exec(t);
      if (m) { let r; try { r = new RegExp(m[1], m[2]); } catch (_) { return () => false; } f = (x) => r.test(x); } else f = (x) => String(x).includes(t);
    }
    return non ? (x) => !f(x) : f;
  };
  const VALEURS = { undefined, false: false, true: true, null: null, "''": '', '': '', '[]': () => [], '{}': () => ({}), noopFunc: () => function () {}, trueFunc: () => function () { return true; },
    falseFunc: () => function () { return false; }, noopPromiseResolve: () => function () { return Promise.resolve(new Response()); }, noopPromiseReject: () => function () { return Promise.reject(); },
    noopCallbackFunc: () => function () { return function () {}; }, throwFunc: () => function () { throw ''; }, emptyArr: () => [], emptyObj: () => ({}), yes: 'yes', no: 'no', on: 'on', off: 'off' };
  const valeur = (t) => {
    if (Object.hasOwn(VALEURS, t)) { const v = VALEURS[t]; return { v: typeof v === 'function' ? v() : v }; }
    if (/^-?\d{1,5}(\.\d+)?$/.test(t)) return { v: Number(t) };
    return null;
  };
  // Suit une chaîne « a.b.c » même si « a » n'existe pas encore, puis pose la dernière propriété.
  const suivre = (racine, chaine, poser) => {
    const i = chaine.indexOf('.');
    if (i < 0) { poser(racine, chaine); return; }
    const k = chaine.slice(0, i), suite = chaine.slice(i + 1);
    const objet = (v) => v !== null && (typeof v === 'object' || typeof v === 'function');
    let v;
    try { v = racine[k]; } catch (_) { return; }
    if (objet(v)) { suivre(v, suite, poser); return; }
    const d = Object.getOwnPropertyDescriptor(racine, k);
    if (d && !d.configurable) return;
    try {
      Object.defineProperty(racine, k, { configurable: true, enumerable: true, get: () => v, set: (x) => { v = x; if (objet(x)) suivre(x, suite, poser); } });
    } catch (_) { /* propriété verrouillée */ }
  };
  const F = {
    'set-constant': (chaine, brut) => {
      const c = valeur(brut);
      if (!c || !chaine) return;
      suivre(window, chaine, (o, k) => {
        const d = Object.getOwnPropertyDescriptor(o, k);
        if (d && !d.configurable) { if (d.writable) o[k] = c.v; return; }
        const avant = d && 'value' in d ? d.value : undefined;
        if (avant !== undefined && avant !== null && c.v !== undefined && c.v !== null && typeof avant !== typeof c.v) return;
        try { Object.defineProperty(o, k, { configurable: false, enumerable: d ? d.enumerable : true, get: () => c.v, set: () => {} }); } catch (_) { /* verrouillée */ }
      });
    },
    'abort-on-property-read': (chaine) => suivre(window, chaine, (o, k) => {
      const d = Object.getOwnPropertyDescriptor(o, k);
      if (d && !d.configurable) return;
      try { Object.defineProperty(o, k, { configurable: false, get: arret, set: () => {} }); } catch (_) { /* verrouillée */ }
    }),
    'abort-on-property-write': (chaine) => suivre(window, chaine, (o, k) => {
      const d = Object.getOwnPropertyDescriptor(o, k);
      if (d && !d.configurable) return;
      const v = d && 'value' in d ? d.value : undefined;
      try { Object.defineProperty(o, k, { configurable: false, get: () => v, set: arret }); } catch (_) { /* verrouillée */ }
    }),
    'abort-current-script': (chaine, texte, source) => {
      const t = motif(texte), src = source ? motif(source) : null;
      suivre(window, chaine, (o, k) => {
        const d = Object.getOwnPropertyDescriptor(o, k) || Object.getOwnPropertyDescriptor(Object.getPrototypeOf(o) || {}, k);
        if (d && !d.configurable) return;
        let v = d && 'value' in d ? d.value : undefined;
        const voir = () => {
          const s = document.currentScript;
          if (!(s instanceof HTMLScriptElement)) return;
          if (src && !src(s.src)) return;
          if (t(s.textContent || '')) arret();
        };
        try {
          Object.defineProperty(o, k, { configurable: true, enumerable: d ? d.enumerable : true,
            get() { voir(); return d && d.get ? d.get.call(o) : v; }, set(x) { voir(); if (d && d.set) d.set.call(o, x); else v = x; } });
        } catch (_) { /* verrouillée */ }
      });
    },
    'abort-on-stack-trace': (chaine, texte) => {
      const t = motif(texte);
      suivre(window, chaine, (o, k) => {
        const d = Object.getOwnPropertyDescriptor(o, k);
        if (d && !d.configurable) return;
        let v = d && 'value' in d ? d.value : d ? undefined : o[k];
        const voir = () => { if (t(String(new Error().stack).split('\n').slice(3).join('\n') + (document.currentScript && !document.currentScript.src ? '\ninlineScript' : ''))) arret(); };
        try { Object.defineProperty(o, k, { configurable: true, get() { voir(); return d && d.get ? d.get.call(o) : v; }, set(x) { voir(); if (d && d.set) d.set.call(o, x); else v = x; } }); } catch (_) { /* verrouillée */ }
      });
    },

  };
  // Une fonction du navigateur remplacée garde son nom, sa longueur et son texte d'origine : le site ne voit pas de différence.
  const textes = new WeakMap(), versTexte = Function.prototype.toString;
  const remplacer = (o, k, fait) => {
    const vrai = o && o[k];
    if (typeof vrai !== 'function') return;
    const p = new Proxy(vrai, { apply: (f, moi, a) => fait(f, moi, a) });
    textes.set(p, vrai);
    try { o[k] = p; } catch (_) { /* verrouillée */ }
  };
  if (regles.some((r) => /^(prevent|adjust|json|noeval)/.test(r[0]))) {
    const p = new Proxy(versTexte, { apply: (f, moi, a) => Reflect.apply(f, textes.get(moi) || moi, a) });
    textes.set(p, versTexte);
    Function.prototype.toString = p;
  }
  const minuteur = (nom) => (texte, delai) => {
    const t = motif(texte), dNon = (delai || '')[0] === '!', dVal = delai ? Number(delai.replace('!', '')) : NaN;
    remplacer(window, nom, (f, moi, a) => {
      const bon = t(typeof a[0] === 'function' ? versTexte.call(textes.get(a[0]) || a[0]) : String(a[0])) && (Number.isNaN(dVal) || (Number(a[1] || 0) === dVal) !== dNon);
      return Reflect.apply(f, moi, bon ? [() => {}, ...a.slice(1)] : a);
    });
  };
  F['prevent-setTimeout'] = minuteur('setTimeout');
  F['prevent-setInterval'] = minuteur('setInterval');
  F['prevent-requestAnimationFrame'] = minuteur('requestAnimationFrame');
  const accelerer = (nom) => (texte, delai, facteur) => {
    const t = motif(texte), d = delai === '*' ? null : Number(delai) || 1000, x = Math.min(50, Math.max(0.02, Number(facteur) || 0.05));
    remplacer(window, nom, (f, moi, a) => {
      if ((d === null || Number(a[1]) === d) && t(typeof a[0] === 'function' ? versTexte.call(a[0]) : String(a[0]))) a = [a[0], a[1] * x, ...a.slice(2)];
      return Reflect.apply(f, moi, a);
    });
  };
  F['adjust-setTimeout'] = accelerer('setTimeout');
  F['adjust-setInterval'] = accelerer('setInterval');
  F['prevent-addEventListener'] = (type, texte) => {
    const t = motif(type), c = motif(texte);
    remplacer(EventTarget.prototype, 'addEventListener', (f, moi, a) => {
      const g = a[1], s = typeof g === 'function' ? versTexte.call(textes.get(g) || g) : g && typeof g.handleEvent === 'function' ? versTexte.call(g.handleEvent) : String(g);
      if (t(String(a[0])) && c(s)) return undefined;
      return Reflect.apply(f, moi, a);
    });
  };
  // « url:x method:POST » ou simple motif d'adresse.
  const requete = (t) => {
    const l = (t || '').split(/\s+(?=[a-z]+:)/).filter(Boolean).map((x) => { const m = /^(url|method|mode|credentials|body|cache|referrer|redirect):(.*)$/.exec(x); return m ? [m[1], motif(m[2])] : ['url', motif(x)]; });
    return (r) => l.every(([k, m]) => m(String(r[k] ?? '')));
  };
  F['prevent-fetch'] = (texte, corps) => {
    const bon = requete(texte), vide = corps === 'emptyObj' ? '{}' : corps === 'emptyArr' ? '[]' : '';
    if (!texte) return;
    remplacer(window, 'fetch', (f, moi, a) => {
      const q = a[0] instanceof Request ? a[0] : null, o = a[1] || {};
      if (!bon({ url: q ? q.url : String(a[0]), method: o.method || (q && q.method) || 'GET', mode: o.mode, credentials: o.credentials, body: o.body })) return Reflect.apply(f, moi, a);
      const r = new Response(vide, { status: 200, statusText: 'OK' });
      try { Object.defineProperty(r, 'url', { value: q ? q.url : new URL(String(a[0]), location.href).href }); } catch (_) { /* adresse illisible */ }
      return Promise.resolve(r);
    });
  };
  const xhrs = new WeakMap();
  const surXhr = (bon, faire) => {
    remplacer(XMLHttpRequest.prototype, 'open', (f, moi, a) => {
      if (bon({ method: a[0], url: String(a[1]) })) xhrs.set(moi, [...(xhrs.get(moi) || []), faire]);
      return Reflect.apply(f, moi, a);
    });
  };
  F['prevent-xhr'] = (texte) => {
    if (!texte) return;
    const moi = {};
    surXhr(requete(texte), moi);
    remplacer(XMLHttpRequest.prototype, 'send', (f, x, a) => {
      if (!(xhrs.get(x) || []).includes(moi)) return Reflect.apply(f, x, a);
      const rep = x.responseType === 'json' ? {} : x.responseType === 'arraybuffer' ? new ArrayBuffer(0) : x.responseType === 'blob' ? new Blob([]) : '';
      for (const [k, v] of [['readyState', 4], ['status', 200], ['statusText', 'OK'], ['response', rep], ['responseText', '']]) Object.defineProperty(x, k, { configurable: true, value: v });
      setTimeout(() => { for (const e of ['readystatechange', 'load', 'loadend']) x.dispatchEvent(new Event(e)); }, 1);
      return undefined;
    });
  };
  // Retire « a.b », « [].x » (chaque élément) ou « *.x » (chaque valeur) d'une réponse, si elle contient les propriétés exigées.
  const elaguer = (o, chemin, voir) => {
    const p = chemin.split('.');
    const aller = (x, i) => {
      if (x === null || typeof x !== 'object') return false;
      const k = p[i];
      if (k === '[]' || k === '*' || k === '{}') { let r = false; for (const y of Object.values(x)) r = aller(y, i + 1) || r; return r; }
      if (k === '[-]') return false;
      if (!Object.hasOwn(x, k)) return false;
      if (i === p.length - 1) { if (!voir) delete x[k]; return true; }
      return aller(x[k], i + 1);
    };
    return aller(o, 0);
  };
  const nettoyer = (retirer, exiger) => {
    const r = (retirer || '').split(/\s+/).filter(Boolean), e = (exiger || '').split(/\s+/).filter(Boolean);
    return (o) => { if (o && typeof o === 'object' && r.length && e.every((x) => elaguer(o, x, true))) for (const x of r) elaguer(o, x); return o; };
  };
  F['json-prune'] = (retirer, exiger) => {
    const n = nettoyer(retirer, exiger);
    remplacer(JSON, 'parse', (f, moi, a) => n(Reflect.apply(f, moi, a)));
    remplacer(Response.prototype, 'json', (f, moi, a) => Reflect.apply(f, moi, a).then(n));
  };
  // Réglages nommés de la suite d'une règle : « propsToMatch, url:x ».
  const pourAdresse = (reste) => { const i = reste.indexOf('propsToMatch'); return requete(i >= 0 ? reste[i + 1] : ''); };
  F['json-prune-fetch-response'] = (retirer, exiger, ...reste) => {
    const n = nettoyer(retirer, exiger), bon = pourAdresse(reste);
    remplacer(window, 'fetch', (f, moi, a) => {
      const p = Reflect.apply(f, moi, a), u = a[0] instanceof Request ? a[0].url : String(a[0]);
      if (!bon({ url: u, method: (a[1] && a[1].method) || 'GET' })) return p;
      return p.then((r) => r.clone().json().then((o) => {
        const s = new Response(JSON.stringify(n(o)), { status: r.status, statusText: r.statusText, headers: r.headers });
        Object.defineProperty(s, 'url', { value: r.url });
        return s;
      }, () => r));
    });
  };
  F['json-prune-xhr-response'] = (retirer, exiger, ...reste) => {
    const n = nettoyer(retirer, exiger), moi = {};
    surXhr(pourAdresse(reste), moi);
    for (const k of ['response', 'responseText']) {
      const d = Object.getOwnPropertyDescriptor(XMLHttpRequest.prototype, k);
      if (!d) continue;
      Object.defineProperty(XMLHttpRequest.prototype, k, { ...d, get() {
        const v = d.get.call(this);
        if (this.readyState !== 4 || !(xhrs.get(this) || []).includes(moi)) return v;
        if (v && typeof v === 'object') return this.responseType === 'json' ? n(v) : v;
        try { return JSON.stringify(n(JSON.parse(v))); } catch (_) { return v; }
      } });
    }
  };
  F['noeval-if'] = (texte) => { const t = motif(texte); remplacer(window, 'eval', (f, moi, a) => (t(String(a[0])) ? undefined : Reflect.apply(f, moi, a))); };
  F.noeval = () => remplacer(window, 'eval', () => undefined);
  F.nowebrtc = () => { for (const k of ['RTCPeerConnection', 'webkitRTCPeerConnection']) if (window[k]) window[k] = function () { return { close() {}, createDataChannel() {}, createOffer() {}, setRemoteDescription() {}, addEventListener() {} }; }; };
  // Page qui change : le travail est refait au plus une fois par image affichée.
  const surveiller = (faire, rester) => {
    let du = false;
    const tour = () => { du = false; try { faire(); } catch (_) { /* sélecteur refusé */ } };
    const partir = () => {
      tour();
      const o = new MutationObserver(() => { if (!du) { du = true; requestAnimationFrame(tour); } });
      o.observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });
      if (!rester) setTimeout(() => o.disconnect(), 20000);
    };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', partir, { once: true }); else partir();
  };
  F['remove-attr'] = (noms, sel, quand) => {
    const l = noms.split(/\s*\|\s*/).filter(Boolean), s = sel || l.map((n) => `[${CSS.escape(n)}]`).join();
    surveiller(() => { for (const e of document.querySelectorAll(s)) for (const n of l) e.removeAttribute(n); }, /stay/.test(quand || ''));
  };
  F['remove-class'] = (noms, sel, quand) => {
    const l = noms.split(/\s*\|\s*/).filter(Boolean), s = sel || l.map((n) => '.' + CSS.escape(n)).join();
    surveiller(() => { for (const e of document.querySelectorAll(s)) e.classList.remove(...l); }, /stay/.test(quand || ''));
  };
  // Script ou texte de la page retiré à son arrivée s'il contient le motif.
  F['remove-node-text'] = (nom, texte) => {
    const n = motif(nom[0] === '/' ? nom : `/^(?:${nom})$/i`), t = motif(texte);
    const voir = (x) => { if (x.nodeType !== 1 && x.nodeType !== 3) return; if (n(x.nodeName) && x.textContent && t(x.textContent)) x.textContent = ''; };
    const o = new MutationObserver((l) => { for (const r of l) for (const x of r.addedNodes) { voir(x); if (x.nodeType === 1 && x.firstElementChild) for (const y of x.querySelectorAll('*')) voir(y); } });
    o.observe(document, { childList: true, subtree: true });
    if (document.documentElement) for (const y of document.querySelectorAll('*')) voir(y);
    document.addEventListener('DOMContentLoaded', () => setTimeout(() => o.disconnect(), 3000), { once: true });
  };
  // Témoins (« pub déjà vue », « choix fait ») : seulement des valeurs anodines.
  const ANODIN = /^(true|false|yes|no|y|n|ok|on|off|accept(ed)?|reject(ed)?|deny|denied|allow(ed)?|disallow(ed)?|enable(d)?|disable(d)?|necessary|required|essential|nonessential|hide|hidden|closed?|dismiss(ed)?|0|1|\d{1,5})$/i;
  F['set-cookie'] = (k, v, chemin) => { if (ANODIN.test(v || '') && /^[^=;\s]+$/.test(k)) document.cookie = `${k}=${v}; path=${chemin === '' || chemin === undefined ? '/' : chemin === 'none' ? '' : '/'}; max-age=31536000`; };
  F['remove-cookie'] = (texte) => {
    const t = motif(texte);
    const faire = () => { for (const c of document.cookie.split(/;\s*/)) { const k = c.split('=')[0]; if (!k || !t(k)) continue; const p = location.hostname.split('.'); for (const d of ['', ...p.map((_, i) => p.slice(i).join('.'))]) document.cookie = `${k}=; path=/; expires=Thu, 01 Jan 1970 00:00:00 GMT${d ? '; domain=' + d : ''}`; } };
    faire();
    window.addEventListener('beforeunload', faire);
  };
  const ranger = (o) => (k, v) => { if (v === '$remove$') o.removeItem(k); else if (ANODIN.test(v || '') || /^(''|\[\]|\{\}|null|undefined|)$/.test(v || '')) o.setItem(k, v === "''" ? '' : v); };
  F['set-local-storage-item'] = (k, v) => ranger(localStorage)(k, v);
  F['set-session-storage-item'] = (k, v) => ranger(sessionStorage)(k, v);
  for (const [nom, ...a] of regles) if (Object.hasOwn(F, nom) && F[nom]) try { F[nom](...a); } catch (_) { /* une règle ratée ne gêne pas les autres */ }
}

// Masquages que le CSS ne sait pas exprimer : « le bloc dont le texte dit Sponsorisé », « deux niveaux plus haut ».
function jouerMasquages(regles) {
  if (window.__astraMasquages) return;
  window.__astraMasquages = true;
  const motif = (t) => { const m = /^\/(.+)\/([imsu]*)$/.exec(t); if (m) { try { const r = new RegExp(m[1], m[2]); return (x) => r.test(x); } catch (_) { return () => false; } } return (x) => x.includes(t); };
  const pret = regles.map(([sel, ...e]) => [sel, e.map(([o, a]) => [o, o === 'has-text' || o === 'matches-path' ? motif(a) : a])]);
  const fait = new WeakSet();
  const tour = () => {
    for (const [sel, etapes] of pret) {
      let l, agi = false;
      try { l = [...document.querySelectorAll(sel)].slice(0, 2000); } catch (_) { continue; }
      for (const [o, a] of etapes) {
        if (!l.length) break;
        if (o === 'has-text') l = l.filter((x) => a(x.textContent || ''));
        else if (o === 'matches-path') l = a(location.pathname + location.search) ? l : [];
        else if (o === 'upward') l = l.map((x) => { if (/^\d+$/.test(a)) { let y = x; for (let i = 0; i < +a && y; i++) y = y.parentElement; return y; } try { return x.parentElement && x.parentElement.closest(a); } catch (_) { return null; } });
        else if (o === 'css') l = l.flatMap((x) => { try { return [...x.querySelectorAll(':scope' + a)]; } catch (_) { return []; } });
        else if (o === 'remove') { for (const x of l) if (x !== document.body && x !== document.documentElement) x.remove(); agi = true; }
        else if (o === 'remove-attr') { for (const x of l) x.removeAttribute(a); agi = true; }
        else if (o === 'remove-class') { for (const x of l) x.classList.remove(a); agi = true; }
        else if (o === 'style') { if (!/url\s*\(/i.test(a)) for (const x of l) if (!fait.has(x)) { fait.add(x); x.style.cssText += ';' + a; } agi = true; }
        l = l.filter(Boolean);
      }
      if (!agi) for (const x of l) if (x !== document.body && x !== document.documentElement) x.style.setProperty('display', 'none', 'important');
    }
  };
  let du = false, pause = 150;
  const plusTard = () => { if (du) return; du = true; setTimeout(() => { du = false; if (document.hidden) { document.addEventListener('visibilitychange', plusTard, { once: true }); return; } const t = performance.now(); tour(); pause = Math.min(3000, Math.max(150, (performance.now() - t) * 50)); }, pause); };
  tour();
  new MutationObserver(plusTard).observe(document.documentElement, { childList: true, subtree: true });
}
if (typeof module === 'object') module.exports = { compilerAvancees, reunirAvancees, argumentsDe, etapesDe, jouerAvancees };
