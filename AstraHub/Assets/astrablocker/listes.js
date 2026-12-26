// AstraBlocker — listes publiques (chargé par le service de fond).
// Les régies et les traceurs changent de domaine tous les jours : AstraBlocker lit lui-même les listes que leurs auteurs
// tiennent à jour (EasyList, EasyPrivacy, Liste FR, uBlock Origin, Peter Lowe, HaGeZi, OISD, AdGuard), une fois par jour, et les traduit en règles du
// navigateur : domaines, adresses précises, exceptions qui évitent de casser un site, et emplacements vides à masquer.
// Ce sont des données : aucun code n'est chargé. Rien n'est envoyé (ni page visitée, ni compte) ; sans réseau, les
// dernières listes reçues restent actives. YouTube garde son propre traitement (page.js) : ses règles sont ignorées.
'use strict';
const LISTES_PUB = [
  { nom: 'EasyList', url: 'https://easylist.to/easylist/easylist.txt', regies: true },
  { nom: 'EasyPrivacy', url: 'https://easylist.to/easylist/easyprivacy.txt' },
  { nom: 'Liste FR', url: 'https://easylist-downloads.adblockplus.org/liste_fr.txt', regies: true },
  { nom: 'Anti murs', url: 'https://easylist-downloads.adblockplus.org/antiadblockfilters.txt' }, // fenêtres « désactivez votre bloqueur »
  { nom: 'uBlock filters', url: 'https://ublockorigin.github.io/uAssets/filters/filters.min.txt', regies: true },
  { nom: 'uBlock privacy', url: 'https://ublockorigin.github.io/uAssets/filters/privacy.min.txt' },
  { nom: 'Peter Lowe', url: 'https://pgl.yoyo.org/adservers/serverlist.php?hostformat=adblockplus&showintro=1&mimetype=plaintext', regies: true },
  { nom: 'uBlock quick fixes', url: 'https://ublockorigin.github.io/uAssets/filters/quick-fixes.min.txt', regies: true },
  // Grandes listes de domaines. Un site entier n'est bloqué que quand un autre l'appelle : l'ouvrir marche toujours. Un sous-domaine
  // cité à part (track.site.fr) est un pisteur déguisé en morceau du site : bloqué même chez lui.
  { nom: 'HaGeZi Pro', url: 'https://raw.githubusercontent.com/hagezi/dns-blocklists/main/adblock/pro.txt', secours: 'https://gitlab.com/hagezi/mirror/-/raw/main/dns-blocklists/adblock/pro.txt', domaines: true },
  { nom: 'HaGeZi pop-ups', url: 'https://raw.githubusercontent.com/hagezi/dns-blocklists/main/adblock/popupads.txt', secours: 'https://gitlab.com/hagezi/mirror/-/raw/main/dns-blocklists/adblock/popupads.txt', domaines: true, regies: true },
  { nom: 'OISD', url: 'https://big.oisd.nl', domaines: true },
  { nom: 'AdGuard DNS', url: 'https://adguardteam.github.io/AdGuardSDNSFilter/Filters/filter.txt', domaines: true },
  { nom: 'AdGuard CNAME', url: 'https://raw.githubusercontent.com/AdguardTeam/cname-trackers/master/data/combined_disguised_trackers.txt', domaines: true },
  { nom: 'uBlock unbreak', url: 'https://ublockorigin.github.io/uAssets/filters/unbreak.min.txt' },
];
const LISTES_BASE = 100000; // numéros de règles réservés aux listes publiques
const LISTES_EXC = 1100000; // à partir d'ici : leurs exceptions, qui laissent passer (signalées par le navigateur comme les autres règles)

// ───────── Traduction ─────────
const compilerListes = (() => {
  const TYPES = { script: 'script', image: 'image', stylesheet: 'stylesheet', css: 'stylesheet', font: 'font', media: 'media', object: 'object',
    xmlhttprequest: 'xmlhttprequest', xhr: 'xmlhttprequest', subdocument: 'sub_frame', frame: 'sub_frame', websocket: 'websocket', ping: 'ping', beacon: 'ping', other: 'other' };
  const HOTE = /^(?=.{3,253}$)(?:[a-z0-9_](?:[a-z0-9_-]{0,61}[a-z0-9_])?\.)+[a-z0-9-]{2,63}$/;
  const YT = /(^|[|./])(youtube(-nocookie)?\.com|youtubei|googlevideo\.com|ytimg\.com|youtu\.be)/;
  const CACHER = /^(generichide|ghide|elemhide|ehide|specifichide|shide)$/;
  // Sélecteurs propres aux bloqueurs (texte, remontée, scripts…) : pas du CSS, laissés de côté.
  const NON_CSS = /:(has-text|contains|-abp-|matches-|xpath|upward|nth-ancestor|remove|style|min-text-length|others|watch-attr|not\(:has-text)|\+js\(|script:inject|^\^|[{}]|\/\*/;

  // Hébergeurs où chacun a son site : jamais bloqués en entier par une liste de domaines.
  const PARTAGES = new Set(['mybluehost.me', 'temporary.site', 'duckdns.org', 'github.io', 'gitlab.io', 'pages.dev', 'workers.dev', 'web.app',
    'firebaseapp.com', 'netlify.app', 'vercel.app', 'herokuapp.com', 'blogspot.com', 'wordpress.com', 'cloudfront.net', 'amazonaws.com',
    'azureedge.net', 'windows.net', 'akamaihd.net', 'akamaized.net', 'fastly.net', 'b-cdn.net', 'r2.dev', 'no-ip.org', 'ddns.net',
    'repl.co', 'plesk.page', 'cpanel.site', 'ccwu.cc', 'us.cc', 'vicp.cc', 'cloud-ip.cc', 'ggff.net', 'website3.me', 'car.blog', 'zippyshare.com',
    'tripod.com', 'kwai.com']); // et une vraie plateforme de vidéos que ces listes prennent pour une régie

  const options = (texte) => {
    const o = { types: [], sans: [], dom: [], sansDom: [], popup: false, cacher: '' };
    for (let x of texte.split(',')) {
      x = x.trim();
      const non = x[0] === '~';
      if (non) x = x.slice(1);
      const [k, v] = x.includes('=') ? [x.slice(0, x.indexOf('=')), x.slice(x.indexOf('=') + 1)] : [x, null];
      if (v === null && TYPES[k]) (non ? o.sans : o.types).push(TYPES[k]);
      else if (v === null && /^(third-party|3p)$/.test(k)) o.partie = non ? 'firstParty' : 'thirdParty';
      else if (v === null && /^(first-party|1p)$/.test(k)) o.partie = non ? 'thirdParty' : 'firstParty';
      else if ((k === 'domain' || k === 'from') && v && !non) {
        for (const d of v.split('|')) {
          const nd = d[0] === '~', h = (nd ? d.slice(1) : d).toLowerCase();
          if (HOTE.test(h)) (nd ? o.sansDom : o.dom).push(h);
          else if (nd) return null; // exception que le navigateur ne sait pas exprimer : la règle serait trop large
          else o.perdu = true;
        }
      } else if (v === null && /^popups?$|^popunder$/.test(k)) o.popup = !non;
      else if (v === null && k === 'match-case') o.casse = true;
      else if (v === null && k === 'important') o.important = true;
      else if (v === null && k === 'all') o.popup = true;
      else if (v === null && k === 'badfilter') o.annule = true;
      else if (v === null && CACHER.test(k)) o.cacher = k;
      else return null; // option inconnue : règle ignorée plutôt que mal traduite
    }
    if (o.perdu && !o.dom.length) return null;
    return o;
  };

  return (listes, max) => {
    const simples = new Map(); // mêmes options -> domaines
    const fines = [], permises = [];
    const regies = new Set();
    const precis = {}, sauf = {}, jetons = new Set(), sansJeton = new Set(), sansGen = new Set(), sansTout = new Set();
    const annulees = new Set();
    for (const { texte } of listes) for (const l of texte.split('\n')) if (/[$,]badfilter\s*$/.test(l)) annulees.add(l.trim().replace(/[$,]badfilter$/, ''));
    const ranger = (o, h, v) => { (o[h] || (o[h] = [])).push(v); };

    const masque = (l, i, exc) => {
      const sel = l.slice(i + (exc ? 3 : 2)).trim(), ou = l.slice(0, i);
      if (!sel || sel.length > 400 || NON_CSS.test(sel)) return;
      if (!ou) {
        if (/^[.#][A-Za-z_-][\w-]*$/.test(sel)) (exc ? sansJeton : jetons).add(sel);
        return;
      }
      for (let h of ou.split(',')) {
        h = h.trim().toLowerCase();
        const non = h[0] === '~';
        if (non) h = h.slice(1);
        if (!(HOTE.test(h) || /^[a-z0-9-]{2,63}(\.[a-z0-9-]+)*\.\*$/.test(h)) || YT.test(h)) continue;
        ranger(exc || non ? sauf : precis, h, sel);
      }
    };

    const reseau = (l, estRegie) => {
      if (annulees.has(l)) return;
      const exc = l.startsWith('@@');
      if (exc) l = l.slice(2);
      let motif = l, o = { types: [], sans: [], dom: [], sansDom: [] };
      const i = l.lastIndexOf('$');
      if (i >= 0 && /^\$~?[a-z0-9-]+(=|,|$)/i.test(l.slice(i))) { motif = l.slice(0, i); o = options(l.slice(i + 1)); if (!o || o.annule) return; }
      if (/^\/.+\/$/.test(motif) || /[^\x21-\x7e]/.test(motif) || YT.test(motif) || o.dom.some((d) => YT.test(d))) return;
      const m = /^\|\|([a-z0-9._-]+)\^?$/i.exec(motif), hote = m && HOTE.test(m[1].toLowerCase()) && (motif.endsWith('^') || o.dom.length) ? m[1].toLowerCase() : '';
      if (o.cacher) { if (exc && hote) (/^g/.test(o.cacher) ? sansGen : sansTout).add(hote); return; }
      if (!exc && hote && !o.dom.length && !o.sansDom.length && (estRegie || o.popup) && (o.popup || (!o.types.length && !o.partie))) regies.add(hote);
      if (o.popup && !o.types.length && !/[$,]all\b/.test(l)) return; // règle « pop-up » seulement
      const c = {};
      if (o.partie) c.domainType = o.partie;
      if (o.types.length) c.resourceTypes = [...new Set(o.types)].sort();
      else if (o.sans.length) c.excludedResourceTypes = [...new Set([...o.sans, 'main_frame'])].sort();
      if (hote && !o.dom.length && !o.sansDom.length) {
        const k = (exc ? '+' : o.important ? '!' : '-') + JSON.stringify(c);
        if (!simples.has(k)) simples.set(k, { c, exc, fort: o.important, h: new Set() });
        simples.get(k).h.add(hote);
        return;
      }
      if (hote) c.requestDomains = [hote];
      else {
        const f = motif.replace(/^\*+|\*+$/g, '');
        if (f.startsWith('||*') || /^\|*$/.test(f)) { if (f || !o.dom.length || !o.types.length) return; }
        else if (f.replace(/[|^*]/g, '').length < 4) return;
        else c.urlFilter = o.casse ? f : f.toLowerCase();
        if (o.casse) c.isUrlFilterCaseSensitive = true;
      }
      if (o.dom.length) c.initiatorDomains = [...new Set(o.dom)];
      if (o.sansDom.length) c.excludedInitiatorDomains = [...new Set(o.sansDom)];
      (exc ? permises : fines).push({ c, exc, fort: o.important });
    };

    const grandes = new Set(), graciees = new Set();
    for (const { texte, regies: r, domaines: d } of listes) {
      if (d) {
        for (const l of texte.split('\n')) {
          if (l.startsWith('@@||')) { const e = /^@@\|\|([a-z0-9._-]+)\^/.exec(l); if (e) graciees.add(e[1]); continue; }
          const h = l.startsWith('||') && l.trimEnd().endsWith('^') ? l.trim().slice(2, -1) : '';
          if (!HOTE.test(h) || YT.test('.' + h) || PARTAGES.has(h)) continue;
          grandes.add(h);
          if (r) regies.add(h);
        }
        continue;
      }
      for (let l of texte.split('\n')) {
        l = l.trim();
        if (l.length < 4 || l.length > 4000 || l[0] === '!' || l[0] === '[' || (l[0] === '#' && l[1] === ' ')) continue;
        const i = l.search(/#@?#|#@?[?$%]+#/);
        if (i >= 0) { if (l.startsWith('##', i)) masque(l, i, false); else if (l.startsWith('#@#', i)) masque(l, i, true); continue; }
        reseau(l, r);
      }
    }

    // Règles du navigateur : exceptions d'abord (jamais sacrifiées), puis domaines, puis adresses précises.
    const regles = [], vues = new Set();
    if (grandes.size) {
      // Un domaine déjà couvert (lui-même ou son parent) n'est pas répété.
      const tout = simples.get('-{}'), deja = tout ? tout.h : new Set();
      const couvert = (h) => { for (let i = h.indexOf('.'); i > 0; i = h.indexOf('.', i + 1)) { const p = h.slice(i + 1); if (deja.has(p) || grandes.has(p)) return true; } return deja.has(h); };
      const sous = (h) => {
        const p = h.split('.'), n = p.length > 2 && p[p.length - 2].length <= 3 && p[p.length - 1].length <= 2 ? 3 : 2;
        return p.length > n && !(p.length === n + 1 && p[0] === 'www') && !p.some((_, i) => PARTAGES.has(p.slice(i).join('.')));
      };
      const garder = [...grandes].filter((h) => !graciees.has(h));
      // Le parent ne couvre un sous-domaine que chez les autres sites : le sous-domaine garde sa propre règle.
      simples.set('grandes', { c: { domainType: 'thirdParty' }, h: new Set(garder.filter((h) => !sous(h) && !couvert(h))) });
      simples.set('sous', { c: {}, h: new Set(garder.filter((h) => sous(h) && !(deja.has(h) || h.split('.').some((_, i, p) => i && deja.has(p.slice(i).join('.')))))) });
    }
    let domaines = 0, laissees = 0;
    const poser = (c, exc, fort) => {
      const k = (exc ? '+' : '-') + JSON.stringify(c);
      if (vues.has(k)) return;
      vues.add(k);
      if (regles.length >= max) { laissees++; return; }
      regles.push({ id: (exc ? LISTES_EXC : LISTES_BASE) + regles.length, priority: exc ? 3 : fort ? 4 : 2, action: { type: exc ? 'allow' : 'block' }, condition: c });
    };
    for (const g of simples.values()) {
      const h = [...g.h];
      if (!g.exc) domaines += h.length;
      for (let i = 0; i < h.length; i += 5000) poser({ ...g.c, requestDomains: h.slice(i, i + 5000) }, g.exc, g.fort);
    }
    for (const r of permises) poser(r.c, true, r.fort);
    for (const r of fines) poser(r.c, false, r.fort);
    for (const s of sansJeton) jetons.delete(s);
    return { regles, domaines, laissees, regies: [...regies], masques: { precis, sauf, jetons: [...jetons], sansGen: [...sansGen], sansTout: [...sansTout] } };
  };
})();

// Noms sous lesquels un site peut figurer dans les listes : a.site.fr, site.fr, et « site.* » (toutes ses extensions, pour
// suivre un site qui change d'adresse).
const clesDuSite = (hote) => {
  const p = hote.split('.'), k = [];
  for (let i = 0; i < p.length - 1; i++) {
    k.push(p.slice(i).join('.'));
    if (p.length - i <= 3) k.push(p[i] + '.*');
  }
  return k;
};
const masquesPour = (m, hote) => {
  const cles = clesDuSite(hote);
  if (cles.some((k) => m.sansTout.has(k))) return { css: [], generique: false };
  const non = new Set(cles.flatMap((k) => (Object.hasOwn(m.sauf, k) ? m.sauf[k] : [])));
  const css = [...new Set(cles.flatMap((k) => (Object.hasOwn(m.precis, k) ? m.precis[k] : [])))].filter((s) => !non.has(s));
  return { css, non, generique: !cles.some((k) => m.sansGen.has(k)) };
};
if (typeof module === 'object') module.exports = { compilerListes, masquesPour, clesDuSite, LISTES_PUB };
