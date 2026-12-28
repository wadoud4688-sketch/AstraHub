// AstraBlocker — Pubs YouTube.
// 1. Retire les publicités de la réponse du lecteur YouTube avant qu'il ne la lise.
// 2. Quand une vidéo devait commencer par une pub, le serveur de YouTube retient la vidéo pendant la durée de la pub
//    (consigne d'attente signée, vérifiée de son côté). Pendant cette attente, les morceaux de vidéo sont demandés au
//    serveur du client iOS de YouTube, qui sert le début des mêmes fichiers sans pub ; ensuite tout repasse par le
//    serveur web, comme d'habitude. En cas d'échec, rien n'est forcé : le lecteur attend comme avant.
// 3. Filet de sécurité : si une pub passe malgré tout, son coupé, pub sautée et bouton « Passer » cliqué.
// 4. Récupération : sur un compte connecté et « repéré », YouTube renvoie une erreur de lecture à la place de la
//    vidéo (playabilityStatus ERROR + errorScreen). L'erreur est propre au client web ; la réponse du lecteur est
//    redemandée à un client qui ne l'applique pas (Android, iOS — réglages YouTube), nettoyée, puis rendue à la page.
// Tout ce qui est propre à YouTube (sélecteurs, motifs d'URL, clés, clients, champs protobuf) est regroupé dans
// reglages-youtube.js ; les valeurs ci-dessous ne sont qu'un secours si ce fichier est absent ou incomplet.
// 5. Pubs du fil (accueil, recherche, « À suivre ») retirées des données de YouTube, et toute case marquée
//    « Sponsorisé » masquée, quel que soit le nom de ses éléments. Shorts publicitaires passés (trois façons).
// 6. Santé : chaque couche est surveillée ; une couche qui échoue, ou qui casse la lecture d'une vidéo (sentinelle :
//    image noire, lecture figée), est mise à l'écart. Jamais pire que sans bloqueur.
// 7. Demande sans pub (premier choix depuis la 1.8.0) : une marque ajoutée à la demande de vidéo que YouTube fait lui-même.
//    Le serveur répond alors sans aucune pub : rien à retirer, pas d'attente, pas de fausse erreur. Les points 2 et 4
//    (relais et récupération iPhone) ne servent plus que de secours.
// Rien n'est envoyé ailleurs qu'à YouTube.
(() => {
  'use strict';
  if (window.__astrahubYt) return;
  window.__astrahubYt = true;

  // ───────── Réglages YouTube (reglages-youtube.js), avec secours embarqué ─────────
  const SECOURS = {
    adKeys: ['adPlacements', 'adSlots', 'playerAds', 'adBreakHeartbeatParams', 'adBreakParams', 'no_ads'],
    adText: 'adPlacements|adSlots|playerAds|adBreak|bkaEnforcement|no_ads',
    urls: { playback: '/videoplayback', player: '/youtubei/v1/player?prettyPrint=false', playerPath: '\\/youtubei\\/v1\\/(player|next|reel|get_watch|navigation\\/resolve_url)' },
    selectors: {
      player: '#movie_player, .html5-video-player',
      skip: '.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-ad-skip-button-modern, .ytp-ad-skip-button-slot button',
      enforcement: 'ytd-enforcement-message-view-model',
      dialog: 'tp-yt-paper-dialog',
      backdrop: 'tp-yt-iron-overlay-backdrop',
      shortsInner: '#shorts-inner-container',
      shortsReel: 'ytd-reel-video-renderer',
      shortsAd: '#ads-overlay ytd-ad-slot-renderer, reels-ad-metadata-view-model',
      shortsVideo: 'ytd-shorts video',
      shortsUp: '#navigation-button-up button',
      shortsDown: '#navigation-button-down button',
      shortsHost: '#shorts-inner-container > div',
    },
    adClasses: ['ad-showing', 'ad-interrupting'],
    clients: [
      { clientName: 'IOS', clientVersion: '20.10.4', deviceMake: 'Apple', deviceModel: 'iPhone16,2', osName: 'iPhone', osVersion: '18.3.2.22D82' },
    ],
    relay: { clientName: 'IOS', clientVersion: '20.10.4', deviceMake: 'Apple', deviceModel: 'iPhone16,2', osName: 'iPhone', osVersion: '18.3.2.22D82' },
    relaySecours: { clientName: 'IOS', clientVersion: '21.26.4', deviceMake: 'Apple', deviceModel: 'iPhone16,2', osName: 'iPhone', osVersion: '18.3.2.22D82' },
    relayName: 5,
    relayProto: { ustreamer: 5, context: 19, clientCtx: 1, clientName: 16, version: 17, osName: 18, osVersion: 19 },
    sabr: { media: [20, 21], gate: [57, 8, 5], wait: 35, waitField: 4, waitStrip: 7, redirect: 43, redirectField: 1, sabrErr: 44, strip: [57, 58] },
    demande: { marques: ['eAFgAQ', '-AIB', '2AUB', '@pyv', 'oAEBogYBLg', '@chaine'], echecsMax: 2 },
    pollMs: 250,
    skipWindowMs: 800,
    peekMax: 65536,
    sante: { echecsMax: 3, imageMs: 5000, blocageMs: 12000, cacheMaxMs: 3600000 },
    feedAdKeys: ['adSlotRenderer', 'inFeedAdLayoutRenderer', 'promotedSparklesWebRenderer', 'promotedVideoRenderer', 'searchPyvRenderer', 'displayAdRenderer', 'compactPromotedItemRenderer', 'bannerPromoRenderer', 'statementBannerRenderer', 'brandVideoSingletonRenderer', 'brandVideoShelfRenderer', 'primetimePromoRenderer', 'movieOfferModuleRenderer', 'ticketShelfRenderer'],
    feedPath: '\\/youtubei\\/v1\\/(browse|search|next|reel|guide|get_watch)',
    adBadges: ['Sponsorisé', 'Sponsored', 'Annonce', 'Ad', 'Anzeige', 'Gesponsert', 'Patrocinado', 'Sponsorizzato', 'Gesponsord', 'Reklama', 'Реклама'],
    badgeSel: 'badge-shape, ytd-badge-supported-renderer, [class*="badge"], [class*="Badge"]',
    feedItems: 'ytd-rich-item-renderer, ytd-video-renderer, ytd-compact-video-renderer, ytd-grid-video-renderer, ytd-reel-item-renderer, yt-lockup-view-model, ytm-shorts-lockup-view-model, ytd-search-pyv-renderer, ytd-ad-slot-renderer, ytd-rich-section-renderer',
    noItem: '#movie_player, ytd-shorts, ytd-comments, #video-title, h3, ytd-channel-name, #channel-name, ytd-watch-metadata',
    shortsEssais: 3,
  };
  const fusion = (base, sur) => {
    const out = Array.isArray(base) ? base.slice() : { ...base };
    for (const [k, v] of Object.entries(sur || {})) {
      const b = base ? base[k] : undefined;
      out[k] = v && typeof v === 'object' && !Array.isArray(v) && b && typeof b === 'object' && !Array.isArray(b) ? fusion(b, v) : v;
    }
    return out;
  };
  const R = fusion(SECOURS, window.__astraYtReglages || {});
  const AD_TEXT = new RegExp(R.adText);
  const PLAYER_PATH = new RegExp(R.urls.playerPath);

  // Compteur du panneau d'AstraBlocker (relayé par relais.js, rien ne sort du navigateur).
  const tell = (k) => { try { document.dispatchEvent(new CustomEvent('astrablocker', { detail: k })); } catch (_) { /* rien */ } };
  // Limite la mémoire conservée lors d'une longue navigation YouTube sans rechargement.
  const borne = (collection, cle, max = 96) => {
    if (!collection.has(cle) && collection.size >= max) collection.delete(collection.keys().next().value);
    return collection;
  };
  const counted = new Set();

  // ───────── Santé des couches : jamais pire que sans bloqueur ─────────
  // Le relais iPhone et la récupération reposent sur des détails internes de YouTube qui changent sans prévenir.
  // Chaque intervention est notée. Une couche qui échoue plusieurs fois de suite est mise à l'écart pour la session
  // de l'onglet ; une couche qui a cassé la lecture d'une vidéo n'y intervient plus. YouTube se comporte alors comme
  // sans elle : au pire une pub, coupée et passée par le filet de sécurité, jamais un écran noir.
  // L'état est donné au panneau de l'extension (relais.js). Rien ne sort du navigateur.
  const SANTE = 'astraYtSante2';
  const SANS = 'astraYtSans1:';
  const sante = (() => {
    const neuf = () => ({ ok: 0, echec: 0, suite: 0, coupe: false, raison: '' });
    try {
      const v = JSON.parse(sessionStorage.getItem(SANTE) || 'null');
      if (v && v.relais && v.recup) return v;
    } catch (_) { /* rien */ }
    return { relais: neuf(), recup: neuf() };
  })();
  sante.demande ||= { ok: 0, echec: 0, suite: 0, coupe: false, raison: '' };
  const stats = sante.stats ||= { filtres: 0, pubs: 0, reprises: 0, incidents: 0, retours: 0 };
  stats.boucles ||= 0;
  const clients = sante.clients ||= {};
  const pauseMs = 5 * 60 * 1000;
  let notification;
  const compte = (k, n = 1) => {
    stats[k] += n;
    notification ||= setTimeout(() => { notification = null; annonce(); }, 400);
  };
  const annonce = () => {
    try { sessionStorage.setItem(SANTE, JSON.stringify(sante)); } catch (_) { /* quota dépassé */ }
    if (window.top !== window) return;
    try { document.dispatchEvent(new CustomEvent('astrablocker-sante', { detail: JSON.stringify(sante) })); } catch (_) { /* rien */ }
  };
  const sansIci = (vid) => { try { return (sessionStorage.getItem(SANS + vid) || '').split(',').filter(Boolean); } catch (_) { return []; } };
  const actif = (couche, vid) => {
    if (sante.sansIphone && couche !== 'demande') return false; // méthodes iPhone coupées dans le panneau
    if (couche === 'demande' && !pourVideo(vid)) return false;
    const c = sante[couche];
    if (c.coupe && Date.now() >= c.essai) {
      c.coupe = false;
      c.suite = R.sante.echecsMax - 1;
      annonce();
    }
    return !c.coupe && !(vid && sansIci(vid).includes(couche));
  };
  const signale = (couche, ok, raison) => {
    const c = sante[couche];
    if (ok) { c.ok++; c.suite = 0; } else {
      c.echec++; c.suite++;
      c.raison = String(raison || 'échec').slice(0, 80);
      if (c.suite >= R.sante.echecsMax) { c.coupe = true; c.essai = Date.now() + pauseMs; }
    }
    annonce();
  };
  // Choix de l'utilisateur, donné par relais.js : ni relais ni récupération. Le filtrage et le passage des pubs restent.
  document.addEventListener?.('astra-iphone-yt', e => {
    const coupe = e.detail === 'non';
    if (!!sante.sansIphone === coupe) return;
    sante.sansIphone = coupe;
    annonce();
  });
  // La couche a cassé la lecture de cette vidéo : elle n'y intervient plus jusqu'à la fin de la session de l'onglet.
  const ecarte = (couche, vid, raison) => {
    try { const l = sansIci(vid); if (!l.includes(couche)) sessionStorage.setItem(SANS + vid, l.concat(couche).join(',')); } catch (_) { /* rien */ }
    signale(couche, false, raison);
  };
  // Couches intervenues sur chaque vidéo : seule une couche qui est intervenue peut être tenue pour responsable.
  const intervenu = new Map();
  const note = (couche, vid) => { if (!vid) return; if (!intervenu.has(vid)) borne(intervenu, vid).set(vid, new Set()); intervenu.get(vid).add(couche); };

  const prune = (o) => {
    const had = R.adKeys.some(k => k !== 'no_ads' && o[k] && (!Array.isArray(o[k]) || o[k].length));
    if (!had) return;
    for (const k of R.adKeys) if (k in o) delete o[k];
    const vid = had && o.videoDetails && o.videoDetails.videoId;
    if (vid && !counted.has(vid)) { borne(counted, vid).add(vid); tell('pub'); compte('filtres'); }
    // Le message « les bloqueurs de pub ne sont pas autorisés » reste dans la réponse : la page de YouTube vérifie
    // ses champs (liste signée dans responseContext) et, s'il manque, couvre le lecteur d'une fausse erreur.
    // La fenêtre est fermée plus bas, au moment où YouTube l'affiche.
    // Vidéo qui avait des pubs : le relais iOS est préparé pour l'attente qui va suivre.
    if (vid && !actif('demande', vid) && courante(vid) && !document.hidden && !sante.relais.suite && o.streamingData?.serverAbrStreamingUrl) prepareRelay(o.videoDetails.videoId, o.streamingData.serverAbrStreamingUrl);
  };

  const clean = (o) => {
    if (!o || typeof o !== 'object') return o;
    try {
      if (Array.isArray(o)) { for (const x of o) clean(x); return o; }
      prune(o);
      if (o.playerResponse) prune(o.playerResponse);
      if (o.response && o.response.playerResponse) prune(o.response.playerResponse);
      // Vidéo préchargée avec un lien (survol, vidéo suivante) : sa réponse est rangée dans le lien.
      const avance = (o.endpoint || o.onResponseReceivedEndpoints?.[0])?.watchEndpoint?.unserializedPrefetchData?.playerResponse;
      if (avance) prune(avance);
    } catch (_) { /* une structure inattendue ne doit jamais casser la page */ }
    return o;
  };

  // ───────── Pubs de l'accueil, de la recherche et de la colonne « À suivre » ─────────
  // Retirées des données de YouTube avant qu'elles ne soient affichées : un élément de liste dont la seule clé (ou
  // celle de son contenu, pour les cases de la grille d'accueil) est un emplacement de pub (reglages-youtube.js,
  // feedAdKeys). Le reste des données n'est pas touché. Complète page.css, qui masque ce qui passerait.
  const FEED_KEYS = new Set(R.feedAdKeys);
  // Noms encore inconnus mais bâtis comme ceux d'aujourd'hui (adSlotViewModel, promotedXxxRenderer…).
  const PUB_NOM = /^(?:(?:\w*A|a)d(?:Slot|Layout)\w*|promoted[A-Z]\w*)(?:Renderer|ViewModel)$/;
  const texteFil = (cles) => new RegExp([...cles, '"(?:\\w*A|a)d(?:Slot|Layout)\\w*"', '"promoted[A-Z]'].join('|'));
  let FEED_TEXT = texteFil(FEED_KEYS);
  const FEED_PATH = new RegExp(R.feedPath);
  const seuleCle = (x) => {
    if (!x || typeof x !== 'object' || Array.isArray(x)) return null;
    const ks = Object.keys(x);
    return ks.length === 1 ? ks[0] : null;
  };
  // Short publicitaire : YouTube le marque dans ses propres données (adClientParams.isAd), alors que son étiquette
  // « Sponsorisé » peut manquer à l'écran. Il est retiré de la liste des Shorts à venir, donc jamais affiché.
  const shortPub = (x) => x?.command?.reelWatchEndpoint?.adClientParams?.isAd === true;
  const pubDuFil = (x) => {
    if (shortPub(x)) return true;
    const k = seuleCle(x);
    if (!k) return false;
    if (FEED_KEYS.has(k) || PUB_NOM.test(k)) return true;
    const c = x[k] && x[k].content; // richItemRenderer.content, richSectionRenderer.content
    const kc = seuleCle(c);
    return !!kc && (FEED_KEYS.has(kc) || PUB_NOM.test(kc));
  };
  const elague = (o, prof) => {
    if (!o || typeof o !== 'object' || prof > 48) return 0;
    let n = 0;
    if (Array.isArray(o)) {
      for (let i = o.length - 1; i >= 0; i--) {
        if (pubDuFil(o[i])) { o.splice(i, 1); n++; } else n += elague(o[i], prof + 1);
      }
      return n;
    }
    for (const k in o) { const v = o[k]; if (v && typeof v === 'object') n += elague(v, prof + 1); }
    return n;
  };
  const nettoieFil = (o) => {
    try {
      const n = elague(o, 0);
      if (n) compte("filtres", n);
      for (let i = 0; i < Math.min(n, 10); i++) tell('pub');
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
      if (R.sabr.media.includes(t)) media = true;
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

  // ───────── Demande sans pub ─────────
  // Le lecteur et la page de YouTube préparent leurs demandes de vidéo avec JSON.stringify. Une marque y est ajoutée
  // (reglages-youtube.js, demande.marques : champs protobuf mis à la fin de « params », ce qui s'y trouve déjà est
  // gardé). La demande reste celle de YouTube, avec le compte de l'utilisateur : historique et reprise inchangés.
  // La réponse est contrôlée (inspecte) : si la vidéo est refusée avec la marque, elle est redemandée sans.
  const ecrit = JSON.stringify;
  const parse = JSON.parse;
  // Une marque : base64 court, protobuf complet, et pas une lecture de Short. Sinon elle n'est jamais utilisée.
  // « @nom » : autre méthode que des octets dans « params ». Seulement celles écrites ici : une liste reçue ne peut que choisir.
  const pose = (o, cle, v) => {
    if (!o || typeof o !== 'object') return null;
    const avait = cle in o, avant = o[cle];
    o[cle] = v;
    return () => { if (avait) o[cle] = avant; else delete o[cle]; };
  };
  // Mesuré le 26/12/2026 : « @pyv » est servie par Music et le site mobile, souvent refusée par le site classique ; « @chaine » et
  // « oAEBogYBLg » y sont refusées une fois sur deux. « eAFgAQ » marche partout ; « -AIB » et « 2AUB » aussi, avec d'autres champs que lui : si YouTube ferme le premier, elles restent.
  const METHODES = {
    '@pyv': (d) => pose(d.playbackContext, 'adPlaybackContext', { ...d.playbackContext.adPlaybackContext, pyv: true }),
    '@chaine': (d, client) => pose(client, 'clientScreen', 'CHANNEL'),
  };
  const octets = (s) => {
    try {
      if (typeof s === 'string' && s[0] === '@') return Object.hasOwn(METHODES, s) ? { pose: METHODES[s] } : null;
      if (typeof s !== 'string' || !/^[A-Za-z0-9_-]{2,64}$/.test(s)) return null;
      const b = b64(s), fs = fields(b);
      const entier = (x) => x.t === 0 ? x.raw[x.raw.length - 1] < 128 : x.t === 2 && field(x.f, x.d).every((v, i) => v === x.raw[i]);
      return fs.length && fs.every(x => x.f > 0 && x.f !== 30 && entier(x)) ? [...b] : null;
    } catch (_) { return null; }
  };
  const marques = new Map(); // marque -> octets, dans l'ordre d'essai
  for (const m of R.demande.marques) { const b = octets(m); if (b) marques.set(m, b); }
  if (!marques.has(sante.demande.marque)) sante.demande.marque = marques.keys().next().value;
  let bonne = null; // dernière marque connue pour marcher, partagée entre les onglets
  const refus = new Set(); // marque + vidéo : refusée, plus essayée sur cette vidéo
  const dit = (o) => { if (window.top === window) try { document.dispatchEvent(new CustomEvent('astra-marque-etat', { detail: ecrit(o) })); } catch (_) { /* rien */ } };
  const marqueOk = () => {
    signale('demande', true);
    sante.demande.essayees = [];
    if (bonne !== sante.demande.marque) { bonne = sante.demande.marque; dit({ bonne }); }
  };
  // Échec : la marque suivante est essayée après deux échecs de suite. Toutes essayées : couche en pause (le relais et la
  // récupération prennent la suite) et de nouvelles marques sont cherchées par fond.js.
  const marqueRatee = (raison) => {
    const c = sante.demande;
    c.echec++; c.suite++;
    c.raison = raison;
    if (c.suite >= R.demande.echecsMax) {
      c.suite = 0;
      const faites = c.essayees = [...new Set([...(c.essayees || []), c.marque])];
      const suivante = [...marques.keys()].find(m => !faites.includes(m));
      if (suivante) c.marque = suivante;
      else {
        c.essayees = [];
        c.marque = marques.keys().next().value;
        c.coupe = true;
        c.essai = Date.now() + pauseMs;
        dit({ panne: true });
      }
    }
    annonce();
  };
  // Marques trouvées par fond.js et marque qui marche dans les autres onglets.
  document.addEventListener?.('astra-marques-yt', e => {
    try {
      if (typeof e.detail !== 'string' || e.detail.length > 4096) return;
      const { liste, bonne: b } = parse(e.detail);
      let neuve = null;
      for (const m of (Array.isArray(liste) ? liste : []).slice(0, 12)) {
        const o = !marques.has(m) && octets(m);
        if (o) { marques.set(m, o); neuve ||= m; }
      }
      const c = sante.demande;
      if (marques.has(b)) {
        if (bonne !== b && !(c.essayees || []).includes(b)) { c.marque = b; c.suite = 0; if (c.coupe) c.coupe = false; }
        bonne = b;
      }
      if (neuve && c.coupe) { c.coupe = false; c.suite = 0; c.marque = neuve; c.essayees = [...marques.keys()].filter(m => !liste.includes(m)); annonce(); }
    } catch (_) { /* marques embarquées gardées */ }
  });
  const demandees = new Map(); // vid -> dernière demande marquée : date, et demande de page (clic) ou non
  const marquees = new Set(); // vidéos déjà demandées avec une marque
  const doutes = new Map(); // vid -> marques refusées sur cette vidéo, en attente d'une réponse qui tranche
  // Marque à utiliser pour une vidéo : celle du moment, sinon la suivante si elle y a été refusée. Deux refus : aucune.
  const pourVideo = (vid) => (doutes.get(vid)?.length || 0) >= 2 ? null
    : [sante.demande.marque, ...marques.keys()].find(m => m && !refus.has(m + vid)) || null;
  let derniere = null;
  const marque = (params, nom) => {
    const MARQUE = marques.get(nom);
    if (!MARQUE || MARQUE.pose) return null;
    let b = [];
    if (params) {
      if (typeof params !== 'string') return null;
      b = [...b64(decodeURIComponent(params))];
    }
    if (b.length >= MARQUE.length && MARQUE.every((x, i) => b[b.length - MARQUE.length + i] === x)) return null;
    // Lève une erreur si ce n'est pas du protobuf : la demande part alors telle quelle. Champ 30 : lecture d'un Short.
    if (fields(Uint8Array.from(b)).some(x => x.f === 30)) return null;
    return btoa(String.fromCharCode(...b, ...MARQUE)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  };
  // YouTube refuse la marque sur un Short (« Vidéo non disponible ») : jamais ajoutée à leurs demandes.
  const pourShort = (d, client) => location.pathname.startsWith('/shorts/') ||
    /\/shorts\//.test((d.playbackContext.contentPlaybackContext?.currentUrl || '') + ' ' + (client.mainAppWebInfo?.graftUrl || ''));
  // Lecteurs web concernés : le site, YouTube Music, le site mobile et les vidéos intégrées dans d'autres sites.
  const LECTEURS = new Set(['WEB', 'WEB_REMIX', 'MWEB', 'WEB_EMBEDDED_PLAYER']);
  const suivie = (d, o, nom) => {
    borne(marquees, d.videoId).add(d.videoId);
    borne(demandees, d.videoId).set(d.videoId, { t: Date.now(), nom, page: !!o.playerRequest || courante(d.videoId) });
    derniere = d.videoId;
  };
  JSON.stringify = function (o) {
    let remets = null;
    try {
      const d = o && typeof o === 'object' ? (o.playerRequest || o) : null;
      const client = d && typeof d.videoId === 'string' && d.playbackContext && (o.context || d.context)?.client;
      if (LECTEURS.has(client?.clientName) && !pourShort(d, client) && actif('demande', d.videoId)) {
        const nom = pourVideo(d.videoId);
        const autre = marques.get(nom)?.pose;
        const p = autre ? null : marque(d.params, nom);
        // Un Short a son propre champ (30) : jamais touché, quelle que soit la méthode.
        const court = () => !!d.params && fields(b64(decodeURIComponent(d.params))).some((x) => x.f === 30);
        remets = p ? pose(d, 'params', p) : autre && !court() ? autre(d, client) : null;
        if (remets) suivie(d, o, nom);
      }
    } catch (_) { /* demande laissée telle quelle */ }
    try { return ecrit.apply(this, arguments); } finally {
      if (remets) remets();
    }
  };
  // Une demande marquée est servie comme un aperçu : YouTube y ajoute « démarrer sans le son ». Toutes les vidéos partaient
  // muettes alors que le son était activé. Ce que la marque a changé est remis comme dans une réponse ordinaire.
  const commeSansMarque = (p) => {
    const audio = p.playerConfig?.audioConfig;
    if (audio?.muteOnStart) delete audio.muteOnStart;
  };
  const AVEC_PUB = ['adPlacements', 'adSlots', 'playerAds'];
  const aDesPubs = (p) => AVEC_PUB.some(k => Array.isArray(p?.[k]) && p[k].length > 0);
  // Contrôle d'une réponse de lecteur, avant nettoyage.
  const inspecte = (o) => {
    try {
      for (const x of Array.isArray(o) ? o : [o]) {
        const p = x?.playerResponse || x;
        const st = p?.playabilityStatus?.status;
        if (!st) continue;
        const vid = p.videoDetails?.videoId || derniere;
        const q = vid && demandees.get(vid);
        if (st === 'OK' && marquees.has(vid)) commeSansMarque(p);
        if (q && Date.now() - q.t < 15000) {
          demandees.delete(vid);
          if (st === 'OK') {
            const refusees = doutes.get(vid);
            doutes.delete(vid);
            if (aDesPubs(p)) marqueRatee('pubs encore présentes');
            else {
              // Même vidéo refusée avec une marque et servie avec une autre : la seconde est la bonne, sans attendre.
              if (refusees) { sante.demande.echec++; sante.demande.raison = 'marque refusée'; }
              if (sante.demande.marque !== q.nom && refusees) sante.demande.marque = q.nom;
              marqueOk();
            }
          } else if (st !== 'ERROR' && st !== 'UNPLAYABLE') continue; // connexion demandée, direct pas commencé… : normal
          else {
            borne(refus, q.nom + vid).add(q.nom + vid);
            if (!q.page) continue; // aperçu : plus cette marque sur cette vidéo
            // Vidéo vraiment indisponible, ou marque refusée ? La marque suivante, puis une demande ordinaire tranchent.
            borne(doutes, vid).set(vid, [...(doutes.get(vid) || []), q.nom]);
            aRelancer = { vid, depuis: Date.now(), fait: 0, parId: true };
          }
        } else if (doutes.has(vid) && (st !== 'OK' || p.videoDetails?.videoId === vid)) {
          const refusees = doutes.get(vid);
          doutes.set(vid, [null, null]); // plus de marque sur cette vidéo dans cette page
          if (st === 'OK' && refusees[0]) {
            const c = sante.demande;
            c.essayees = [...new Set([...(c.essayees || []), ...refusees])];
            marqueRatee('marque refusée');
            aRelancer = { vid, depuis: Date.now(), fait: 0 }; // le lecteur reprend cette réponse, une fois la page prête
          } else if (st !== 'OK' && aRelancer?.vid === vid) aRelancer = null; // vraiment indisponible : message de YouTube gardé
        }
      }
    } catch (_) { /* jamais bloquant */ }
  };

  // ───────── Relais iOS pendant l'attente imposée par le serveur web ─────────
  const realFetch = window.fetch;
  const origJson = Response.prototype.json;
  let relay = {};
  const mediaUrl = (url) => {
    try {
      const u = new URL(url);
      return u.protocol === 'https:' && !u.username && !u.password && !u.port &&
        u.hostname.endsWith('.googlevideo.com') && u.pathname === '/videoplayback';
    } catch (_) { return false; }
  };
  const limite = async (ms, parent, run) => {
    const ctrl = new AbortController();
    const stop = () => ctrl.abort();
    parent?.throwIfAborted();
    parent?.addEventListener('abort', stop, { once: true });
    const timer = setTimeout(stop, ms);
    try {
      const result = await run(ctrl.signal);
      ctrl.signal.throwIfAborted();
      return result;
    } finally {
      clearTimeout(timer);
      parent?.removeEventListener('abort', stop);
    }
  };

  const idOf = (u) => { try { return new URL(u, location.href).searchParams.get('id'); } catch (_) { return null; } };

  function prepareRelay(vid, webBase) {
    if (!vid || !mediaUrl(webBase) || !idOf(webBase) || !actif('relais', vid)) return;
    if (relay.vid === vid && relay.webId === idOf(webBase)) return;
    // Chaque lecture possède sa préparation, même si on rouvre le même titre.
    const state = relay = { vid, webId: idOf(webBase), webBase, until: 0 };
    state.pending = adresseIos(state);
  }
  // Adresse iOS de la vidéo. Deux essais, le second avec un
  // profil iPhone plus récent : ni une coupure d'un instant ni un profil périmé ne privent la vidéo du relais.
  const adresseIos = async (state) => {
    for (const [client, ms] of [[R.relay, 1500], [R.relaySecours, 2000]]) {
      if (relay !== state) return;
      try {
        await limite(ms, null, async signal => {
          const j = await playerFor(state.vid, client, signal);
          const url = j?.streamingData?.serverAbrStreamingUrl;
          const cfg = j?.playerConfig?.mediaCommonConfig?.mediaUstreamerRequestConfig?.videoPlaybackUstreamerConfig;
          if (j?.videoDetails?.videoId !== state.vid || j.playabilityStatus?.status !== 'OK' || !mediaUrl(url) || !cfg) return;
          if (relay === state && !signal.aborted) Object.assign(state, { url, cfg, client });
        });
      } catch (_) { /* La réponse web reste intacte. */ }
      if (state.url) return;
    }
  };

  // Corps de requête du lecteur web, adapté au serveur iOS : sa configuration, son identité, sans les jetons du web.
  const iosBody = (body, state) => {
    const P = R.relayProto;
    const out = [];
    for (const x of fields(body)) {
      if (x.f === P.ustreamer && x.t === 2) { out.push(field(P.ustreamer, b64(state.cfg))); continue; }
      if (x.f === P.context && x.t === 2) {
        const ctx = [];
        for (const y of fields(x.d)) {
          if (y.f === P.clientCtx && y.t === 2) {
            const ci = fields(y.d).map((z) => z.f === P.clientName ? field(P.clientName, R.relayName) : z.f === P.version ? field(P.version, state.client.clientVersion)
              : z.f === P.osName ? field(P.osName, R.relay.osName) : z.f === P.osVersion ? field(P.osVersion, R.relay.osVersion) : z.raw);
            ctx.push(field(P.clientCtx, cat(ci)));
          } else if (!(y.f === P.ustreamer && y.t === 2)) ctx.push(y.raw);
        }
        out.push(field(P.context, cat(ctx)));
        continue;
      }
      out.push(x.raw);
    }
    return cat(out);
  };

  const relayFetch = async (url, input, init, state, signal) => {
    const asked = new URL(url, location.href);
    const base = new URL(state.webBase);
    const src = init && init.body != null ? init.body : await input.clone().arrayBuffer();
    const body = iosBody(await bytes(src), state);
    const headers = (init && init.headers) || (input && input.headers) || undefined;
    let r, list, destination = state.url;
    for (let tries = 0; ; tries++) {
      if (!mediaUrl(destination)) throw new Error('destination');
      const target = new URL(destination);
      for (const [k, v] of asked.searchParams) if (!base.searchParams.has(k)) target.searchParams.set(k, v);
      r = await realFetch(target.toString(), { method: 'POST', body, credentials: 'include', mode: 'cors', headers, signal, redirect: 'error' });
      if (!r.ok) throw new Error('HTTP ' + r.status);
      const parsed = parts(new Uint8Array(await r.arrayBuffer()));
      if (parsed.rest || !parsed.list.length) throw new Error('flux incomplet');
      list = parsed.list;
      if (list.some((x) => x.t === R.sabr.sabrErr)) throw new Error('SABR');
      // Redirection vers un autre serveur iOS : suivie ici, une fois ; le lecteur web ne doit jamais la voir.
      const redirect = list.find((x) => x.t === R.sabr.redirect);
      if (!redirect) break;
      const to = fields(redirect.p).find((f) => f.f === R.sabr.redirectField && f.t === 2);
      if (!to || tries > 0) throw new Error('redirection');
      destination = new TextDecoder().decode(to.d);
    }
    // Les jetons et l'état de protection propres à iOS ne doivent pas se mêler à ceux du web.
    const kept = list.filter((x) => !R.sabr.strip.includes(x.t)).map((x) => (x.t === R.sabr.wait ? { t: R.sabr.wait, p: without(x.p, [R.sabr.waitStrip]) } : x));
    if (!kept.length) throw new Error('flux vide');
    state.url = destination;
    const out = new Response(join(kept), { status: 200, headers: r.headers });
    Object.defineProperty(out, 'url', { value: url });
    return out;
  };

  // Lit le début d'une réponse web sans retarder la vidéo : s'arrête dès qu'un morceau de vidéo apparaît.
  const peekControl = async (res) => {
    if (!res.body) return null;
    let rd, timer, expire = false;
    let buf = new Uint8Array(0);
    try {
      rd = res.clone().body.getReader();
      timer = setTimeout(() => { expire = true; rd.cancel().catch(() => {}); }, 650);
      for (;;) {
        const { value, done } = await rd.read();
        if (done) return expire ? null : buf;
        buf = cat([buf, value]);
        if (parts(buf).media || buf.length > R.peekMax) { rd.cancel().catch(() => {}); return null; }
      }
    } catch (_) { return null; }
    finally { clearTimeout(timer); }
  };

  window.fetch = async function (input, init) {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : (input && input.url) || '';
    const method = ((init && init.method) || (input && input.method) || 'GET').toUpperCase();
    if (method !== 'POST' || url.indexOf(R.urls.playback) === -1) return realFetch.apply(this, arguments);
    if (!mediaUrl(url) || init?.body instanceof ReadableStream) return realFetch.apply(this, arguments);
    const reqId = idOf(url);
    const signal = init?.signal ?? input?.signal;
    let state = relay;
    const sameVideo = reqId && reqId === state.webId;

    if (sameVideo && state.url && !state.broken && Date.now() < state.until && actif('relais', state.vid)) {
      try {
        const out = await limite(3000, signal, s => relayFetch(url, input, init, state, s));
        if (state === relay && !state.broken && actif('relais', state.vid)) {
          if (!state.noted) { state.noted = true; note('relais', state.vid); }
          return out;
        }
      } catch (e) {
        signal?.throwIfAborted();
        if (state === relay && !state.broken) {
          if (!state.repris) {
            // Premier échec : une adresse neuve est demandée, le lecteur continue avec le serveur web en attendant.
            state.repris = true;
            state.url = null;
            state.pending = adresseIos(state);
          } else {
            state.broken = true;
            ecarte('relais', state.vid, 'relais : ' + (e?.message || 'erreur'));
          }
        }
      }
      return realFetch.apply(this, arguments);
    }

    const res = await realFetch.apply(this, arguments);
    if (!reqId || !res.ok || (sameVideo && state.broken) || !actif('relais', null)) return res;
    if (aRelancer?.parId) return res; // la vidéo va être redemandée sans pub : le relais n'a rien à faire
    try {
      const head = await peekControl(res);
      if (!head) return res;
      const { list, rest } = parts(head);
      if (rest) return res;
      const gate = list.some((x) => x.t === R.sabr.gate[0] && x.p[0] === R.sabr.gate[1] && x.p[1] === R.sabr.gate[2]);
      if (!gate) return res;
      // Attente imposée sans pub annoncée dans la réponse du lecteur : le relais est préparé maintenant.
      if (!sameVideo) {
        const mp = document.querySelector(R.selectors.player);
        const pr = mp && mp.getPlayerResponse && mp.getPlayerResponse();
        const abr = pr && pr.streamingData && pr.streamingData.serverAbrStreamingUrl;
        if (!abr || !pr.videoDetails || idOf(abr) !== reqId || !actif('relais', pr.videoDetails.videoId)) return res;
        prepareRelay(pr.videoDetails.videoId, abr);
        state = relay;
      }
      if (state.webId !== reqId || state.broken || !actif('relais', state.vid)) return res;
      if (!state.url) await state.pending;
      if (signal?.aborted || state !== relay || state.broken) return res;
      if (!state.url) {
        state.broken = true;
        signale('relais', false, 'préparation indisponible');
        return res;
      }
      let wait = 0;
      const edited = list.map((x) => {
        if (x.t !== R.sabr.wait) return x;
        const w = fields(x.p).find((f) => f.f === R.sabr.waitField && f.t === 0);
        if (!w || !w.v) return x;
        wait = w.v;
        return { t: R.sabr.wait, p: without(x.p, [R.sabr.waitField]) };
      });
      if (!wait) return res;
      state.until = Date.now() + wait;
      note('relais', state.vid);
      const out = new Response(join(edited), { status: res.status, headers: res.headers });
      Object.defineProperty(out, 'url', { value: res.url });
      return out;
    } catch (_) { return res; }
  };

  // Champs propres à l'application mobile (iOS/Android) que le lecteur web n'attend pas dans une réponse de
  // lecteur : les retirer évite qu'il essaie de les interpréter (superpositions, flux de consentement, commandes
  // d'application) et qu'il rende la vidéo dans un calque plutôt que dans le lecteur principal.
  const APP_FIELDS = ['onResponseReceivedActions', 'onResponseReceivedEndpoints', 'overlay', 'playerOverlayLayerRenderers', 'attestation'];
  // Rend une réponse récupérée (client iOS/Android) la plus proche possible d'une réponse web :
  // - retire les champs d'application ci-dessus ;
  // - retire l'URL SABR : le lecteur web utilise alors les formats « adaptatifs » classiques (URLs simples, déjà
  //   vérifiés lisibles), ce qui évite le relais SABR et tout flux binaire mal interprété (symptôme : son qui joue
  //   mais image noire, vidéo rendue dans un calque).
  const webifier = (r) => {
    if (!r || typeof r !== 'object') return r;
    try {
      for (const k of APP_FIELDS) delete r[k];
      const sd = r.streamingData;
      if (sd) {
        delete sd.serverAbrStreamingUrl;
        // Sans SABR, le lecteur a besoin de formats exploitorables : on garde les formats adaptatifs classiques.
        if ((!sd.formats || !sd.formats.length) && (!sd.adaptiveFormats || !sd.adaptiveFormats.length)) delete r.streamingData;
      }
    } catch (_) { /* une structure inattendue ne doit jamais casser la page */ }
    return r;
  };

  // ───────── Récupération : erreur « bloqueur détecté » (compte repéré) ─────────
  // YouTube peut renvoyer une erreur de lecture à la place de la vidéo : playabilityStatus.status = "ERROR" avec
  // errorScreen (enforcementMessageViewModel). Cette erreur est propre au client web ; les clients Android et iOS
  // ne l'appliquent pas. La réponse du lecteur est redemandée à l'un deux (reglages-youtube.js), nettoyée, puis
  // rendue à la page à la place de l'erreur. Le résultat est gardé pour la session (sessionStorage) : à la prochaine
  // ouverture de la même vidéo, la bonne réponse est utilisée directement, sans attente ni rechargement.
  // Les clés portent un numéro de version : quand la forme de la réponse récupérée change (ex. « webifier »), on
  // incrémente le numéro pour qu'une réponse mise en cache par une ancienne version ne soit pas réutilisée.
  // Version 3 : la réponse est gardée avec sa date. Ses liens de vidéo expirent (streamingData.expiresInSeconds) ; une
  // réponse trop vieille n'est plus réutilisée, sinon le lecteur reste noir au rechargement.
  const CACHE = 'astraYt3:';
  const RELOADED = 'astraYtRelu2:';
  const cacheGet = (vid) => {
    try {
      const c = JSON.parse(sessionStorage.getItem(CACHE + vid) || 'null');
      if (!c || !c.r) return null;
      if (!(Date.now() - c.t < c.ttl)) { sessionStorage.removeItem(CACHE + vid); return null; }
      return c.r;
    } catch (_) { return null; }
  };
  const cacheSet = (vid, r) => {
    try {
      const exp = Number(r && r.streamingData && r.streamingData.expiresInSeconds) * 1000;
      const ttl = Math.min(R.sante.cacheMaxMs, exp > 0 ? exp * 0.8 : R.sante.cacheMaxMs);
      sessionStorage.setItem(CACHE + vid, JSON.stringify({ t: Date.now(), ttl, r }));
    } catch (_) { /* quota dépassé */ }
  };
  const courante = vid => {
    const u = new URL(location.href);
    return !!vid && ((u.pathname === '/watch' && u.searchParams.get('v') === vid) || u.pathname === '/embed/' + vid);
  };
  const recharge = vid => {
    if (!courante(vid) || document.hidden || navigator.onLine === false) return;
    try {
      if (sessionStorage.getItem(RELOADED + vid)) return;
      sessionStorage.setItem(RELOADED + vid, '1');
    } catch (_) { return; } // Sans mémoire du rechargement, risque de boucle.
    compte('retours');
    annonce();
    location.reload();
  };

  // Une réponse de lecteur non jouable : la récupération peut s'essayer. Erreur d'application (« ERROR »),
  // « UNPLAYABLE » (« rechargez la page »), ou réponse sans aucun flux exploitable.
  const enErreur = (r) => {
    const ps = r && r.playabilityStatus;
    if (!ps) return false;
    if (ps.status === 'ERROR' || ps.status === 'UNPLAYABLE') return true;
    const sd = r && r.streamingData;
    return !!(r.videoDetails && (!sd || (!sd.formats && !sd.adaptiveFormats && !sd.serverAbrStreamingUrl)));
  };
  // Après retrait de SABR, un statut OK seul ne garantit ni l'image ni le bon titre.
  const jouable = (r, vid) => r?.playabilityStatus?.status === 'OK' && r.videoDetails?.videoId === vid &&
    [r.streamingData?.formats, r.streamingData?.adaptiveFormats].some(fs => Array.isArray(fs) &&
      fs.some(f => (f?.width > 0 || f?.mimeType?.startsWith?.('video/')) && /^https:\/\//.test(f.url)));

  // Redemande la réponse du lecteur à un client donné (Android, iOS…), sans les jetons du web.
  const playerFor = async (vid, client, signal) => {
    const cfg = window.ytcfg;
    if (!cfg || !cfg.get) return null;
    const ctx = JSON.parse(JSON.stringify(cfg.get('INNERTUBE_CONTEXT')));
    Object.assign(ctx.client, client);
    const r = await realFetch(R.urls.player, {
      signal,
      method: 'POST', credentials: 'include', headers: { 'Content-Type': 'application/json' },
      body: ecrit({ context: ctx, videoId: vid, contentCheckOk: true, racyCheckOk: true,
        playbackContext: { contentPlaybackContext: { html5Preference: 'HTML5_PREF_WANTS', signatureTimestamp: cfg.get('STS') } } }),
    });
    if (!r.ok) return null;
    return await origJson.call(r);
  };

  // Réponse utilisable en priorité, puis nouvel essai après refroidissement.
  const classement = () => R.clients.filter(c => !(clients[c.clientName]?.apres > Date.now()))
    .sort((a,b) => (clients[b.clientName]?.score || 0) - (clients[a.clientName]?.score || 0));
  const bilan = (nom, ok) => {
    const c = clients[nom] ||= { score: 0, suite: 0 };
    c.score = Math.max(-4, Math.min(4, c.score + (ok ? 1 : -2)));
    c.suite = ok ? 0 : c.suite + 1;
    c.apres = c.suite >= 2 ? Date.now() + pauseMs : 0;
  };
  const source = new Map();
  const recovering = new Map(); // vid -> promesse de réponse récupérée
  const recover = (vid) => {
    if (!vid) return null;
    if (!actif('recup', vid)) return Promise.resolve(null);
    if (recovering.has(vid)) return recovering.get(vid);
    const cached = cacheGet(vid);
    if (jouable(cached, vid)) { note('recup', vid); return Promise.resolve(cached); }
    const p = (async () => {
      // Page pas encore prête (ytcfg absent) : ce n'est pas un échec de la récupération, elle sera retentée.
      if (!window.ytcfg || !window.ytcfg.get) return null;
      const candidats = classement();
      if (!candidats.length) return null;
      for (const c of candidats) {
        try {
          const r = webifier(clean(await limite(2200, null, signal => playerFor(vid, c, signal))));
          if (!jouable(r, vid)) { bilan(c.clientName, false); continue; }
          borne(source, vid).set(vid, c.clientName);
          bilan(c.clientName, true);
          // Premier client qui renvoie une réponse jouable dans l'ordre adaptatif (iOS à égalité,
          // voir reglages-youtube.js). La réponse a été nettoyée des pubs (clean) puis « webifiée » (webifier).
          note('recup', vid);
          annonce();
          cacheSet(vid, r);
          return r;
        } catch (_) { bilan(c.clientName, false); }
      }
      signale('recup', false, 'aucun client n\'a rendu la vidéo jouable');
      return null;
    })();
    recovering.set(vid, p);
    // Seules les demandes simultanées sont partagées. Le cache daté décide ensuite.
    const oublier = () => { if (recovering.get(vid) === p) recovering.delete(vid); };
    p.then(oublier, oublier);
    return p;
  };

  // Identifiant de la vidéo en cours de lecture (réponse du lecteur, puis adresse de la page).
  const videoId = () => {
    try {
      const mp = document.querySelector(R.selectors.player);
      const pr = mp && mp.getPlayerResponse && mp.getPlayerResponse();
      const vid = pr && pr.videoDetails && pr.videoDetails.videoId;
      if (vid) return vid;
    } catch (_) { /* rien */ }
    try { return new URL(location.href).searchParams.get('v'); } catch (_) { return null; }
  };

  // Demande au lecteur de charger de nouveau la vidéo et de la lancer. Un essai : si le lecteur s'est déjà installé
  // avec la réponse en erreur, c'est le rechargement de la page (une fois par vidéo et par session) qui reprend la
  // main, plus fiable — voir le contrôle après récupération.
  // Lecteur encore bloqué : absent, réponse sans statut « OK » (ou sans statut du tout), ou sans élément vidéo.
  const bloque = () => {
    const mp = document.querySelector(R.selectors.player);
    let pr;
    try { pr = mp?.getPlayerResponse?.(); } catch (_) { return true; }
    const st = pr && pr.playabilityStatus && pr.playabilityStatus.status;
    return !mp || st !== 'OK' || !mp.querySelector('video');
  };

  const rejouer = (vid, position = 0) => {
    try {
      const mp = document.querySelector(R.selectors.player);
      if (!mp) return false;
      if (typeof mp.loadVideoById === 'function') { mp.loadVideoById(vid, position); return true; }
      if (typeof mp.cueVideoById === 'function') { mp.cueVideoById(vid, position); if (typeof mp.playVideo === 'function') mp.playVideo(); return true; }
    } catch (_) { /* rien */ }
    return false;
  };

  // ───────── Sécurité d'affichage ─────────
  // Ne jamais réécrire les styles d'une lecture ordinaire. Une récupération peut
  // laisser un calque masqué : attendre deux constats avec le son qui avance.
  let masque = null;
  const repareAffichage = (player, v) => {
    if (!player || document.hidden || !intervenu.size || pubEnCours) { masque = null; return; }
    const vid = videoId();
    if (!intervenu.get(vid)?.has('recup') || !courante(vid)) { masque = null; return; }
    if (!v) {
      v = [...document.querySelectorAll('video.html5-main-video')].find(x =>
        !x.closest('.html5-video-player, ytd-video-preview, ytd-reel-video-renderer') && !x.paused);
    }
    if (!v || v.paused || v.seeking || v.ended || v.readyState < 2 || !v.videoWidth ||
        !player.getBoundingClientRect().width) { masque = null; return; }
    const parent = player.querySelector('.html5-video-container') || player;
    const cache = x => {
      const style = getComputedStyle(x);
      return style.visibility === 'hidden' || style.opacity === '0';
    };
    const detache = !player.contains(v);
    const cible = detache ? parent : parent !== player && cache(parent) ? parent : cache(v) ? v : null;
    if (!cible) { masque = null; return; }
    const avant = masque;
    masque = { vid, v, cible, t: v.currentTime, detache };
    if (avant?.vid !== vid || avant.v !== v || avant.cible !== cible || avant.detache !== detache ||
        !(v.currentTime > avant.t)) return;
    masque = null;
    if (detache) { parent.appendChild(v); return; }
    const style = getComputedStyle(cible);
    if (style.opacity === '0') cible.style.setProperty('opacity', '1');
    if (style.visibility === 'hidden') cible.style.setProperty('visibility', 'visible');
  };

  // Écran d'erreur resté sur une vidéo qui joue. La première réponse de YouTube était une erreur : la page s'est
  // marquée « player-unavailable », a caché le lecteur et posé un écran noir par-dessus. La récupération relance la
  // vidéo dans le lecteur, mais la page garde sa marque : le son et l'image avancent derrière un écran noir. On la
  // signale alors à page.css, qui rend le lecteur visible. Une vraie erreur (vidéo privée, retirée) reste affichée :
  // il faut une réponse « OK » pour la vidéo de la page, et une image décodée.
  const LECTURE = 'data-astra-lecture';
  let libere = null;
  const libereLecteur = () => {
    const mp = document.querySelector('#movie_player');
    const page = mp?.closest('[player-unavailable]') || null;
    let vid = null;
    if (page) {
      let pr;
      try { pr = mp.getPlayerResponse?.(); } catch (_) { /* lecteur pas prêt */ }
      const v = mp.querySelector('video');
      const id = pr?.playabilityStatus?.status === 'OK' ? pr.videoDetails?.videoId : null;
      // Une fois rendu, le lecteur le reste pour cette vidéo : pas de clignotement pendant un saut ou un chargement.
      const deja = libere && libere.page === page && libere.vid === id;
      if (id && courante(id) && v && !v.error && (deja || (v.videoWidth > 0 && v.readyState >= 2))) vid = id;
    }
    if (libere && (!vid || libere.page !== page)) { libere.page.removeAttribute(LECTURE); libere = null; }
    if (vid) { page.setAttribute(LECTURE, ''); libere = { page, vid }; }
  };

  // ───────── Fausse erreur fabriquée par la page ─────────
  // YouTube répond « OK », puis sa page compare la réponse à une liste signée. Comme les pubs en ont été retirées, elle
  // remplace elle-même la réponse par une erreur (« bloqueur détecté », videoDetails vidé). La bonne réponse, déjà reçue
  // et nettoyée, est gardée en mémoire et rendue à la page au moment où elle s'en sert : pas d'écran d'erreur, aucune
  // demande de plus au réseau. Le lecteur, qui a reçu l'erreur entre-temps, attend sans démarrer : il est relancé avec
  // cette même réponse. S'il ne démarre pas, la récupération habituelle reprend la main.
  const bonnes = new Map();
  const garde1 = (o) => {
    try {
      for (const x of Array.isArray(o) ? o : [o]) {
        const p = x?.playerResponse || x;
        const id = p?.videoDetails?.videoId;
        if (id && p.playabilityStatus?.status === 'OK' && p.streamingData) { bonnes.delete(id); borne(bonnes, id, 6).set(id, structuredClone(p)); }
      }
    } catch (_) { /* réponse non copiable : la récupération habituelle suffit */ }
  };
  const fausseErreur = (p) => p?.playabilityStatus?.status === 'ERROR' && !!p.playabilityStatus.errorScreen?.enforcementMessageViewModel;
  let aRelancer = null;
  let navigue = 0; // changement de page en cours, depuis quand
  document.addEventListener?.('yt-navigate-start', () => { navigue = Date.now(); }, true);
  const rends = (p, vid) => {
    const b = vid && fausseErreur(p) && actif('recup', vid) && bonnes.get(vid);
    if (!b) return false;
    try {
      const copie = structuredClone(b);
      for (const k of Object.keys(p)) if (!(k in copie)) delete p[k];
      Object.assign(p, copie);
    } catch (_) { return false; }
    if (aRelancer?.vid !== vid) aRelancer = { vid, depuis: Date.now(), fait: 0 };
    return true;
  };
  const vidPage = () => { try { return new URL(location.href).searchParams.get('v'); } catch (_) { return null; } };
  // Playlist ouverte par son adresse : le lecteur, relancé, perd la liste (« Suivant » menait hors de la playlist). La page
  // l'a toujours : elle lui est rendue, sans couper la vidéo.
  let listeARendre = null;
  const rendListe = () => {
    const l = listeARendre;
    if (!l) return;
    if (!courante(l.vid) || ++l.essais > 40) { listeARendre = null; return; }
    const mp = document.querySelector('#movie_player');
    if (aRelancer || !(mp?.querySelector('video')?.currentTime > 0)) return;
    if (mp.getPlaylistId?.()) { listeARendre = null; return; }
    const gerant = document.querySelector('yt-playlist-manager');
    const donnees = gerant?.getPlaylistData?.();
    if (donnees) gerant.setPlayerPlaybackControlData?.({ playlistPanelRenderer: donnees });
  };
  const relance = () => {
    const a = aRelancer;
    if (!a || (navigue && Date.now() - navigue < 5000)) return; // la page en cours de changement annulerait la relance
    if (!courante(a.vid)) { if (!a.parId || a.fait || Date.now() - a.depuis > 6000) aRelancer = null; return; } // clic : l'adresse change juste après
    if (document.hidden) { a.depuis = Date.now(); if (a.fait) a.fait = a.depuis; return; } // jamais de lecture lancée dans un onglet caché
    if (Date.now() - a.depuis > 20000) { aRelancer = null; return; }
    const mp = document.querySelector('#movie_player');
    const v = mp?.querySelector('video');
    if (!v || typeof mp.loadVideoByPlayerVars !== 'function' || typeof mp.getPlayerResponse !== 'function') return;
    if (!a.fait) {
      const debut = Number(a.debut) || 0;
      if (a.parId) {
        // Le lecteur redemande lui-même la vidéo, une fois sa première réponse installée (sinon elle écraserait la nouvelle).
        if (!mp.getPlayerResponse()?.playabilityStatus) return;
        a.fait = Date.now();
        if (new URL(location.href).searchParams.get('list')) listeARendre = { vid: a.vid, essais: 0 };
        mp.loadVideoByPlayerVars({ videoId: a.vid, ...(debut > 0 ? { start: debut } : {}) });
        return;
      }
      a.fait = Date.now();
      note('recup', a.vid);
      mp.loadVideoByPlayerVars({ videoId: a.vid, raw_player_response: structuredClone(bonnes.get(a.vid)), ...(debut > 0 ? { start: debut } : {}) });
      return;
    }
    if (v.videoWidth && v.currentTime > 0 && v.readyState >= 2) { aRelancer = null; return; }
    if (v.paused && v.readyState >= 2) { aRelancer = null; return; } // mise en pause par l'utilisateur
    if (Date.now() - a.fait > 4000) { aRelancer = null; rejouer(a.vid, a.debut || 0); }
  };
  document.addEventListener?.('yt-page-data-fetched', (e) => {
    try {
      const pd = e.detail?.pageData;
      const w = pd?.endpoint?.watchEndpoint;
      const vid = w?.videoId || vidPage();
      if (rends(pd?.playerResponse, vid) && aRelancer) aRelancer.debut = w?.startTimeSeconds;
    } catch (_) { /* jamais bloquant */ }
  }, true);
  document.addEventListener?.('yt-navigate-finish', () => { navigue = 0; try { relance(); } catch (_) { aRelancer = null; } });

  // ───────── Branchements sur les réponses du lecteur ─────────
  // Réponses lues avec JSON.parse (navigation interne, requêtes XHR).
  JSON.parse = function (text, reviver) {
    const r = parse.call(this, text, reviver);
    if (typeof text !== 'string' || text.length <= 200) return r;
    if (FEED_TEXT.test(text) || text.indexOf('"adClientParams"') !== -1) nettoieFil(r);
    const lecteur = text.indexOf('"playabilityStatus"') !== -1;
    if (lecteur) inspecte(r);
    if (AD_TEXT.test(text)) clean(r);
    if (lecteur) garde1(r);
    return r;
  };

  // Réponses lues avec fetch(...).json() (lecteur, /youtubei/v1/player, /next et Shorts).
  // Si la réponse du lecteur est une erreur d'application, elle est remplacée par la réponse récupérée.
  Response.prototype.json = function () {
    return origJson.call(this).then((r) => {
      if (FEED_PATH.test(this.url || '')) nettoieFil(r);
      if (!PLAYER_PATH.test(this.url || '')) return r;
      inspecte(r);
      clean(r);
      garde1(r);
      const vid = r && r.videoDetails && r.videoDetails.videoId;
      if (vid && enErreur(r)) {
        return recover(vid).then((fixed) => {
          if (fixed) return fixed;
          return r;
        });
      }
      return r;
    });
  };

  // Réponse intégrée à la page au premier chargement (ytInitialPlayerResponse).
  try {
    let value;
    Object.defineProperty(window, 'ytInitialPlayerResponse', {
      configurable: true,
      get: () => { if (value && fausseErreur(value)) rends(value, vidPage()); return value; },
      set: (v) => {
        const pubs = aDesPubs(v);
        value = clean(v);
        garde1(value);
        const vid = value && value.videoDetails && value.videoDetails.videoId;
        // Première page : la réponse est déjà écrite dedans, avec ses pubs. Le lecteur redemande la vidéo sans pub.
        if (pubs && value.playabilityStatus?.status === 'OK' && courante(vid) && actif('demande', vid)) {
          aRelancer = { vid, depuis: Date.now(), fait: 0, parId: true, debut: value.playerConfig?.playbackStartConfig?.startSeconds };
          const vite = setInterval(() => {
            if (!aRelancer || aRelancer.fait) { clearInterval(vite); return; }
            try { relance(); } catch (_) { aRelancer = null; }
          }, 50);
        }
        if (vid && enErreur(value)) {
          // Une réponse récupérée déjà en cache pour cette vidéo : utilisée directement, la page ne voit jamais l'erreur.
          const cached = cacheGet(vid);
          if (jouable(cached, vid) && actif('recup', vid)) { value = cached; note('recup', vid); return; }
          recover(vid).then((fixed) => {
            if (!fixed || !courante(vid)) return;
            // Si la page n'a pas encore lu la réponse en erreur, elle lira la bonne directement.
            if (value && value.videoDetails && value.videoDetails.videoId === vid && enErreur(value)) {
              value = fixed;
              rejouer(vid);
              // Le lecteur a pu s'installer avec la réponse en erreur avant la récupération (il ne relit pas la
              // réponse : cueVideoById ne la redemande pas). On vérifie qu'il joue ; sinon la page est rechargée
              // une fois par vidéo et par session — la réponse en cache sera alors utilisée directement.
              setTimeout(() => {
                if (courante(vid) && bloque()) recharge(vid);
              }, 1500);
            }
          });
        }
      },
    });
  } catch (_) { /* déjà défini : le filet de sécurité prend le relais */ }

  // Données de la page au premier chargement (accueil, recherche, colonne « À suivre »).
  try {
    let data;
    Object.defineProperty(window, 'ytInitialData', {
      configurable: true,
      get: () => data,
      set: (v) => { data = v && typeof v === 'object' ? nettoieFil(v) : v; },
    });
  } catch (_) { /* déjà défini : page.css masque ce qui passe */ }

  // Première liste de Shorts, intégrée à la page quand on ouvre un Short par son adresse.
  try {
    let liste;
    Object.defineProperty(window, 'ytInitialReelWatchSequenceResponse', {
      configurable: true,
      get: () => liste,
      set: (v) => { liste = v && typeof v === 'object' ? nettoieFil(v) : v; },
    });
  } catch (_) { /* déjà défini : sauteShortPub passe ce qui reste */ }

  // ───────── Étiquette « Sponsorisé » ─────────
  // Les noms d'éléments de YouTube changent ; l'étiquette qui signale une pub, elle, est obligatoire. Une case du
  // fil qui la porte est masquée, quel que soit le nom de ses éléments. Seule une étiquette courte et exacte compte
  // (« Sponsorisé », « Sponsored »…, reglages-youtube.js) : jamais un titre, une chaîne ou un commentaire.
  const BADGES = new Set(R.adBadges.map((t) => t.toLowerCase()));
  // Données locales uniquement. Aucun script, sélecteur ou motif fourni par le fichier.
  document.addEventListener?.('astra-regles-yt', e => {
    try {
      if (typeof e.detail !== 'string' || e.detail.length > 8192) return;
      const { badges, cles } = JSON.parse(e.detail);
      if (!Array.isArray(badges) || !Array.isArray(cles) || badges.length + cles.length > 64 ||
          !badges.every(b => typeof b === 'string' && b.length <= 24 && b.trim()) ||
          !cles.every(k => typeof k === 'string' && /^[a-zA-Z][a-zA-Z0-9]{1,60}Renderer$/.test(k))) return;
      BADGES.clear();
      FEED_KEYS.clear();
      for (const b of [...R.adBadges, ...badges]) BADGES.add(b.toLowerCase());
      for (const k of [...R.feedAdKeys, ...cles]) FEED_KEYS.add(k);
      FEED_TEXT = texteFil(FEED_KEYS);
    } catch (_) { /* conserver les règles précédentes */ }
  });
  const caseDuFil = (el) => {
    const nomme = el.closest(R.feedItems);
    if (nomme) return nomme;
    // Noms inconnus : la case est le premier ancêtre qui a au moins deux voisins de même type (un élément de liste).
    let x = el;
    for (let i = 0; i < 12 && x && x.parentElement; i++, x = x.parentElement) {
      const p = x.parentElement;
      if (p === document.body || p.id === 'primary' || p.tagName === 'YTD-APP') return null;
      let pareils = 0;
      for (const f of p.children) if (f.tagName === x.tagName) pareils++;
      if (pareils >= 3) return x;
    }
    return null;
  };
  const estEtiquette = (b) => {
    const t = (b.textContent || '').trim();
    return !!t && t.length <= 24 && BADGES.has(t.toLowerCase()) && !b.closest(R.noItem);
  };
  // YouTube réutilise ses cases d'une page à l'autre : une case masquée pour une pub peut recevoir ensuite une vraie
  // vidéo. Elle est rendue dès qu'elle mène ailleurs et n'a plus d'étiquette. Même lien : rien ne change, sinon une pub
  // dont l'étiquette tarde à revenir clignoterait.
  const masquees = new Map();
  const lien = (c) => c.querySelector('a[href]')?.getAttribute('href') || '';
  const rendCases = () => {
    for (const [c, avant] of masquees) {
      if (!c.isConnected) { masquees.delete(c); continue; }
      const maintenant = lien(c);
      if (!maintenant || maintenant === avant || [...c.querySelectorAll(R.badgeSel)].some(estEtiquette)) continue;
      masquees.delete(c);
      delete c.dataset.astraPub;
      c.style.removeProperty('display');
    }
  };
  const masqueSponsorises = () => {
    rendCases();
    for (const b of document.querySelectorAll(R.badgeSel)) {
      if (!estEtiquette(b)) continue;
      const c = caseDuFil(b);
      if (!c || c.dataset.astraPub) continue;
      c.dataset.astraPub = '1';
      borne(masquees, c, 400).set(c, lien(c));
      compte('filtres');
      c.style.setProperty('display', 'none', 'important');
      tell('pub');
    }
  };
  const pubParEtiquette = (root) => {
    if (!root) return false;
    for (const b of root.querySelectorAll(R.badgeSel)) {
      const t = (b.textContent || '').trim();
      if (t && t.length <= 24 && BADGES.has(t.toLowerCase())) return true;
    }
    return false;
  };

  // ───────── Filet de sécurité ─────────
  let muted = null, pubEnCours = false;
  let shortPos = NaN, shortDir = 1, shortSkipAt = 0, shortMuted = null, shortEssais = 0, shortEssaiPos = NaN, shortVu = 0;
  // Shorts : un Short publicitaire est passé aussitôt, dans le sens où l'on défile, son coupé le temps du passage.
  const sauteShortPub = () => {
    const inner = document.querySelector(R.selectors.shortsInner);
    if (!inner) return;
    const reel = inner.querySelector(R.selectors.shortsReel);
    if (!reel) return;
    // Case du Short en cours et sa position. Si YouTube change l'organisation des cases (plus d'identifiant
    // numérique), la position est prise dans l'ordre des cases.
    const host = reel.closest(R.selectors.shortsHost) || reel.parentElement;
    let pos = parseInt(host.id, 10);
    if (isNaN(pos) && host.parentElement) pos = [...host.parentElement.children].indexOf(host);
    if (isNaN(pos) || pos < 0) return;
    // Sens du défilement retenu dès que le Short change : l'étiquette de pub n'arrive qu'un instant après.
    if (pos !== shortPos) { if (!isNaN(shortPos)) shortDir = pos > shortPos ? 1 : -1; shortPos = pos; shortVu = 0; }
    if (shortVu < 2500 && (shortVu += R.pollMs) >= 2500 && !counted.has('short' + pos)) tell('temoin:ok:court'); // deux secondes et demie sans étiquette de pub
    const sv = reel.querySelector('video') || document.querySelector(R.selectors.shortsVideo);
    if (shortPub(reel.data) || host.querySelector(R.selectors.shortsAd) || pubParEtiquette(host)) {
      if (sv && !sv.muted) { sv.muted = true; shortMuted = sv; }
      if (Date.now() - shortSkipAt < R.skipWindowMs) return;
      // Plusieurs essais sans changer de Short : on n'insiste plus (son coupé seulement), jamais de boucle.
      if (shortEssaiPos !== pos) { shortEssaiPos = pos; shortEssais = 0; }
      if (shortEssais >= R.shortsEssais) return;
      shortEssais++;
      shortSkipAt = Date.now();
      if (!counted.has('short' + pos)) { compte('pubs'); borne(counted, 'short' + pos).add('short' + pos); tell('pub'); tell('temoin:pub:court'); }
      // 1. Boutons « Vidéo suivante / précédente » ; 2. défilement jusqu'à la case voisine ; 3. touches fléchées.
      const btn = (sel) => { const b = document.querySelector(sel); return b && !b.disabled && b.offsetParent ? b : null; };
      const up = btn(R.selectors.shortsUp), down = btn(R.selectors.shortsDown);
      const go = shortDir < 0 ? (up || down) : (down || up);
      if (go) { go.click(); return; }
      const voisin = shortDir < 0 ? (host.previousElementSibling || host.nextElementSibling) : (host.nextElementSibling || host.previousElementSibling);
      if (voisin && voisin.getBoundingClientRect().height > 0) { voisin.scrollIntoView({ block: 'start' }); return; }
      const key = shortDir < 0 ? 'ArrowUp' : 'ArrowDown';
      document.dispatchEvent(new KeyboardEvent('keydown', { key, code: key, keyCode: shortDir < 0 ? 38 : 40, bubbles: true }));
      return;
    }
    if (shortMuted) { shortMuted.muted = false; shortMuted = null; }
  };
  // ───────── Sentinelle de lecture ─────────
  // Après une intervention du relais ou de la récupération sur la vidéo en cours, vérifie qu'elle joue vraiment : le
  // temps avance ET une image est décodée. Sinon, la couche intervenue est écartée pour cette vidéo et la page est
  // rechargée au plus une fois si la reprise sur place échoue. Sans intervention, rien n'est jugé.
  const essais = new Set();
  const confirmes = new Set();
  const positionSure = v => Number.isFinite(v.duration) && v.currentTime > 0 && v.currentTime < v.duration ? v.currentTime : 0;
  const repriseLocale = (vid, video) => {
    if (essais.has(vid) || !courante(vid)) return false;
    borne(essais, vid).add(vid);
    const position = positionSure(video);
    if (!rejouer(vid, position)) return false;
    let debut, images, tours = 0;
    const verifier = () => {
      if (!courante(vid) || document.hidden || navigator.onLine === false) return;
      const mp = document.querySelector(R.selectors.player);
      const v = mp?.querySelector('video');
      if (v?.ended || v?.seeking || (v?.paused && v.readyState >= 2) ||
          R.adClasses.some(c => mp?.classList.contains(c))) return;
      const frames = v?.getVideoPlaybackQuality?.()?.totalVideoFrames ?? v?.webkitDecodedFrameCount;
      if (v && v.videoWidth && v.currentTime > debut && (frames == null || frames > images)) {
        compte('reprises');
        return;
      }
      debut = v?.currentTime;
      images = frames;
      if (++tours < 6) setTimeout(verifier, 1000);
      else recharge(vid);
    };
    setTimeout(verifier, 1000);
    return true;
  };
  const garde = { vid: null, t: -1, depuis: 0, sansImage: 0 };
  const sentinelle = (player, video) => {
    if (!intervenu.size) { garde.video = null; garde.vid = null; return; }
    const vid = videoId();
    const couches = vid && intervenu.get(vid);
    if (!couches || !couches.size || !courante(vid) || document.hidden || navigator.onLine === false ||
        video.seeking || video.paused || video.ended || R.adClasses.some((c) => player.classList.contains(c))) {
      garde.vid = null;
      garde.video = null;
      return;
    }
    const now = Date.now();
    const q = video.getVideoPlaybackQuality?.();
    const images = q ? q.totalVideoFrames - q.droppedVideoFrames : video.webkitDecodedFrameCount;
    const qualite = player.getPlaybackQuality?.();
    if (garde.vid !== vid || garde.video !== video) {
      Object.assign(garde, { vid, video, images, qualite, t: video.currentTime, depuis: now, sansImage: 0, transition: 0 });
    }
    // Pendant un changement de résolution le décodeur peut temporairement manquer d'images.
    // Ne jamais repousser indéfiniment le seuil de blocage si la qualité oscille.
    if (qualite && qualite !== garde.qualite && !garde.transition) garde.transition = now;
    garde.qualite = qualite;
    const avance = video.currentTime !== garde.t;
    if (avance) { garde.t = video.currentTime; garde.depuis = now; }
    // Le son avance mais aucune image n'est décodée : l'écran noir.
    if (video.videoWidth > 0 && (!Number.isFinite(images) || images !== garde.images)) garde.sansImage = 0;
    else if (avance && !garde.sansImage) garde.sansImage = now;
    if (avance && video.videoWidth > 0 && Number.isFinite(images) && images > garde.images) {
      for (const couche of couches) {
        const key = couche + ':' + vid;
        if (!confirmes.has(key) && actif(couche, vid)) {
          borne(confirmes, key, 192).add(key);
          signale(couche, true);
        }
      }
    }
    garde.images = images;
    if (!garde.sansImage && avance && video.readyState >= 3 && now - garde.transition > R.sante.imageMs)
      garde.transition = 0;
    const delaiImage = garde.transition || video.readyState < 3 ? R.sante.blocageMs : R.sante.imageMs;
    const noir = garde.sansImage > 0 && now - garde.sansImage > delaiImage;
    // Lecture demandée, réseau présent, et rien n'avance : figée.
    const fige = navigator.onLine !== false && now - garde.depuis > R.sante.blocageMs;
    if (!noir && !fige) return;
    compte('incidents');
    if (couches.has('recup') && source.has(vid)) bilan(source.get(vid), false);
    for (const c of couches) ecarte(c, vid, noir ? 'image noire' : 'lecture figée');
    intervenu.delete(vid);
    garde.vid = null;
    if (!repriseLocale(vid, video)) recharge(vid);
  };

  // La carte de fin peut survivre au retrait de la vidéo publicitaire.
  // Réutiliser le tour normal de la 1.7.0. Aucun observateur ni recherche de bouton hors pub.
  let dernierBouton, dernierClic = 0;
  const finPub = () => {
    dernierBouton = null;
    saut = null;
    pubEnCours = false;
    if (muted) { muted.muted = false; muted = null; }
  };
  const ignorer = player => {
    const candidats = R.selectors.skip + ', .ytp-skip-ad-button-modern, .ytp-skip-ad-button-slot button, .video-ads button, .ytp-ad-module [role="button"], button[aria-label="Ignorer"]';
    const choix = player.querySelectorAll?.(candidats) || [];
    for (const b of choix) {
      if (!b.matches('.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-skip-ad-button-modern, .ytp-ad-skip-button-modern') && !/^(ignorer(?: (?:la pub|les annonces|l’annonce))?|skip(?: ads?)?)$/i.test(
        (b.getAttribute('aria-label') || b.textContent).trim())) continue;
      if (b.disabled || b.closest('[hidden], [inert], [aria-disabled="true"], [aria-hidden="true"]') ||
          !b.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true })) continue;
      if (b === dernierBouton && Date.now() - dernierClic < 500) return true;
      dernierBouton = b;
      dernierClic = Date.now();
      b.click();
      return true;
    }
    return false;
  };
  // Témoignage pour l'alerte de panne : une fois par vidéo, « pub » dès qu'une pub se lance, « ok » après 15 secondes lues sans pub.
  const temoin = { vid: null, tours: 0, dit: '' };
  const temoigne = (player, video) => {
    const vid = videoId();
    if (vid !== temoin.vid) { temoin.vid = vid; temoin.tours = 0; temoin.dit = ''; }
    if (!vid || temoin.dit === 'pub') return;
    let etat = -1;
    try { etat = player.getAdState?.(); } catch (_) { /* lecteur pas prêt */ } // vaut 1 pendant une pub, même si YouTube renomme ses classes
    if (pubEnCours || etat === 1) { temoin.dit = 'pub'; tell('temoin:pub'); return; }
    if (temoin.dit || !video || video.paused || video.readyState < 3) return;
    if (++temoin.tours * R.pollMs >= 15000) { temoin.dit = 'ok'; tell('temoin:ok'); }
  };
  const traitePub = (player, video) => {
    if (!player || !R.adClasses.some(c => player.classList.contains(c))) {
      if (pubEnCours) finPub();
      return;
    }
    if (!pubEnCours) {
      compte('pubs'); tell('pub'); pubEnCours = true;
    }
    if (muted && muted !== video) { muted.muted = false; muted = null; }
    if (video && !video.muted) { video.muted = true; muted = video; }
    // Ignorer d'abord. Un saut à la fin peut justement ouvrir la carte de l'annonceur.
    if (ignorer(player) || !video) return;
    if (video.ended || video.seeking || player.classList.contains('ad-interrupting') && !player.classList.contains('ad-showing')) return;
    if (sautPermis(player, video)) try { video.currentTime = video.duration; } catch (_) { /* flux non navigable */ }
  };
  // Aller à la fin d'une pub : une seule fois par pub, et jamais dans la vidéo elle-même. Quand la pub fait partie de la vidéo,
  // ou quand YouTube refuse le saut, le lecteur revient aussitôt où il était : insister quatre fois par seconde faisait
  // rejouer la même scène en boucle. Il reste alors le son coupé et le bouton « Passer ».
  let saut = null;
  const sautPermis = (player, video) => {
    const duree = video.duration;
    if (!Number.isFinite(duree) || !(duree > 0) || !(video.currentTime < duree - 0.1) || enBoucle.has(video)) return false;
    let details;
    try { details = player.getPlayerResponse?.()?.videoDetails; } catch (_) { /* lecteur pas prêt */ }
    if (Math.abs(duree - Number(details?.lengthSeconds)) < 2) return false;
    if (saut && saut.video === video && saut.src === video.currentSrc && saut.duree === duree) return false;
    saut = { video, src: video.currentSrc, duree };
    return true;
  };

  // ───────── Garde-fou : vidéo qui bégaie ─────────
  // Une lecture qui saute sans arrêt sans que l'utilisateur touche à rien rejoue la même scène. Quelle qu'en soit la cause,
  // AstraBlocker n'intervient plus sur cette vidéo (page normale ou Short) et le note pour le diagnostic.
  const enBoucle = new WeakSet();
  let bonds = [], geste = -Infinity;
  for (const e of ['pointerdown', 'pointermove', 'keydown', 'touchmove', 'wheel']) document.addEventListener?.(e, () => { geste = Date.now(); }, { capture: true, passive: true });
  const bond = e => {
    const v = e.target, now = Date.now();
    if (v?.tagName !== 'VIDEO' || v.paused || enBoucle.has(v) || now - geste < 1500) { bonds = []; return; }
    bonds = bonds.filter(b => b.v === v && now - b.t < 3000);
    bonds.push({ v, t: now });
    if (bonds.length < 6) return;
    bonds = [];
    enBoucle.add(v);
    const vid = location.pathname?.startsWith('/shorts/') ? location.pathname.split('/')[2] : videoId();
    if (vid && relay.vid === vid) relay.broken = true;
    for (const c of intervenu.get(vid) || []) ecarte(c, vid, 'vidéo en boucle');
    compte('boucles');
  };
  document.addEventListener?.('seeking', bond, { capture: true, passive: true });

  let annonceFaite = false;
  let tour = 0;
  const surveille = () => {
    if (!annonceFaite) { annonceFaite = true; annonce(); }
    if (++tour % 6 === 0 && !document.hidden) try { masqueSponsorises(); } catch (_) { /* jamais bloquant */ }
    if (location.pathname.startsWith('/shorts/')) {
      garde.video = null;
      garde.vid = null;
      if (pubEnCours) finPub();
      masque = null;
      sauteShortPub();
      return;
    }
    if (shortMuted) { shortMuted.muted = false; shortMuted = null; }
    const player = document.querySelector(R.selectors.player);
    const video = player && player.querySelector('video');
    traitePub(player, video);
    temoigne(player, video);
    try { libereLecteur(); } catch (_) { /* jamais bloquant */ }
    try { relance(); } catch (_) { aRelancer = null; }
    try { rendListe(); } catch (_) { listeARendre = null; }
    if (tour % 3 === 1) try { repareAffichage(player, video); } catch (_) { masque = null; }
    if (!video) { garde.vid = null; garde.video = null; return; }
    try { if (location.pathname.indexOf('/shorts') !== 0) sentinelle(player, video); } catch (_) { /* jamais bloquant */ }
    // Message anti-bloqueur affiché malgré tout : récupération de la réponse, puis fenêtre fermée et vidéo relancée.
    const enforcement = document.querySelector(R.selectors.enforcement);
    if (enforcement && courante(videoId()) && actif('recup', videoId())) {
      const dialog = enforcement.closest(R.selectors.dialog);
      (dialog || enforcement).remove();
      document.querySelectorAll(R.selectors.backdrop).forEach((b) => b.remove());
      const vid = videoId();
      if (vid) {
        recover(vid).then((fixed) => {
          if (!fixed || !courante(vid)) return;
          rejouer(vid, positionSure(video));
          // Si le lecteur reste bloqué un instant plus tard, la page est rechargée une fois : la réponse en cache
          // sera alors utilisée directement, sans erreur.
          setTimeout(() => {
            if (courante(vid) && bloque()) recharge(vid);
          }, 1500);
        });
      }
      if (video.paused) video.play().catch(() => {});
    }
  };
  setInterval(surveille, R.pollMs);
})();
