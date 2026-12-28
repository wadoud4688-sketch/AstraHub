// AstraBlocker — listes publiques (chargé par le service de fond).
// Les régies et les traceurs changent de domaine tous les jours : AstraBlocker lit lui-même les listes que leurs auteurs
// tiennent à jour (EasyList, EasyPrivacy, Liste FR, uBlock Origin, Peter Lowe, HaGeZi, OISD, AdGuard), une fois par jour, et les traduit en règles du
// navigateur : domaines, adresses précises, exceptions qui évitent de casser un site, et emplacements vides à masquer.
// Ce sont des données : aucun code n'est chargé. Rien n'est envoyé (ni page visitée, ni compte) ; sans réseau, les
// dernières listes reçues restent actives. YouTube garde son propre traitement (page.js) : ses règles sont ignorées.
'use strict';
if (typeof module === 'object') require('./suffixes.js'); // essais hors du navigateur
const LISTES_PUB = [
  { nom: 'EasyList', url: 'https://easylist.to/easylist/easylist.txt', regies: true, annonces: true },
  { nom: 'EasyPrivacy', url: 'https://easylist.to/easylist/easyprivacy.txt', pistage: true },
  { nom: 'Liste FR', url: 'https://easylist-downloads.adblockplus.org/liste_fr.txt', regies: true, annonces: true },
  { nom: 'Anti murs', url: 'https://easylist-downloads.adblockplus.org/antiadblockfilters.txt' }, // fenêtres « désactivez votre bloqueur »
  { nom: 'uBlock filters', url: 'https://ublockorigin.github.io/uAssets/filters/filters.min.txt', regies: true },
  { nom: 'uBlock privacy', url: 'https://ublockorigin.github.io/uAssets/filters/privacy.min.txt', pistage: true },
  { nom: 'Peter Lowe', url: 'https://pgl.yoyo.org/adservers/serverlist.php?hostformat=adblockplus&showintro=1&mimetype=plaintext', regies: true },
  { nom: 'uBlock quick fixes', url: 'https://ublockorigin.github.io/uAssets/filters/quick-fixes.min.txt', regies: true },
  // Grandes listes de domaines. Un site entier n'est bloqué que quand un autre l'appelle : l'ouvrir marche toujours. Un sous-domaine
  // cité à part (track.site.fr) est un pisteur déguisé en morceau du site : bloqué même chez lui.
  { nom: 'HaGeZi Pro', url: 'https://raw.githubusercontent.com/hagezi/dns-blocklists/main/adblock/pro.txt', secours: 'https://gitlab.com/hagezi/mirror/-/raw/main/dns-blocklists/adblock/pro.txt', domaines: true },
  { nom: 'HaGeZi pop-ups', url: 'https://raw.githubusercontent.com/hagezi/dns-blocklists/main/adblock/popupads.txt', secours: 'https://gitlab.com/hagezi/mirror/-/raw/main/dns-blocklists/adblock/popupads.txt', domaines: true, regies: true },
  { nom: 'OISD', url: 'https://big.oisd.nl', secours: 'https://raw.githubusercontent.com/sjhgvr/oisd/main/abp_big.txt', domaines: true },
  { nom: 'AdGuard DNS', url: 'https://adguardteam.github.io/AdGuardSDNSFilter/Filters/filter.txt', domaines: true },
  { nom: 'AdGuard CNAME', url: 'https://raw.githubusercontent.com/AdguardTeam/cname-trackers/master/data/combined_disguised_trackers.txt', domaines: true },
  { nom: 'uBlock unbreak', url: 'https://ublockorigin.github.io/uAssets/filters/unbreak.min.txt' },
];
// Long travail du service de fond (listes, bouclier) : au bout de 12 ms d'affilée, il s'arrête un instant et laisse passer ce qui
// attend. D'un seul bloc, le tri des listes le rendait sourd 2 à 7 secondes : une fausse alerte était arrêtée en retard.
let souffleA = 0, vivantA = 0;
const souffler = async () => {
  if (performance.now() - souffleA < 12) return;
  await scheduler.postTask(() => {}, { priority: 'background' }); // reprend quand plus rien d'autre n'attend
  souffleA = performance.now();
  // Le navigateur éteint un service resté 30 secondes sans rien lui demander, même en plein travail.
  if (souffleA - vivantA > 10000) { vivantA = souffleA; globalThis.chrome?.runtime.getPlatformInfo(); }
};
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

  // Services dont dépend la moitié des sites : une erreur dans une liste ne doit jamais les couper partout. Une règle limitée à
  // un site ou à un type de fichier reste permise.
  const ESSENTIELS = new Set(('google.com googleapis.com gstatic.com recaptcha.net hcaptcha.com cloudflare.com jsdelivr.net unpkg.com jquery.com bootstrapcdn.com '
    + 'fontawesome.com typekit.net gravatar.com wp.com cloudinary.com imgix.net facebook.com fbcdn.net instagram.com cdninstagram.com twitter.com x.com twimg.com '
    + 'reddit.com redditstatic.com redd.it discord.com discordapp.com discordapp.net twitch.tv ttvnw.net jtvnw.net vimeo.com vimeocdn.com dailymotion.com dmcdn.net '
    + 'spotify.com scdn.co soundcloud.com sndcdn.com paypal.com paypalobjects.com stripe.com stripe.network klarna.com adyen.com shopify.com shopifycdn.com '
    + 'microsoft.com microsoftonline.com live.com msauth.net office.com apple.com icloud.com mzstatic.com amazon.com amazon.fr media-amazon.com ssl-images-amazon.com '
    + 'github.com githubusercontent.com githubassets.com auth0.com okta.com steampowered.com steamstatic.com wikipedia.org wikimedia.org').split(' '));

  // Règles de masquage valables partout, plus fines qu'un simple nom de classe. Chacune est rangée sous un indice que la page doit
  // contenir (classe, identifiant, serveur d'un lien) et n'est envoyée qu'aux pages qui l'ont. Sans indice possible : envoyée à toutes.
  const morceaux = (sel) => { // séparés par des virgules, hors guillemets, crochets et parenthèses
    const r = [];
    let deb = 0, prof = 0, q = '';
    for (let i = 0; i < sel.length; i++) {
      const c = sel[i];
      if (c === '\\') { i++; continue; }
      if (q) { if (c === q) q = ''; continue; }
      if (c === '"' || c === "'") q = c;
      else if (c === '(' || c === '[') prof++;
      else if (c === ')' || c === ']') prof--;
      else if (c === ',' && !prof) { r.push(sel.slice(deb, i).trim()); deb = i + 1; }
    }
    return q || prof ? [] : [...r, sel.slice(deb).trim()].filter(Boolean);
  };
  const indiceDe = (sel) => {
    let nu = '', prof = 0, q = '', lien = 0;
    for (let i = 0; i < sel.length; i++) { // sans les attributs ni les parenthèses (« :not(.x) » n'exige pas « .x »)
      const c = sel[i];
      if (c === '\\') { if (!prof) nu += '\\' + (sel[i + 1] || ''); i++; continue; }
      if (q) { if (c === q) q = ''; continue; }
      if (c === '"' || c === "'") q = c;
      else if (c === '(' || c === '[') prof++;
      else if (c === ')' || c === ']') prof--;
      else if (!prof) { nu += c; if (c === ' ' || c === '>' || c === '+' || c === '~') lien = i; }
    }
    // « [class][data-x] > div » : à chaque changement de classe d'un élément, le navigateur revoit tout ce qu'il contient. Une seule règle
    // de cette forme coûtait 23 ms sur une grosse page.
    if (lien && /\[\s*(class|id|style)\b/i.test(sel.slice(0, lien))) return '';
    const noms = (nu.match(/[.#](?:\\.|[\w-]|[^\x00-\x7f])+/g) || []).filter((x) => !/\\[0-9a-f]/i.test(x)).map((x) => x.replace(/\\(.)/g, '$1'));
    const poids = (x) => x.length + (/ad|pub|spons|bann/i.test(x) ? 40 : 0);
    if (noms.length) return noms.reduce((a, b) => (poids(b) > poids(a) ? b : a));
    const h = /(?:^|[\s>+~\]])a?\[href([*^]?)=["']?([^"'\]]+)/.exec(sel.replace(/\(.*\)/g, ''));
    if (h) {
      const exact = /^(?:https?:)?\/\/([a-z0-9.-]+\.[a-z0-9-]+)(?:[/?:#]|$)/i.exec(h[2].trim()), fin = h[1] === '*' && /^\.([a-z0-9.-]+\.[a-z0-9-]+)\//i.exec(h[2]);
      if (exact) return '//' + exact[1].toLowerCase();
      if (fin) return '//*.' + fin[1].toLowerCase();
    }
    // « center » ou « div > span » valables partout : bien trop large. Un attribut, ou une balise inventée pour la pub (« ad-slot »).
    return /\[|(^|[\s>+~])[a-z]+-[a-z-]+/i.test(sel) ? '*' : '';
  };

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

  // Une ligne à la fois : découper d'un coup une liste de 200 000 lignes les garderait toutes en mémoire.
  const parLigne = async (texte, f) => {
    for (let i = 0, n = 1; i <= texte.length; n++) {
      let j = texte.indexOf('\n', i);
      if (j < 0) j = texte.length;
      f(texte.slice(i, j));
      i = j + 1;
      if (!(n % 300)) await souffler();
    }
  };
  const trier = async (l, f) => {
    const r = [];
    let n = 0;
    for (const x of l) { if (f(x)) r.push(x); if (!(++n % 2000)) await souffler(); }
    return r;
  };

  return async (listes, max) => {
    const simples = new Map(); // mêmes options -> domaines
    const fines = [], permises = [];
    const regies = new Set();
    const pubs = new Set(), traceurs = new Set(), citees = new Set(); // pour les comptes seulement : ce serveur envoie des pubs, ou suit les gens ?
    const complexes = {}, libres = new Set(), precis = {}, sauf = {}, jetons = new Set(), sansJeton = new Set(), sansGen = new Set(), sansTout = new Set();
    const annulees = new Set();
    for (const { texte } of listes) if (texte.includes('badfilter')) await parLigne(texte, (l) => { if (/[$,]badfilter\s*$/.test(l)) annulees.add(l.trim().replace(/[$,]badfilter$/, '')); });
    const ranger = (o, h, v) => { (o[h] || (o[h] = [])).push(v); };

    const masque = (l, i, exc) => {
      const sel = l.slice(i + (exc ? 3 : 2)).trim(), ou = l.slice(0, i);
      if (!sel || sel.length > 400 || NON_CSS.test(sel)) return;
      if (!ou) {
        if (/^[.#][A-Za-z_-][\w-]*$/.test(sel)) (exc ? sansJeton : jetons).add(sel);
        else if (exc) sansJeton.add(sel);
        else for (const x of morceaux(sel)) {
          const k = indiceDe(x);
          if (k === '*') libres.add(x); else if (k && !(Object.hasOwn(complexes, k) && complexes[k].includes(x))) ranger(complexes, k, x);
        }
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

    const reseau = (l, estRegie, estPistage, estAnnonces) => {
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
      if (!exc && hote && !o.dom.length && !o.sansDom.length && (estRegie || estPistage)) (estPistage ? traceurs : pubs).add(hote);
      if (!exc && estAnnonces && motif.startsWith('||')) citees.add(motif.slice(2).split(/[^a-z0-9.-]/i, 1)[0]);
      if (o.popup && !o.types.length && !/[$,]all\b/.test(l)) return; // règle « pop-up » seulement
      const c = {};
      if (o.partie) c.domainType = o.partie;
      if (o.types.length) c.resourceTypes = [...new Set(o.types)].sort();
      else if (o.sans.length) c.excludedResourceTypes = [...new Set([...o.sans, 'main_frame'])].sort();
      if (!exc && !o.dom.length && !o.types.length && ESSENTIELS.has(hote)) return;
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
    for (const { texte, regies: r, domaines: d, pistage, annonces } of listes) {
      if (d) {
        await parLigne(texte, (l) => {
          if (l.startsWith('@@||')) { const e = /^@@\|\|([a-z0-9._-]+)\^/.exec(l); if (e) graciees.add(e[1]); return; }
          const h = l.startsWith('||') && l.trimEnd().endsWith('^') ? l.trim().slice(2, -1) : '';
          if (!HOTE.test(h) || YT.test('.' + h) || PARTAGES.has(h) || ESSENTIELS.has(h) || astraSites.niveaux(h.split('.')) >= h.split('.').length) return; // « pages.dev » en entier : jamais
          grandes.add(h);
          if (r) { regies.add(h); pubs.add(h); }
        });
        continue;
      }
      await parLigne(texte, (l) => {
        l = l.trim();
        if (l.length < 4 || l.length > 4000 || l[0] === '!' || l[0] === '[' || (l[0] === '#' && l[1] === ' ')) return;
        const i = l.search(/#@?#|#@?[?$%]+#/);
        if (i >= 0) { if (l.startsWith('##', i)) masque(l, i, false); else if (l.startsWith('#@#', i)) masque(l, i, true); return; }
        reseau(l, r, pistage, annonces);
      });
    }

    // Règles du navigateur : exceptions d'abord (jamais sacrifiées), puis domaines, puis adresses précises.
    const regles = [], vues = new Set();
    if (grandes.size) {
      // Un domaine déjà couvert (lui-même ou son parent) n'est pas répété.
      const tout = simples.get('-{}'), deja = tout ? tout.h : new Set();
      const couvert = (h) => { for (let i = h.indexOf('.'); i > 0; i = h.indexOf('.', i + 1)) { const p = h.slice(i + 1); if (deja.has(p) || grandes.has(p)) return true; } return deja.has(h); };
      const sous = (h) => {
        const p = h.split('.'), n = astraSites.niveaux(p) + 1;
        return p.length > n && !(p.length === n + 1 && p[0] === 'www') && !p.some((_, i) => PARTAGES.has(p.slice(i).join('.')));
      };
      const garder = await trier(grandes, (h) => !graciees.has(h));
      // Le parent ne couvre un sous-domaine que chez les autres sites : le sous-domaine garde sa propre règle.
      simples.set('grandes', { c: { domainType: 'thirdParty' }, h: await trier(garder, (h) => !sous(h) && !couvert(h)) });
      simples.set('sous', { c: {}, h: await trier(garder, (h) => sous(h) && !(deja.has(h) || h.split('.').some((_, i, p) => i && deja.has(p.slice(i).join('.'))))) });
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
      const h = Array.isArray(g.h) ? g.h : [...g.h];
      if (!g.exc) domaines += h.length;
      for (let i = 0; i < h.length; i += 5000) { poser({ ...g.c, requestDomains: h.slice(i, i + 5000) }, g.exc, g.fort); await souffler(); }
    }
    let n = 0;
    for (const r of [...permises, ...fines]) { poser(r.c, r.exc, r.fort); if (!(++n % 300)) await souffler(); }
    for (const s of sansJeton) { jetons.delete(s); for (const x of morceaux(s)) libres.delete(x); }
    for (const [k, l] of Object.entries(complexes)) { complexes[k] = l.filter((x) => !sansJeton.has(x) && !jetons.has(k)); if (!complexes[k].length) delete complexes[k]; }
    // Des listes de pub citent aussi des outils de mesure (google-analytics.com). Cité par une liste de pistage (lui ou son parent) et par
    // aucune liste d'annonces : un traceur. Tout ce qui n'est pas une pub connue en est un, inutile de retenir les autres.
    const suivi = (h) => { for (let x = h, i; ; x = x.slice(i + 1)) { if (citees.has(x)) return false; if (traceurs.has(x)) return true; i = x.indexOf('.'); if (i < 0) return false; } };
    for (const h of await trier(pubs, suivi)) pubs.delete(h);
    const sousPub = (h) => { for (let i = h.indexOf('.'); i > 0; i = h.indexOf('.', i + 1)) if (pubs.has(h.slice(i + 1))) return true; return false; };
    const genres = { pubs: [...pubs], traceurs: await trier(traceurs, (h) => !pubs.has(h) && sousPub(h)) };
    return { regles, domaines, laissees, regies: [...regies], genres, masques: { precis, sauf, complexes, libres: [...libres], jetons: [...jetons], sansGen: [...sansGen], sansTout: [...sansTout] } };
  };
})();

// Noms sous lesquels un site peut figurer dans les listes : a.site.fr, site.fr, et « site.* » ou « a.site.* » (toutes ses extensions,
// pour suivre un site qui change d'adresse). « * » ne remplace qu'une vraie extension : « google.* » ne vaut pas pour google.exemple.com.
const clesDuSite = (hote) => {
  const p = hote.split('.'), n = p.length - astraSites.niveaux(p), k = [];
  for (let i = 0; i < p.length - 1; i++) {
    k.push(p.slice(i).join('.'));
    if (i < n) k.push(p.slice(i, n).join('.') + '.*');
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
