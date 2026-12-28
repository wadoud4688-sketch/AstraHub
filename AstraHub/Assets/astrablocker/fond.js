// AstraBlocker — service de fond.
// - Inscrit les scripts de la page (YouTube, anti pop-up, relais, masquage) en excluant les sites où l'utilisateur
//   a coupé AstraBlocker, et autorise tout sur ces sites (règle réseau prioritaire).
// - Compte ce qui est bloqué, par onglet (pastille de l'icône) et au total.
// - Ferme les onglets et fenêtres ouverts par une page qui mènent à une régie publicitaire connue.
// - Retient les liens de pub du site lui-même (« murs de pubs » : /go/<jeton> renvoyé vers une régie), connus d'avance
//   ou appris quand un tel onglet aboutit chez une régie, et les donne à l'anti pop-up de la page : ils n'ouvrent plus rien.
//   Mode « mur de pubs » (par site) : pour un site qui vérifie que ses pubs s'ouvrent avant de lancer la vidéo, seul
//   le clic de l'utilisateur sur le bouton du site ouvre la pub, pour de vrai ; tous les autres pop-ups restent bloqués.
// - Apprend les régies prises sur le fait par la page (pop-up refusé, cadre ou bloc de pub détecté) : leurs requêtes sont bloquées sur ce site, puis partout dès qu'elles sont vues sur deux sites
//   (ou tout de suite pour un pop-up au clic dans le vide).
// - Nettoie les liens des paramètres de pistage (règles « liens »), à la demande aussi (« Copier le lien propre »), et compte à part les
//   bandeaux de cookies refusés, demandés sans réponse et seulement masqués.
// - Reçoit chaque jour les listes publiques (listes.js) et masque les emplacements de pub vides (masques.js).
// - Prévient avant d'ouvrir un site d'arnaque connu (bouclier.js) ou au nom imité (imitations.js), et quitte les fausses alertes
//   Windows (alertes.js), sans jamais donner l'adresse à personne.
// - Demande à SponsorBlock les passages sponsorisés d'une vidéo YouTube, avec un code commun à beaucoup de vidéos.
// - Lit les réparations publiées pour AstraBlocker (reparations.js) : des réglages signés et vérifiés, jamais du code.
// - Accélère (acceleration.js) : page suivante préparée (avance.js), animations invisibles arrêtées (calme.js).
// - Remarque quand des pubs repassent (pannes.js), cherche une réparation et le dit dans le panneau.
// Le reste ne quitte pas le navigateur.
'use strict';
importScripts('suffixes.js'); // à quel site appartient un nom (liste officielle)
importScripts('listes.js'); // listes publiques : sources et traduction
importScripts('apprentissage.js'); // reconnaître un pisteur à sa conduite
importScripts('memoire.js'); // confiance, raisons et révision de ce qui est appris
importScripts('imitations.js'); // faux noms de sites
importScripts('bouclier.js'); // sites d'arnaque, et base du navigateur
importScripts('reparations.js'); // réglages publiés : vérification
importScripts('pannes.js'); // remarquer que des pubs repassent
importScripts('enquete.js'); // « Ce site marche mal » : trouver la protection en cause
importScripts('avancees.js'); // règles avancées des listes (coupées d'office)
importScripts('propre.js'); // liens sans pistage
importScripts('acceleration.js'); // page suivante préparée, animations invisibles arrêtées

const YT = ['*://*.youtube.com/*', '*://*.youtube-nocookie.com/*'];
const ALL = ['<all_urls>'];
const SITE_RX = /^(?=.*[a-z])[a-z0-9-]+(\.[a-z0-9-]+)*$/;
const { siteOf, domaineOf, estSuffixe } = astraSites;
// Jamais appris : services intégrés, bibliothèques partagées, hébergeurs communs.
const NEVER = new Set(['youtube.com', 'youtube-nocookie.com', 'ytimg.com', 'googlevideo.com', 'vimeo.com', 'dailymotion.com',
  'twitch.tv', 'spotify.com', 'soundcloud.com', 'deezer.com', 'google.com', 'gstatic.com', 'googleapis.com', 'recaptcha.net',
  'hcaptcha.com', 'cloudflare.com', 'stripe.com', 'stripe.network', 'paypal.com', 'paypalobjects.com', 'disqus.com',
  'twitter.com', 'x.com', 'twimg.com', 'facebook.com', 'facebook.net', 'fbcdn.net', 'instagram.com', 'tiktok.com', 'reddit.com',
  'redditmedia.com', 'apple.com', 'microsoft.com', 'live.com', 'office.com', 'github.com', 'github.io', 'githubusercontent.com',
  'jsdelivr.net', 'jsdelivr.com', 'unpkg.com', 'jquery.com', 'bootstrapcdn.com', 'fontawesome.com', 'cdnjs.com',
  'amazonaws.com', 'wp.com', 'wordpress.com', 'shopify.com', 'discord.com', 'steampowered.com', 'wikipedia.org', 'imgur.com']);
const isGlobal = (v) => !!v.f || v.s.length >= 2;
const MAX_HOSTS = 3000;

// Liens de pub du site lui-même (« murs de pubs ») : un lien du site suivi d'un jeton (/go/<jeton>), ouvert dans un
// nouvel onglet et aussitôt renvoyé vers une régie. Connus d'avance pour quelques sites, sinon appris. L'anti pop-up
// de la page (garde.js) les empêche de s'ouvrir : ces sites comptent alors la pub comme bloquée par le navigateur.
// Un site jamais vu est reconnu par garde.js à la façon de faire de son mur, quel que soit son nom.
// Si un site refuse d'avancer sans sa pub, le mode « mur de pubs » (interrupteur du panneau, coupé d'office) laisse
// le clic de l'utilisateur sur le lien du site ouvrir sa pub dans un vrai onglet, chargé sans blocage. Le site n'est
// jamais trompé : une pub comptée est une pub ouverte.
const REDIR_CONNUS = [{ site: /^senpai-stream\.[a-z]+$/, chemin: '/go/' }];
const MAX_REDIRS = 200;
const TOKEN = /^[A-Za-z0-9_-]{20,}/;
const redirsOf = (site, redirs) => [...new Set([
  ...REDIR_CONNUS.filter((k) => k.site.test(site)).map((k) => k.chemin),
  ...((redirs[site] && redirs[site].p) || []),
])];
// Mode « mur de pubs » du site : le choix fait dans le panneau, sinon actif d'office sur les sites qui vérifient.
const murOf = (site, murs) => (typeof murs[site] === 'boolean' ? murs[site] : REDIR_CONNUS.some((k) => k.mur && k.site.test(site)));
// Donné à l'anti pop-up de la page : liens de pub du site, mode « mur », fenêtres autorisées par l'utilisateur (« libre »),
// et mode strict d'un site pris plusieurs fois à piéger les clics (oublié après 30 jours sans récidive).
const PRIS = 3, OUBLI = 30 * 86400000;
const estStrict = (v) => !!v && v.n >= PRIS && Date.now() - v.t < OUBLI;
async function reglagesSite(site) {
  const { redirs = {}, murs = {}, popok = [], pieges = {} } = await chrome.storage.local.get(['redirs', 'murs', 'popok', 'pieges']);
  return { p: redirsOf(site, redirs), mur: murOf(site, murs), libre: popok.includes(site), strict: estStrict(pieges[site]) };
}
const donnerReglages = async (site, tabId) => {
  if (tabId >= 0) chrome.tabs.sendMessage(tabId, { redirs: await reglagesSite(site) }, { frameId: 0 }).catch(() => {});
};
// Clic piégé sans aucun doute (calque, lien échangé, régie) : compté pour ce site, qui passe en mode strict au troisième.
function prendre(site, tabId) {
  if (!site || !SITE_RX.test(site)) return;
  run(async () => {
    const { pieges = {}, off = [] } = await chrome.storage.local.get(['pieges', 'off']);
    if (offHere(site, off)) return;
    const v = pieges[site] && Date.now() - pieges[site].t < OUBLI ? pieges[site] : { n: 0, t: 0 };
    const avant = estStrict(v);
    pieges[site] = { n: Math.min(v.n + 1, 99), t: Date.now() };
    const cles = Object.keys(pieges);
    if (cles.length > 500) cles.sort((a, b) => pieges[a].t - pieges[b].t).slice(0, cles.length - 500).forEach((k) => delete pieges[k]);
    await chrome.storage.local.set({ pieges });
    if (!avant && estStrict(pieges[site])) await donnerReglages(site, tabId);
  });
}
const isWallLink = (path, paths) => paths.some((p) => path.startsWith(p) && TOKEN.test(path.slice(p.length)));

// ───────── Scripts de page et coupure par site ─────────
// Cadres de vérification « Je ne suis pas un robot » : ils contrôlent que le navigateur est d'origine. Aucun script
// d'AstraBlocker n'y entre, sinon la vérification tourne sans fin.
const VERIF = ['*://challenges.cloudflare.com/*', '*://*.hcaptcha.com/*', '*://*.recaptcha.net/*', '*://*.arkoselabs.com/*',
  '*://*.funcaptcha.com/*', '*://*.captcha-delivery.com/*'];
// « doux » : sites où l'utilisateur a dit « ce site bugue » (ou réparation publiée). Ce qui touche à la page elle-même y est
// retiré ; restent les pop-ups, les régies connues et le bouclier. « coupe » : modules arrêtés par une réparation.
const GROUPE_DE = { garde: 'popups', relais: 'popups', chasseur: 'page', masques: 'page', cosmetique: 'page', cookies: 'cookies', twitch: 'twitch', vitesse: 'vitesse', av1: 'av1' };
const scriptsFor = (off, doux = [], coupe = [], coupes = {}) => {
  const motifs = (l) => l.map((d) => `*://*.${d}/*`);
  const ex = motifs(off).concat(VERIF), exDoux = ex.concat(motifs(doux));
  // Protection coupée sur un site par « Ce site marche mal » (enquete.js).
  const ici = Object.fromEntries(Object.keys(PROTECTIONS).map((k) => [k, motifs([...coupesPour(coupes, k), ...cadresPour(coupes, k)])]));
  const s = (o, page) => ({ ...o, excludeMatches: [...new Set([...(page ? exDoux : ex), ...(ici[GROUPE_DE[o.id]] || [])])] });
  return [
    s({ id: 'yt-page', matches: YT, js: ['reglages-youtube.js', 'page.js'], runAt: 'document_start', world: 'MAIN', allFrames: true }),
    s({ id: 'yt-css', matches: YT, css: ['page.css'], runAt: 'document_start', allFrames: true }),
    s({ id: 'sponsors', matches: YT, js: ['sponsors.js'], runAt: 'document_idle', allFrames: true }),
    s({ id: 'twitch', matches: ['*://*.twitch.tv/*'], js: ['twitch.js'], runAt: 'document_start', world: 'MAIN', allFrames: true }, true),
    s({ id: 'garde', matches: ALL, js: ['garde.js'], runAt: 'document_start', world: 'MAIN', allFrames: true, matchOriginAsFallback: true }),
    s({ id: 'relais', matches: ALL, js: ['relais.js'], runAt: 'document_start', allFrames: true, matchOriginAsFallback: true }),
    s({ id: 'chasseur', matches: ALL, js: ['chasseur.js'], runAt: 'document_start', allFrames: true, matchOriginAsFallback: true }, true),
    s({ id: 'masques', matches: ALL, js: ['masques.js'], runAt: 'document_start', allFrames: true, matchOriginAsFallback: true }, true),
    s({ id: 'cosmetique', matches: ALL, css: ['cosmetique.css'], runAt: 'document_start', allFrames: true }, true),
    s({ id: 'cookies', matches: ALL, js: ['cookies.js'], runAt: 'document_start', allFrames: true }, true),
    s({ id: 'alertes', matches: ALL, js: ['alertes.js'], runAt: 'document_start', allFrames: true, matchOriginAsFallback: true }),
    s({ id: 'vitesse', matches: ALL, js: ['avance.js', 'calme.js'], runAt: 'document_start', allFrames: true }, true),
    s({ id: 'av1', matches: ALL, js: ['sansav1.js'], runAt: 'document_start', world: 'MAIN', allFrames: true, matchOriginAsFallback: true }, true),
  ].filter((x) => !coupe.includes(x.id));
};

let viteActif = false; // accélérateur (acceleration.js)
// « Éviter l'AV1 » (sansav1.js) : au choix de l'utilisateur ; sans choix, seulement avec une carte AMD RX 7000 (« rdna-3 »), dont le
// pilote 26.12.1 rejoue d'anciennes images. Une réparation publiée pourra le retirer une fois le pilote corrigé.
const av1Evite = (a) => a.on ?? !!a.carte;
const regarderCarte = async () => {
  const info = (await navigator.gpu?.requestAdapter({ powerPreference: 'high-performance' }).catch(() => null))?.info;
  if (!info) return;
  const carte = info.vendor === 'amd' && info.architecture === 'rdna-3';
  run(async () => {
    const { av1 = {} } = await chrome.storage.local.get('av1');
    if (av1.carte === carte) return;
    await chrome.storage.local.set({ av1: { ...av1, carte } });
    await apply();
  });
};
const SESSION_BASE = 2100000000; // au-dessus des numéros d'onglets, qui servent aussi de numéros de règles (murTab)
// Scripts voulus d'après les réglages gardés.
const REGLAGES = ['off', 'doux', 'reparations', 'coupes', 'bouclier', 'vite', 'av1'];
const douxDe = ({ doux = [], reparations: rep = {} }) => [...new Set([...doux, ...(rep.doux || [])])].filter((d) => !/(^|\.)youtube(-nocookie)?\.com$/.test(d));
const viteDe = ({ vite = {}, reparations: rep = {} }) => !vite.coupe && !rep.coupe?.includes('vitesse');
const scriptsDe = (x) => {
  const coupe = x.reparations?.coupe || [];
  return scriptsFor(x.off || [], douxDe(x), [...coupe, ...(x.bouclier?.coupe || coupe.includes('bouclier') ? ['alertes'] : []), ...(viteDe(x) ? [] : ['vitesse']), ...(av1Evite(x.av1 || {}) ? [] : ['av1'])], x.coupes || {});
};
async function apply() {
  const reglages = await chrome.storage.local.get([...REGLAGES, 'appris', 'sources']);
  const { off = [], appris = {}, sources = {}, reparations: rep = {}, coupes = {} } = reglages, doux = douxDe(reglages);
  viteActif = viteDe(reglages);
  const want = scriptsDe(reglages);
  const sig = chrome.runtime.getManifest().version + JSON.stringify(want);
  const { sig: old = '' } = await chrome.storage.local.get('sig');
  const have = await chrome.scripting.getRegisteredContentScripts();
  if (sig !== old || have.length !== want.length) {
    if (have.length) await chrome.scripting.unregisterContentScripts({ ids: have.map((x) => x.id) });
    await chrome.scripting.registerContentScripts(want);
    await chrome.storage.local.set({ sig });
  }
  const rules = [];
  if (off.length) rules.push({ id: 1, priority: 100, action: { type: 'allowAllRequests' }, condition: { requestDomains: off, resourceTypes: ['main_frame', 'sub_frame'] } });
  // Site traité en douceur : ses propres fichiers passent toujours, et rien de ce qui a été appris n'y est bloqué.
  if (doux.length) rules.push({ id: 3, priority: 50, action: { type: 'allow' }, condition: { initiatorDomains: doux, domainType: 'firstParty' } });
  // Blocage des adresses coupé par « Ce site marche mal » : tout ce que la page charge passe, cadres compris.
  const sansReseau = coupesPour(coupes, 'listes');
  if (sansReseau.length) rules.push({ id: 6, priority: 99, action: { type: 'allowAllRequests' }, condition: { requestDomains: sansReseau, resourceTypes: ['main_frame'] } });
  // Réparations publiées.
  if (rep.laisser?.length) rules.push({ id: 4, priority: 60, action: { type: 'allow' }, condition: { requestDomains: rep.laisser } });
  if (rep.bloquer?.length) rules.push({ id: 5, priority: 40, action: { type: 'block' }, condition: { requestDomains: rep.bloquer, excludedResourceTypes: ['main_frame'] } });
  // Régies apprises : partout, ou seulement sur les sites où elles ont été prises.
  const entries = Object.entries(appris), sansAppris = [...new Set([...doux, ...coupesPour(coupes, 'appris')])];
  const everywhere = entries.filter(([, v]) => isGlobal(v)).map(([h]) => h);
  const bloquer = (n, hosts, sauf, quoi = { excludedResourceTypes: ['main_frame'] }) => { if (hosts.length) rules.push({ id: n, priority: 1, action: { type: 'block' }, condition: { requestDomains: hosts, ...quoi, ...(sauf.length ? { excludedInitiatorDomains: sauf } : {}) } }); };
  bloquer(2, everywhere.filter((h) => !appris[h].e && !appris[h].non?.length), sansAppris);
  bloquer(7, everywhere.filter((h) => appris[h].e && !appris[h].non?.length), sansAppris, { resourceTypes: ['script', 'sub_frame', 'object', 'websocket', 'other'] }); // en vérification : rien ne s'exécute, ses autres réponses sont rejugées
  apprisNoms = new Set(entries.map(([h]) => h));
  essais = new Set(everywhere.filter((h) => appris[h].e && !appris[h].non?.length));
  const bySite = new Map();
  for (const [h, v] of entries) {
    if (isGlobal(v)) continue;
    for (const s of v.s) { if (sansAppris.includes(s)) continue; if (!bySite.has(s)) bySite.set(s, []); bySite.get(s).push(h); }
  }
  for (const [s, l] of Object.entries(sources)) if (!doux.includes(s)) bySite.set(s, [...new Set([...(bySite.get(s) || []), ...l])]); // choisies par l'utilisateur
  let id = 10;
  for (const h of everywhere) if (appris[h].non?.length) bloquer(id++, [h], [...new Set([...sansAppris, ...appris[h].non])]); // sauf là où un site en a besoin
  for (const [s, hosts] of bySite) {
    rules.push({ id: id++, priority: 1, action: { type: 'block' }, condition: { requestDomains: hosts, initiatorDomains: [s], excludedResourceTypes: ['main_frame'] } });
  }
  learnedEverywhere = new Set(everywhere);
  pontSoon();
  // Ces règles changent souvent : elles vont dans les règles de session, à part des listes publiques. Les ranger ensemble
  // obligerait le navigateur à relire et récrire des centaines de milliers de domaines à chaque changement.
  // Seule la coupure par site est aussi gardée d'un lancement à l'autre du navigateur.
  const dnr = chrome.declarativeNetRequest;
  const session = rules.map((r) => ({ ...r, id: r.id + SESSION_BASE })).slice(0, 4500);
  const cur = (await dnr.getSessionRules()).filter((r) => r.id > SESSION_BASE);
  if (JSON.stringify(cur.map(({ id, priority, action, condition }) => ({ id, priority, action, condition }))) !== JSON.stringify(session)) {
    await dnr.updateSessionRules({ removeRuleIds: cur.map((r) => r.id), addRules: session });
  }
  const pose = 'v2' + JSON.stringify(off);
  const { offPose = '' } = await chrome.storage.local.get('offPose');
  if (offPose !== pose) {
    // Depuis « v2 », seule la règle 1 est à nous ici : inutile de relire les centaines de milliers de domaines des listes.
    const vieux = offPose.startsWith('v2') ? [1] : (await dnr.getDynamicRules()).filter((r) => r.id < LISTES_BASE).map((r) => r.id);
    await dnr.updateDynamicRules({ removeRuleIds: vieux, addRules: rules.filter((r) => r.id === 1) });
    await chrome.storage.local.set({ offPose: pose });
  }
}

// Les changements passent l'un après l'autre.
let chain = Promise.resolve();
const run = (f) => (chain = chain.then(f).catch((e) => console.error('AstraBlocker', e)));
const offList = async () => (await chrome.storage.local.get('off')).off || [];
const sansPopups = async () => { const { off = [], coupes } = await chrome.storage.local.get(['off', 'coupes']); return off.concat(coupesPour(coupes, 'popups')); };
let learnedEverywhere = new Set();
let apprisNoms = new Set(), essais = new Set(); // régies apprises, et celles en vérification : posées par apply()
// Réglages gardés par site avant la 1.29 : rangés sous un nom approximatif (« www.tf1.fr », « pages.dev »). Rangés une fois sous le vrai.
// Ce qui valait pour tout un hébergeur commun est oublié : impossible de savoir pour lequel de ses sites c'était.
const rangerSites = (x) => {
  const change = {}, liste = (l) => [...new Set(l.filter((s) => !estSuffixe(s)).map(siteOf))];
  const poser = (k, v) => { if (JSON.stringify(v) !== JSON.stringify(x[k])) change[k] = v; };
  const joindre = { caches: (a, b) => [...new Set([...a, ...b])].slice(-200), redirs: (a, b) => ({ p: [...new Set([...a.p, ...b.p])].slice(-4), t: Math.max(a.t, b.t) }), pieges: (a, b) => (a.t > b.t ? a : b) };
  for (const k of ['caches', 'redirs', 'murs', 'pieges', 'coupes']) {
    if (!x[k]) continue;
    const v = {};
    for (let [s, r] of Object.entries(x[k])) { const n = siteOf(s); if (Array.isArray(r.c)) r = { ...r, c: liste(r.c) }; if (!estSuffixe(s)) v[n] = v[n] !== undefined && joindre[k] ? joindre[k](v[n], r) : v[n] ?? r; }
    poser(k, v);
  }
  for (const k of ['popok', 'doux']) if (x[k]) poser(k, liste(x[k]));
  for (const k of ['appris', 'pistes']) if (x[k]) {
    const v = {};
    for (const [h, r] of Object.entries(x[k])) if (!estSuffixe(h) && Array.isArray(r.s)) { const s = liste(r.s).filter((q) => q !== siteOf(h)); if (s.length || r.f) v[h] = { ...r, s }; }
    poser(k, v);
  }
  return change;
};
run(async () => {
  const { sitesRanges } = await chrome.storage.local.get('sitesRanges');
  if (sitesRanges === 1) return;
  await chrome.storage.local.set({ ...rangerSites(await chrome.storage.local.get(['caches', 'redirs', 'murs', 'pieges', 'coupes', 'popok', 'doux', 'appris', 'pistes'])), sitesRanges: 1 });
  pistes = null;
});
run(apply);
// Onglets YouTube déjà ouverts quand l'extension change : YouTube passe d'une vidéo à l'autre sans recharger la page, l'ancien code y
// resterait donc des jours, avec ses défauts (vidéos muettes, réparées ailleurs). La prochaine vidéo ouverte y est chargée comme une
// page neuve. Jamais pendant une lecture, en plein écran ni dans un onglet caché, où le navigateur refuserait le son.
const rafraichirAuProchain = () => {
  if (window.__astraVieux) return;
  window.__astraVieux = true;
  document.addEventListener('yt-navigate-start', (e) => {
    try {
      const u = new URL(e.detail?.url || '', location.href);
      if (u.origin !== location.origin || !/^\/(watch|shorts\/)/.test(u.pathname) || u.href === location.href) return;
      if (document.hidden || document.fullscreenElement || !navigator.userActivation?.hasBeenActive) return;
      location.assign(u.href);
    } catch (_) { /* YouTube continue comme d'habitude */ }
  }, true);
};
// Même chose sur Twitch : la prochaine chaîne ouverte est chargée comme une page neuve. Le direct en cours n'est jamais coupé.
const rafraichirTwitch = () => {
  if (window.__astraVieux) return;
  window.__astraVieux = true;
  const PAGES = /^\/(directory|videos|settings|subscriptions|inventory|wallet|drops|turbo|downloads|jobs|search|friends|popout|moderator|prime|store|login|signup|following)$/i;
  const chaine = () => (/^\/\w{3,25}$/.test(location.pathname) && !PAGES.test(location.pathname) ? location.pathname.toLowerCase() : '');
  const vrai = history.pushState;
  let avant = chaine();
  history.pushState = function () {
    const r = vrai.apply(this, arguments);
    try {
      const c = chaine();
      if (c && c !== avant && !document.hidden && navigator.userActivation?.hasBeenActive) location.reload();
      if (c) avant = c;
    } catch (_) { /* Twitch continue comme d'habitude */ }
    return r;
  };
};
chrome.runtime.onInstalled.addListener(async () => {
  for (const [url, func] of [['*://www.youtube.com/*', rafraichirAuProchain], ['*://www.twitch.tv/*', rafraichirTwitch]]) {
    const tabs = await chrome.tabs.query({ url: [url], discarded: false }).catch(() => []);
    for (const t of tabs) chrome.scripting.executeScript({ target: { tabId: t.id }, world: 'MAIN', func }).catch(() => {});
  }
});
chrome.runtime.onInstalled.addListener(() => regarderCarte());
chrome.runtime.onStartup.addListener(() => regarderCarte()); // réveille le service au lancement : les règles de session sont reposées
let applyTimer = 0;
const applySoon = () => { clearTimeout(applyTimer); applyTimer = setTimeout(() => run(apply), 1200); };

// ───────── Apprentissage ─────────
const siteOfTab = (tab) => { try { return siteOf(new URL(tab.url).hostname); } catch (_) { return ''; } };
const offHere = (site, off) => off.some((d) => d === site || d.endsWith('.' + site) || site.endsWith('.' + d));
// Souvenirs de l'apprentissage (memoire.js) : à part des décisions, que les pages ouvertes relisent à chaque changement.
let mem = null, memPrete = null, memEcrire = 0;
const garderMemoire = () => { if (!memEcrire) memEcrire = setTimeout(() => { memEcrire = 0; chrome.storage.local.set({ memoire: mem }); }, 4000); };
const memoirePrete = () => memPrete || (memPrete = chrome.storage.local.get(['memoire', 'appris']).then(({ memoire: x, appris = {} }) => {
  if (x && x.h) return (mem = x);
  // Avant la 1.30, la raison n'était pas gardée : ces régies gardent leur blocage, et leur ancienneté compte à partir d'aujourd'hui.
  mem = { depuis: Date.now(), h: Object.fromEntries(Object.entries(appris).map(([h, v]) => [h, { d: v.t || 0, r: { avant: 1 } }])), pardons: {}, revues: [] };
  garderMemoire();
  return mem;
}));
const souvenir = (h, d) => mem.h[h] || (mem.h[h] = { d, r: {} });
// Décision abandonnée : dite dans le panneau. Il faudra deux nouveaux sites pour l'apprendre de nouveau, jamais celui qui en a besoin.
const noterRevue = (h, q, site) => {
  const t = Date.now();
  delete mem.h[h];
  if (q !== 'absente') mem.pardons[h] = { t, q, s: site ? [site] : [], v: [] };
  mem.revues = [{ h, q, t, ...(site ? { s: site } : {}) }, ...mem.revues.filter((x) => x.h !== h)].slice(0, 30);
};
const parmiNoms = (noms, h) => { for (let x = h; x.includes('.'); x = x.slice(x.indexOf('.') + 1)) if (noms.has(x)) return x; return ''; };
function learnHosts(hosts, site, fort, raison = 'page', avant = []) { // « avant » : autres sites où la même chose a été vue
  hosts = hosts.map((h) => String(h || '').toLowerCase().replace(/^www\./, '')).filter((h) => {
    const hd = domaineOf(h);
    return h.length < 254 && SITE_RX.test(h) && h.includes('.') && !estSuffixe(h) && siteOf(h) !== site && !NEVER.has(hd) && !/^google\.[a-z.]+$/.test(hd);
  });
  if (!hosts.length || !site || !SITE_RX.test(site)) return;
  run(async () => {
    await memoirePrete();
    const { appris = {}, off = [], exclus = [] } = await chrome.storage.local.get(['appris', 'off', 'exclus']);
    if (offHere(site, off)) return;
    const t = Date.now();
    let changed = false, vieux = false;
    for (const h of hosts) {
      if (exclus.includes(h)) continue; // retirée à la main : plus jamais apprise
      const v = appris[h] || { s: [], f: 0, t: 0 };
      if (v.non?.includes(site)) continue; // ce site en a besoin
      const pardon = mem.pardons[h];
      if (pardon && t - pardon.t < PARDON * (pardon.q === 'site' ? 4 : 1)) {
        if (pardon.s.includes(site) || pardon.v.includes(site)) continue;
        pardon.v.push(site);
        garderMemoire();
        if (pardon.v.length < 2) continue;
        v.s = pardon.v.slice(0, -1);
        if (pardon.s.length) v.non = pardon.s;
      }
      delete mem.pardons[h];
      const was = JSON.stringify(v), m = souvenir(h, t), jour = t - v.t > 86400000;
      if (jour || !v.s.includes(site) || !m.r[raison]) { m.r[raison] = (m.r[raison] || 0) + 1; garderMemoire(); }
      v.s = [...new Set([...v.s, ...avant.filter((q) => !v.non?.includes(q) && !offHere(q, off)), site])].slice(-20);
      if (fort) v.f = 1;
      if (v.e) { delete v.e; m.k = (m.k || 0) + 1; m.p = t; } // vérification finie : elle recommence bien
      if (JSON.stringify(v) !== was || !appris[h]) changed = true;
      if (jour) vieux = true;
      v.t = t;
      appris[h] = v;
    }
    if (!changed && !vieux) return; // rien de neuf : écrire réveillerait tous les onglets ouverts
    const keys = Object.keys(appris);
    if (keys.length > MAX_HOSTS) { // les moins sûres partent d'abord
      const c = new Map(keys.map((h) => [h, confianceDe(appris[h], mem.h[h], t, mem.depuis)]));
      for (const h of keys.sort((a, b) => c.get(a) - c.get(b) || appris[a].t - appris[b].t).slice(0, keys.length - MAX_HOSTS)) { delete appris[h]; delete mem.h[h]; }
    }
    await chrome.storage.local.set({ appris });
    if (changed) applySoon();
  });
}
// Demande arrêtée vers une régie apprise : elle existe toujours. Une page qui lui demande sa mise en page parle contre elle.
const observerArret = (d) => {
  const h = apprisNoms.size ? parmiNoms(apprisNoms, hostOf(d.url).toLowerCase()) : '';
  if (!h) return;
  if (d.tabId >= 0) loaded.then(() => {
    const c = perTab.get(d.tabId) || ZERO(), l = c.bl || (c.bl = []); // celles arrêtées sur cette page, pour « Ce site marche mal »
    if (l.length < 40 && !l.includes(h)) l.push(h);
    perTab.set(d.tabId, c);
  });
  memoirePrete().then(() => {
    const t = Date.now(), m = souvenir(h, t), site = d.frameId === 0 && /^(stylesheet|font)$/.test(d.type) ? siteOf(hostOf(d.initiator || '')) : '';
    if (site && !(m.c || []).includes(site)) { m.c = [...(m.c || []), site].slice(-10); garderMemoire(); }
    if (!(t - (m.vu || 0) < 43200000)) { m.vu = t; garderMemoire(); }
  });
};
const oublierAppris = (h, q, site) => run(async () => {
  await memoirePrete();
  const { appris = {} } = await chrome.storage.local.get('appris');
  if (!appris[h]) return;
  delete appris[h];
  noterRevue(h, q, site);
  await chrome.storage.local.set({ appris, memoire: mem });
  await apply();
});
// « Ce site marche mal » a montré que ce sont les régies apprises, et elles seules : débloquées ici. S'il n'y en a qu'une, c'est elle,
// et l'erreur compte contre elle partout.
const corrigerAppris = async (hosts, site) => {
  await memoirePrete();
  const t = Date.now(), { appris = {} } = await chrome.storage.local.get('appris');
  for (const h of hosts) {
    const v = appris[h], m = v && souvenir(h, v.t);
    if (!v) continue;
    v.non = [...new Set([...(v.non || []), site])].slice(-20);
    v.s = v.s.filter((s) => s !== site);
    delete v.e;
    if (hosts.length === 1) m.x = [...new Set([...(m.x || []), site])].slice(-10);
    if (defaiteDe(v, m, t, mem.depuis) === 'site' || (!v.s.length && !v.f)) { delete appris[h]; noterRevue(h, 'site', site); }
  }
  await chrome.storage.local.set({ appris, memoire: mem });
};
// Une fois par jour : décisions contredites ou devenues inutiles abandonnées, anciennes décisions vérifiées, trois à la fois au plus.
const reviser = () => run(async () => {
  await memoirePrete();
  const t = Date.now();
  if (t >= (mem.tour || 0) && t - (mem.tour || 0) < JOUR) return;
  if (t - (mem.tour || t) > 14 * JOUR) mem.depuis = t; // navigateur resté fermé : l'absence des régies ne prouve rien
  mem.tour = t;
  const { appris = {} } = await chrome.storage.local.get('appris'), x = reviserAppris(appris, mem.h, t, mem.depuis);
  for (const [h, q] of x.oublier) { const m = mem.h[h] || {}; delete appris[h]; noterRevue(h, q, (q === 'site' ? m.x : q === 'style' ? m.c : [])?.at(-1)); }
  for (const h of x.essayer) appris[h].e = t;
  for (const h of x.arreter) { delete appris[h].e; souvenir(h, t).p = t; }
  for (const h of Object.keys(mem.h)) if (!appris[h]) delete mem.h[h];
  for (const [h, p] of Object.entries(mem.pardons)) if (t - p.t > PARDON * 4) delete mem.pardons[h];
  const change = x.oublier.length + x.essayer.length + x.arreter.length;
  await chrome.storage.local.set({ memoire: mem, ...(change ? { appris } : {}) });
  if (change) await apply();
});

// Pisteurs : chaque réponse d'un autre site est jugée sur ce qu'elle rend (apprentissage.js). Gardé en mémoire, écrit au plus
// toutes les quatre secondes. Vu sur trois sites, le serveur rejoint les régies apprises : visible et retirable dans le panneau.
const envoyes = new Map();
let pistes = null, ecrire = 0;
const pistesPretes = () => (pistes ? Promise.resolve(pistes) : chrome.storage.local.get('pistes').then((x) => pistes || (pistes = x.pistes || {})));
// Avant la lecture des exclusions, on s'abstient. Pas de lecture du stockage par requête.
let horsSuivi = null;
const pagesSuivi = new Map();
chrome.webNavigation.onCommitted.addListener(d => {
  if (d.frameId === 0) pagesSuivi.set(d.tabId, siteOf(hostOf(d.url)));
});
chrome.tabs.onRemoved.addListener(id => pagesSuivi.delete(id));
const reglerSuivi = off => {
  horsSuivi = off;
  envoyes.clear();
  if (!off.length) return;
  // Ne pas réutiliser les anciens votes d'un site coupé, même après redémarrage du service.
  pistesPretes().then(p => {
    let modifie = false;
    for (const [h, v] of Object.entries(p)) {
      const garder = v.s.filter(site => !offHere(site, off));
      if (garder.length === v.s.length) continue;
      modifie = true;
      if (garder.length) v.s = garder;
      else delete p[h];
    }
    if (modifie) return chrome.storage.local.set({ pistes: p });
  });
};
chrome.storage.onChanged.addListener((c, zone) => {
  if (zone === 'local' && c.off) reglerSuivi(c.off.newValue || []);
});
offList().then(off => { if (horsSuivi === null) reglerSuivi(off); });
const SUIVI = { urls: ['http://*/*', 'https://*/*'], types: ['image', 'ping', 'xmlhttprequest', 'stylesheet', 'font', 'media', 'sub_frame'] };
const tiersDe = (d) => {
  if (!horsSuivi || d.tabId < 0 || !d.initiator || !/^https?:/.test(d.initiator)) return null;
  const hote = hostOf(d.url).toLowerCase(), hs = siteOf(hote), hd = domaineOf(hote), site = siteOf(hostOf(d.initiator));
  if (horsSuivi.length) {
    const page = pagesSuivi.get(d.tabId);
    if (offHere(site, horsSuivi) || (page ? offHere(page, horsSuivi) : d.frameId !== 0)) return null;
  }
  return !site || hs === site || !hs.includes('.') || site === 'youtube.com' || NEVER.has(hd) || /^google\.[a-z.]+$/.test(hd) ? null : { hote, site };
};
chrome.webRequest.onBeforeSendHeaders.addListener((d) => {
  const c = (d.requestHeaders || []).find((h) => h.name.toLowerCase() === 'cookie');
  if (!c || !tiersDe(d)) return;
  envoyes.set(d.requestId, c.value);
  if (envoyes.size > 500) envoyes.delete(envoyes.keys().next().value);
}, SUIVI, ['requestHeaders', 'extraHeaders']);
chrome.webRequest.onHeadersReceived.addListener((d) => {
  const envoye = envoyes.get(d.requestId);
  envoyes.delete(d.requestId);
  const qui = tiersDe(d);
  if (!qui) return;
  const avis = jugerReponse(d, envoye);
  if (!avis) return;
  const essai = essais.size ? parmiNoms(essais, qui.hote) : '';
  if (essai) { // en vérification : sa première réponse qui dit quelque chose suffit
    essais.delete(essai);
    if (avis === 'piste') { learnHosts([essai], qui.site, true, 'piste'); return; }
    oublierAppris(essai, 'utile', qui.site);
  }
  const exclusions = horsSuivi;
  pistesPretes().then((p) => {
    if (exclusions !== horsSuivi) return;
    const v = p[qui.hote], ou = v ? v.s.slice() : [];
    if (v && (v.u || (avis === 'piste' && v.s.includes(qui.site)))) return; // rien de nouveau
    if (noterPiste(p, qui.hote, qui.site, avis, Date.now())) { learnHosts([qui.hote], qui.site, true, 'piste', ou); delete p[qui.hote]; }
    if (!ecrire) ecrire = setTimeout(() => { ecrire = 0; chrome.storage.local.set({ pistes: elaguerPistes(p, Date.now()) }); }, 4000);
  });
}, SUIVI, ['responseHeaders', 'extraHeaders']);

// Accélérateur : un site qui refuse les pages préparées, ou chez qui elles ne servent jamais, est laissé tranquille.
const prepares = suiviVite(), PAGES = { urls: ['http://*/*', 'https://*/*'], types: ['main_frame'] };
const laisserTranquille = (url) => run(async () => {
  const site = siteOf(hostOf(url)), t = Date.now(), { vite = {} } = await chrome.storage.local.get('vite');
  if (vite.coupe || !SITE_RX.test(site) || evites(vite.evite, t).some(([s]) => s === site)) return;
  await chrome.storage.local.set({ vite: { ...vite, evite: Object.fromEntries([[site, t], ...evites(vite.evite, t)]) } });
});
chrome.webRequest.onBeforeSendHeaders.addListener((d) => {
  if (!viteActif || d.method !== 'GET') return;
  const prepare = (d.requestHeaders || []).some((h) => h.name.toLowerCase() === 'sec-purpose' && /prefetch/.test(h.value || ''));
  if (prepares.envoi(d.requestId, siteOf(hostOf(d.url)), d.url, prepare)) laisserTranquille(d.url);
}, PAGES, ['requestHeaders', 'extraHeaders']);
chrome.webRequest.onHeadersReceived.addListener((d) => { if (prepares.reponse(d.requestId, d.statusCode)) laisserTranquille(d.url); }, PAGES);

// Lien de pub du site lui-même pris sur le fait : un onglet ouvert par ce site est passé par /mot/<jeton> du site
// avant d'aboutir chez une régie. Le début du chemin (/mot/) est retenu pour ce site, seulement suivi d'un jeton
// (20 caractères au moins, lettres et chiffres mêlés) : ses liens ordinaires (/go/boutique) restent libres.
function learnRedir(site, path, tabId) {
  const m = /^(\/[\w-]{1,24}\/)([A-Za-z0-9_-]{20,})\/?$/.exec(path || '');
  if (!m || !/\d/.test(m[2]) || !/[a-z]/i.test(m[2]) || !site || !SITE_RX.test(site)) return;
  run(async () => {
    const { redirs = {}, off = [] } = await chrome.storage.local.get(['redirs', 'off']);
    if (offHere(site, off)) return;
    const v = redirs[site] || { p: [], t: 0 };
    const nouveau = !v.p.includes(m[1]);
    if (nouveau) v.p = [...v.p, m[1]].slice(-4);
    v.t = Date.now();
    redirs[site] = v;
    const keys = Object.keys(redirs);
    if (keys.length > MAX_REDIRS) keys.sort((a, b) => redirs[a].t - redirs[b].t).slice(0, keys.length - MAX_REDIRS).forEach((k) => delete redirs[k]);
    await chrome.storage.local.set({ redirs });
    // La page qui l'a ouvert le sait tout de suite : le clic suivant n'ouvre déjà plus rien.
    if (nouveau) await donnerReglages(site, tabId);
  });
}

// ───────── Compteurs ─────────
// Un genre par chose réellement faite : pub et traceur (demandes arrêtées avant de partir), masque (emplacements cachés dans la page), popup,
// lien, sponsor, gagne (secondes), arnaque ; cookies : cookie (refusé, le site a fermé son bandeau), cookieAttente (refus demandé, sans
// confirmation), cookieMasque (bandeau caché, rien accepté), cookieEchec (resté à l'écran).
const ZERO = () => ({ pub: 0, traceur: 0, masque: 0, popup: 0 });
const arretes = (c) => (c.pub || 0) + (c.traceur || 0) + (c.masque || 0) + (c.avant || 0);
const perTab = new Map();
let total = ZERO();
// Bilan : un compte par jour, gardé un an sur cet ordinateur (« gagne » : secondes de sponsors passées).
let jours = {};
let signal = false; // alerte de panne pas encore lue : « ! » sur l'icône
const jourDe = (t = Date.now()) => { const d = new Date(t); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
const noterJour = (kind, n) => {
  const j = jourDe();
  if (!jours[j]) {
    jours[j] = {};
    const cles = Object.keys(jours).sort();
    for (const k of cles.slice(0, Math.max(0, cles.length - 370))) delete jours[k];
  }
  jours[j][kind] = (jours[j][kind] || 0) + n;
};
const loaded = (async () => {
  const s = await chrome.storage.session.get('tabs');
  for (const [k, v] of Object.entries(s.tabs || {})) perTab.set(Number(k), v);
  const l = await chrome.storage.local.get(['total', 'jours', 'alertes', 'comptes2']);
  signal = alertesEnCours(l.alertes, Date.now()).some((a) => !a.vu);
  total = l.total || ZERO();
  // Avant la 1.29, tout était compté comme une pub, et un bandeau seulement masqué comme un refus : les anciens nombres sont gardés à part.
  if (!l.comptes2) {
    for (const [k, a] of [['pub', 'avant'], ['cookie', 'cookieAvant']]) if (total[k]) { total[a] = total[k]; total[k] = 0; }
    chrome.storage.local.set({ comptes2: jourDe(), total });
  }
  jours = l.jours || {};
})();

let flushTimer = 0;
const flush = () => {
  flushTimer = 0;
  chrome.storage.session.set({ tabs: Object.fromEntries(perTab) });
  chrome.storage.local.set({ total, jours });
};

const badge = (tabId, c) => {
  const n = arretes(c) + (c.popup || 0);
  chrome.action.setBadgeText({ tabId, text: signal ? '!' : n ? (n > 999 ? '999+' : String(n)) : '' }).catch(() => {});
};
chrome.action.setBadgeBackgroundColor({ color: '#6D5DF6' });

async function bump(tabId, kind, n = 1) {
  await loaded;
  if (tabId >= 0) {
    const c = perTab.get(tabId) || ZERO();
    c[kind] = (c[kind] || 0) + n;
    perTab.set(tabId, c);
    badge(tabId, c);
  }
  total[kind] = (total[kind] || 0) + n;
  noterJour(kind, n);
  if (!flushTimer) flushTimer = setTimeout(flush, 1000);
  pontSoon();
}

chrome.webNavigation.onCommitted.addListener(async (d) => {
  if (d.frameId !== 0) return;
  await loaded;
  perTab.set(d.tabId, ZERO());
  badge(d.tabId, ZERO());
  if (!flushTimer) flushTimer = setTimeout(flush, 1000);
});
chrome.tabs.onRemoved.addListener((tabId) => { perTab.delete(tabId); born.delete(tabId); armed.delete(tabId); sansMur(tabId); });

// Demandes arrêtées par les règles réseau : comptées quand le navigateur annonce qu'il les a vraiment arrêtées. Une règle qui laisse passer
// n'en arrête aucune, elle ne peut donc plus être comptée. Le cadre ou l'image arrêtés sont repliés dans la page.
// « codesRegies » : empreintes des serveurs de pub des listes, pour séparer pubs et traceurs sans garder tous leurs noms en mémoire.
const code32 = (h) => { let c = 2166136261; for (let i = 0; i < h.length; i++) c = Math.imul(c ^ h.charCodeAt(i), 16777619); return c >>> 0; };
const emballer = (hotes) => {
  const o = new Uint8Array(Uint32Array.from(hotes, code32).sort().buffer), r = [];
  for (let i = 0; i < o.length; i += 8192) r.push(String.fromCharCode(...o.subarray(i, i + 8192)));
  return btoa(r.join(''));
};
const deballer = (t) => new Uint32Array(Uint8Array.from(atob(t || ''), (c) => c.charCodeAt(0)).buffer);
const codesDe = (r) => (r.genres ? { p: emballer(r.genres.pubs), t: emballer(r.genres.traceurs) } : null);
let codesRegies = null;
const codesPrets = () => codesRegies || (codesRegies = chrome.storage.local.get('regiesCodes').then(({ regiesCodes: r }) => (r ? { p: deballer(r.p), t: deballer(r.t) } : null), () => null));
const contient = (t, c) => { let a = 0, b = t.length - 1; while (a <= b) { const m = (a + b) >> 1; if (t[m] === c) return true; if (t[m] < c) a = m + 1; else b = m - 1; } return false; };
const PUB_CHEMIN = /(^|[/._-])(ads?|adserver|adservice|advert\w*|banners?|bannieres?|publicites?|pubs?|sponsors?|promo(tion)?s?)([/._-]|$)/i;
const genreDe = async (url) => {
  const h = hostOf(url), t = await codesPrets();
  if (!t) return 'pub';
  for (let x = h; x.includes('.'); x = x.slice(x.indexOf('.') + 1)) {
    if (learnedEverywhere.has(x)) return 'pub';
    const c = code32(x);
    if (contient(t.t, c)) return 'traceur';
    if (contient(t.p, c)) return 'pub';
  }
  try { return PUB_CHEMIN.test(new URL(url).pathname) ? 'pub' : 'traceur'; } catch (_) { return 'traceur'; }
};
chrome.webRequest.onErrorOccurred.addListener((d) => {
  if (d.error !== 'net::ERR_BLOCKED_BY_CLIENT' || d.type === 'main_frame' || /^(chrome|edge)-extension:/.test(d.initiator || '')) return;
  genreDe(d.url).then((k) => bump(d.tabId, k));
  observerArret(d);
  temoinSite(d.tabId, true);
  if (d.tabId < 0 || !['sub_frame', 'image', 'object', 'media'].includes(d.type)) return;
  const frameId = d.type === 'sub_frame' ? d.parentFrameId : d.frameId;
  if (frameId >= 0) chrome.tabs.sendMessage(d.tabId, { masquer: d.url }, { frameId }).catch(() => {});
}, { urls: ['http://*/*', 'https://*/*', 'ws://*/*', 'wss://*/*'] });
// Lien nettoyé en route (règles « liens ») : même page, des paramètres en moins, sans que le site ait répondu.
chrome.webRequest.onBeforeRedirect.addListener((d) => {
  if (d.statusCode !== 307 || !/internal/i.test(d.statusLine || '')) return;
  try { const a = new URL(d.url), b = new URL(d.redirectUrl); if (a.origin === b.origin && a.pathname === b.pathname && b.search.length < a.search.length) bump(-1, 'lien'); } catch (_) { /* rien */ }
}, { urls: ['http://*/*', 'https://*/*'], types: ['main_frame'] });

// ───────── Alerte de panne ─────────
// Témoignages : gardés le temps de la session du navigateur. Alertes : gardées, pour être encore là au prochain lancement.
const COULEUR = '#6D5DF6', COULEUR_ALERTE = '#D98200';
const NOMS_ZONES = { youtube: 'YouTube', shorts: 'les Shorts', twitch: 'Twitch', sites: 'plusieurs sites' };
const afficherSignal = async (alertes) => {
  const l = alertesEnCours(alertes, Date.now()).filter((a) => !a.vu);
  signal = l.length > 0;
  chrome.action.setBadgeBackgroundColor({ color: signal ? COULEUR_ALERTE : COULEUR }).catch(() => {});
  const z = l.find((a) => NOMS_ZONES[a.zone]);
  chrome.action.setTitle({ title: !signal ? 'AstraBlocker' : z ? `AstraBlocker : des pubs repassent sur ${NOMS_ZONES[z.zone]}` : 'AstraBlocker : listes à mettre à jour' }).catch(() => {});
  await loaded;
  for (const [id, c] of perTab) badge(id, c);
};
chrome.storage.local.get('alertes').then(({ alertes }) => { if (alertesEnCours(alertes, Date.now()).length) afficherSignal(alertes); });
// Une panne : tout ce qui peut la réparer est relu tout de suite, au plus une fois toutes les six heures par sujet.
const reparer = (zone) => {
  if (zone === 'youtube' || zone === 'shorts') chercheMarques().catch(() => {});
  if (zone === 'sites') majListes('panne');
  lireReparations(true);
};
let filePannes = Promise.resolve();
const surPannes = (f) => (filePannes = filePannes.then(async () => {
  const [{ temoins = {} }, { alertes = {}, reparations: rep = {} }] = await Promise.all([chrome.storage.session.get('temoins'), chrome.storage.local.get(['alertes', 'reparations'])]);
  if ((rep.coupe || []).includes('pannes')) return;
  const zone = f(temoins, alertes);
  await chrome.storage.session.set({ temoins });
  if (!zone) return;
  const [quoi, ou] = zone;
  if (quoi === 'panne') {
    const { reparePannes = {} } = await chrome.storage.session.get('reparePannes');
    if (Date.now() - (reparePannes[ou] || 0) > 6 * HEURE_MS) {
      reparePannes[ou] = Date.now();
      await chrome.storage.session.set({ reparePannes });
      if (ou !== 'listes') reparer(ou);
    }
  }
  await chrome.storage.local.set({ alertes });
  await afficherSignal(alertes);
}).catch((e) => console.warn('AstraBlocker : alerte de panne', e)));
const temoin = (zone, ok, cle) => surPannes((vus, alertes) => { const q = temoigner(vus, alertes, zone, ok, Date.now(), cle); return q && [q, zone]; });
// Sites ordinaires : un blocage réussi et un appel de pub qui aboutit sont comptés une fois par site et par heure. Le site n'est gardé
// que sous forme d'empreinte.
const ditsSites = new Map();
async function temoinSite(tabId, ok) {
  if (tabId < 0) return;
  const deja = ditsSites.get(tabId);
  if (ok && deja && Date.now() - deja < 60000) return; // une page bloque des dizaines de requêtes : une fois par minute suffit
  if (ok) ditsSites.set(tabId, Date.now());
  const tab = await chrome.tabs.get(tabId).catch(() => null);
  const h = tab && /^https?:/.test(tab.url || '') ? hostOf(tab.url) : '';
  if (!h || estYT(h) || /(^|\.)twitch\.tv$/.test(h)) return;
  const { off = [], doux = [], murs = {}, reparations: rep = {}, listesPub = {}, coupes } = await chrome.storage.local.get(['off', 'doux', 'murs', 'reparations', 'listesPub', 'coupes']);
  if (listesPub.coupe || !listesPub.t || isOff(h, off.concat(doux, rep.doux || [], coupesPour(coupes, 'listes'))) || murs[siteOf(h)] === true) return; // choix de l'utilisateur : pas une panne
  await temoin('sites', ok, empreinte(siteOf(h)));
}
chrome.webRequest.onCompleted.addListener((d) => {
  if (d.tabId >= 0 && d.statusCode === 200 && !(d.initiator || '').startsWith('chrome-extension:')) temoinSite(d.tabId, false).catch(() => {});
}, { urls: APPELS_PUB, types: ['script', 'xmlhttprequest', 'sub_frame'] });
chrome.tabs.onRemoved.addListener((id) => ditsSites.delete(id));
chrome.webNavigation.onCommitted.addListener((d) => { if (d.frameId === 0) ditsSites.delete(d.tabId); });

// ───────── Pont avec AstraHub ─────────
// Au plus toutes les deux minutes, et seulement si quelque chose a changé, l'extension donne à AstraHub ses compteurs
// et les régies apprises partout, par la messagerie native du navigateur (le navigateur lance AstraHub un instant,
// rien ne passe par Internet). AstraHub les affiche dans son hub Sécurité et peut les ajouter à son anti-pub.
// Sans AstraHub à jour sur ce PC, l'appel échoue sans bruit et l'extension n'insiste pas.
const PONT = 'com.astrahub.astrablocker';
const PONT_PAUSE = 120000;
let pontTimer = 0;
let pontAbsent = false;
const brand = () => {
  const b = ((navigator.userAgentData && navigator.userAgentData.brands) || []).map((x) => x.brand).join(' ');
  return /Edge/.test(b) ? 'Edge' : /Brave/.test(b) ? 'Brave' : /Google Chrome/.test(b) ? 'Chrome' : 'Chromium';
};
async function pont() {
  pontTimer = 0;
  if (pontAbsent) return;
  await loaded;
  const { appris = {}, off = [] } = await chrome.storage.local.get(['appris', 'off']);
  const msg = {
    // AstraHub connaît un seul nombre d'éléments bloqués, et un seul de cookies refusés.
    v: 1, version: chrome.runtime.getManifest().version, navigateur: brand(), total: { ...total, pub: arretes(total), cookie: (total.cookieAvant || 0) + (total.cookie || 0) }, coupes: off.length,
    jours: Object.fromEntries(Object.entries(jours).sort((a, b) => (a[0] < b[0] ? 1 : -1)).slice(0, 70).map(([j, v]) => [j, { ...v, pub: arretes(v) }])),
    appris: Object.keys(appris).length, partout: Object.entries(appris).filter(([, v]) => isGlobal(v)).map(([h]) => h).slice(0, 3000),
  };
  const sig = JSON.stringify(msg);
  const { pont: last = {} } = await chrome.storage.session.get('pont');
  if (last.sig === sig) return;
  try {
    const r = await chrome.runtime.sendNativeMessage(PONT, msg);
    if (r && r.ok) await chrome.storage.session.set({ pont: { sig, t: Date.now() } });
  } catch (_) {
    pontAbsent = true;
  }
}
const pontSoon = async () => {
  if (pontTimer || pontAbsent) return;
  pontTimer = -1;
  const { pont: last = {} } = await chrome.storage.session.get('pont');
  pontTimer = setTimeout(pont, Math.max(5000, PONT_PAUSE - (Date.now() - (last.t || 0))));
};

// ───────── Listes publiques ─────────
// Reçues une fois par jour (nouvel essai une heure après un échec), traduites par listes.js. Tant que les nouvelles ne
// sont pas complètes, les anciennes restent en place. « listesPub » : interrupteur du panneau, dates et nombres.
const JOUR = 86400000;
// Emplacements à masquer (chaque page) et régies (seulement quand une page ouvre une fenêtre) : lus à part, chacun à son besoin.
let listesMem = null, regiesMem = null;
// L'utilisateur peut changer d'avis pendant un long travail (réception, tri, sauvegarde). Chaque bascule change le numéro : le travail
// commencé avant s'arrête et n'écrit plus rien, puis la bascule range derrière lui. Son choix a toujours le dernier mot.
const choix = { listes: 0, avancees: 0, bouclier: 0 };
let arretMaj = null; // arrête la réception en cours
const seulListes = async (f) => {
  while (majEnCours) await majEnCours;
  return (majEnCours = f().finally(() => { majEnCours = null; }));
};
const VIDE = () => ({ m: { precis: {}, sauf: {}, complexes: {}, libres: [], jetons: new Set(), sansGen: new Set(), sansTout: new Set() } });
const regiesPretes = () => (regiesMem || (regiesMem = chrome.storage.local.get('listesRegies').then(({ listesRegies = '' }) => new Set(listesRegies.split(' ')), () => new Set())));
const listesPretes = () => (listesMem || (listesMem = chrome.storage.local.get('listesMasques').then(({ listesMasques: m }) => (m ? {
  m: { complexes: {}, libres: [], ...m, jetons: new Set(m.jetons), sansGen: new Set(m.sansGen), sansTout: new Set(m.sansTout) },
} : VIDE()), VIDE)));
// Tous les numéros possibles sont retirés d'un coup (le navigateur ignore ceux qui n'existent pas) : lui redemander les règles
// en place ferait relire tous leurs domaines, seulement pour connaître leurs numéros. « plages » : posées par compilerListes 1.23.2.
const PLAGE = 30000;
async function poserRegles(ajout) {
  const dnr = chrome.declarativeNetRequest;
  const { reglesPlages } = await chrome.storage.local.get('reglesPlages');
  const anciennes = reglesPlages ? [LISTES_BASE, LISTES_EXC].flatMap((b) => Array.from({ length: PLAGE }, (_, i) => b + i))
    : (await dnr.getDynamicRules()).filter((r) => r.id >= LISTES_BASE).map((r) => r.id);
  // Une seule règle refusée fait échouer tout le lot : elle est retirée et le lot est reposé.
  for (let essai = 0; ; essai++) {
    try { await dnr.updateDynamicRules({ removeRuleIds: anciennes, addRules: ajout }); if (!reglesPlages) await chrome.storage.local.set({ reglesPlages: 1 }); return ajout.length; } catch (e) {
      const m = /rule with id (\d+)/i.exec(String(e));
      if (!m || essai >= 60) throw e;
      ajout = ajout.filter((r) => r.id !== Number(m[1]));
    }
  }
}
// Une liste publique, ou sa copie de secours quand son serveur ne la donne plus.
const recevoir = async (l, arret) => {
  for (const u of [l.url, l.secours]) {
    if (!u || arret?.aborted) continue;
    try {
      const r = await fetch(u, { cache: 'no-cache', credentials: 'omit', referrerPolicy: 'no-referrer', signal: AbortSignal.any([AbortSignal.timeout(60000), ...(arret ? [arret] : [])]) });
      const texte = r.ok ? await r.text() : '';
      if (texte.length > 5000 && texte.length < 6e7 && !/^\s*</.test(texte)) return texte;
    } catch (_) { /* copie suivante */ }
  }
  return '';
};
// Listes gardées pour revenir en arrière : les actuelles, et les dernières qui ont tenu une journée sans casser de site. Compressées
// (environ 6 Mo chacune), dans une base à part, lues seulement pour un retour. Première ligne : tout sauf les règles du navigateur, avec le
// texte des listes d'où viennent les règles avancées (« fines ») : un retour remet les deux ensemble.
const versions = (mode, f) => new Promise((ok, non) => {
  const d = indexedDB.open('astra-listes', 1);
  d.onupgradeneeded = () => d.result.createObjectStore('versions');
  d.onerror = () => non(d.error);
  d.onsuccess = () => {
    const b = d.result, t = b.transaction('versions', mode), q = f(t.objectStore('versions'));
    t.oncomplete = () => { b.close(); ok(q && q.result); };
    t.onerror = t.onabort = () => { b.close(); non(t.error); };
  };
});
const garderVersion = async (t, etat, r) => {
  const { cassesListes: l = [] } = await chrome.storage.local.get('cassesListes');
  const tenu = etat.actuelle && t - etat.actuelle > 20 * 3600000 && !l.some((x) => x.t >= etat.actuelle);
  const sure = tenu ? etat.actuelle : etat.sure || 0;
  const enc = new TextEncoder();
  let i = -1;
  const flux = new ReadableStream({ async pull(c) { // par petits morceaux : jamais tout le texte d'un coup en mémoire
    await souffler();
    if (i < 0) { c.enqueue(enc.encode(JSON.stringify({ t, domaines: r.domaines, listes: r.listes, regies: r.regies, genres: r.genres, masques: r.masques, fines: r.fines }))); i = 0; return; }
    if (i >= r.regles.length) { c.close(); return; }
    c.enqueue(enc.encode(r.regles.slice(i, i + 20).map((x) => '\n' + JSON.stringify(x)).join('')));
    i += 20;
  } });
  const gz = await new Response(flux.pipeThrough(new CompressionStream('gzip'))).arrayBuffer();
  await versions('readwrite', (s) => {
    s.put(gz, t);
    const q = s.getAllKeys();
    q.onsuccess = () => { for (const k of q.result) if (k !== t && k !== sure) s.delete(k); };
  });
  return { actuelle: t, sure };
};
const lireVersion = async (k) => {
  const gz = await versions('readonly', (s) => s.get(k));
  return gz ? new Blob([gz]).stream().pipeThrough(new DecompressionStream('gzip')).pipeThrough(new TextDecoderStream()) : null;
};
const teteVersion = async (k) => { // la première ligne seulement
  const flux = await lireVersion(k);
  if (!flux) return null;
  let t = '';
  for (const l = flux.getReader(); ;) {
    const { value, done } = await l.read();
    if (value) t += value;
    const i = done ? t.length : value.includes('\n') ? t.indexOf('\n') : -1;
    if (i >= 0) { l.cancel().catch(() => {}); return JSON.parse(t.slice(0, i)); }
  }
};
// Remet les dernières listes sûres, règles avancées comprises, et attend deux jours avant de reprendre les nouvelles, le temps que leurs
// auteurs corrigent. « retour » : commencé ; un retour interrompu (navigateur fermé) est repris au lancement suivant.
const revenirListes = (auto) => seulListes(async () => {
  const n0 = choix.listes, { listesPub: etat = {} } = await chrome.storage.local.get('listesPub');
  if (etat.coupe || !etat.sure || (etat.sure === etat.actuelle && !etat.retour)) return false;
  const flux = await lireVersion(etat.sure);
  if (!flux) return false;
  const lignes = (await new Response(flux.pipeThrough(new TextEncoderStream())).text()).split('\n');
  const tete = JSON.parse(lignes[0]);
  const regles = [];
  for (let i = 1; i < lignes.length; i++) { regles.push(JSON.parse(lignes[i])); if (!(i % 300)) await souffler(); }
  if (n0 !== choix.listes) return false;
  await chrome.storage.local.set({ listesPub: { ...etat, retour: true, auto: !!auto } });
  const n = await poserRegles(regles), gel = Date.now() + 2 * JOUR;
  await remettreAvancees(tete.fines, gel);
  if (n0 !== choix.listes) return false;
  await chrome.storage.local.set({
    listesRegies: tete.regies.join(' '), regiesCodes: codesDe(tete), listesMasques: tete.masques, cassesListes: [],
    listesPub: { version: etat.version, essai: tete.t, t: tete.t, domaines: tete.domaines, regles: n, listes: tete.listes, actuelle: etat.sure, sure: etat.sure, gel, auto: !!auto },
  });
  listesMem = regiesMem = codesRegies = null;
  return true;
}).catch((e) => { console.warn('AstraBlocker : retour des listes', e); return false; });
// Site cassé par le blocage des adresses, d'après la réponse de l'utilisateur. Trois sites différents depuis les dernières listes :
// ce sont elles qui sont en cause, les précédentes reviennent.
const noterCasse = async (site) => {
  const t = Date.now(), { cassesListes = [], listesPub: etat = {} } = await chrome.storage.local.get(['cassesListes', 'listesPub']);
  const l = [...cassesListes.filter((x) => x.site !== site && t - x.t < 2 * JOUR), { site, t }].slice(-20);
  await chrome.storage.local.set({ cassesListes: l });
  if (etat.actuelle && l.filter((x) => x.t >= etat.actuelle).length >= 3) revenirListes(true);
};
let majEnCours = null, listesJugees = 0;
// « mode » : rien (une fois par jour), 'panne' (alerte : sans attendre le lendemain), ou l'utilisateur, seul à pouvoir reprendre les
// nouvelles listes avant la fin de l'attente qui suit un retour en arrière.
const majListes = (mode) => (majEnCours || (majEnCours = (async () => {
  const n0 = choix.listes, arrete = () => n0 !== choix.listes, arret = (arretMaj = new AbortController()).signal;
  const { listesPub: etat = {} } = await chrome.storage.local.get('listesPub');
  const version = chrome.runtime.getManifest().version, age = Date.now() - (etat.t || 0);
  if (etat.coupe || arrete()) return;
  if ((!mode || mode === 'panne') && Date.now() < (etat.gel || 0)) return;
  if (!mode && etat.version === version && (age < JOUR || Date.now() - (etat.essai || 0) < 3600000)) return;
  await chrome.storage.local.set({ listesPub: { ...etat, version, essai: Date.now() } });
  const recues = await Promise.all(LISTES_PUB.map(async (l) => {
    const texte = await recevoir(l, arret);
    // Une grande liste tombée à moins de la moitié de sa taille est abîmée à la source : comme si elle manquait, une semaine au plus.
    const avant = (etat.tailles || {})[l.nom] || 0;
    return texte && !(avant > 200000 && texte.length < avant / 2 && age < 7 * JOUR) ? { ...l, texte } : null;
  }));
  if (arrete()) return;
  const bonnes = recues.filter(Boolean);
  // Sans les listes principales ou celle des exceptions, un site pourrait casser : on garde les précédentes.
  if (!recues[0] || !recues.at(-1) || bonnes.length < LISTES_PUB.length - 2) return;
  // Une grande liste manque : les précédentes restent, une semaine au plus, si leurs règles sont bien encore en place.
  if (etat.t && etat.version === version && age < 7 * JOUR && LISTES_PUB.some((l, i) => l.domaines && !recues[i])) {
    const enPlace = (await chrome.declarativeNetRequest.getDynamicRules()).filter((r) => r.id >= LISTES_BASE).length;
    if (enPlace > (etat.regles || 0) / 2) return;
  }
  const place = (chrome.declarativeNetRequest.MAX_NUMBER_OF_DYNAMIC_RULES || 5000) - 2500; // reste : régies apprises
  const r = await compilerListes(bonnes, place);
  // Bien plus petites que la veille : listes abîmées à la source, les précédentes restent (une semaine au plus), qui que ce soit qui demande.
  if (age < 7 * JOUR && r.domaines < (etat.domaines || 0) * 0.6) return;
  if (arrete()) return;
  const n = await poserRegles(r.regles);
  if (arrete()) return; // listes coupées entre-temps : l'interrupteur attend la fin de ce travail pour tout retirer
  const fines = bonnes.filter((l) => AVANCEES_LISTES.test(l.nom)).map((l) => l.texte);
  const gardees = await garderVersion(Date.now(), etat, { ...r, fines, listes: bonnes.length }).catch((e) => { console.warn('AstraBlocker : version des listes', e); return { actuelle: 0, sure: 0 }; });
  if (arrete()) return;
  await chrome.storage.local.set({
    listesRegies: r.regies.join(' '), regiesCodes: codesDe(r), listesMasques: r.masques,
    listesPub: { version, essai: Date.now(), t: Date.now() - (bonnes.length < LISTES_PUB.length ? JOUR - 3600000 : 0), domaines: r.domaines, regles: n, listes: bonnes.length, tailles: Object.fromEntries(bonnes.map((l) => [l.nom, l.texte.length])), ...gardees },
  });
  listesMem = regiesMem = codesRegies = null;
  await rangerAvancees(fines);
})().catch((e) => console.warn('AstraBlocker : listes publiques', e)).finally(() => {
  majEnCours = null;
  if (navigator.onLine === false || Date.now() - listesJugees < 600000) return;
  listesJugees = Date.now();
  chrome.storage.local.get('listesPub').then(({ listesPub = {} }) => surPannes((_, alertes) => { const q = temoinListes(alertes, listesPub, Date.now()); return q && [q, 'listes']; }));
})));
// Listes déjà en place : la mise à jour attend 20 secondes, pour ne jamais tomber pendant le lancement du navigateur.
let majPrevue = 0, enquete = null; // « enquete » : recherche « Ce site marche mal » en cours
const majTranquille = async () => {
  if (enquete && Date.now() - enquete.t > ENQUETE_MAX) abandonner();
  if (majPrevue || majEnCours) return;
  const { listesPub: etat = {}, avancees: a = {} } = await chrome.storage.local.get(['listesPub', 'avancees']);
  lireReparations();
  if (etat.coupe && etat.aVider) { basculerListes(false); return; } // coupées juste avant la fermeture du navigateur : le ménage reste à finir
  if (etat.retour) { revenirListes(etat.auto); return; }
  // Règles avancées : jamais reçues, ou à relire chaque jour quand les listes publiques, qui s'en chargent d'habitude, sont coupées.
  if (a.on && Date.now() - (a.echec || 0) > 3600000 && !(a.pause > Date.now()) && (etat.coupe ? Date.now() - (a.t || 0) > JOUR : !a.n && etat.t)) majAvancees();
  if (!etat.t) majListes().then(majBouclier).then(reviser);
  else if (!majPrevue) majPrevue = setTimeout(() => { majPrevue = 0; majListes().then(majBouclier).then(reviser); }, 20000);
};
majTranquille();
chrome.webNavigation.onCommitted.addListener((d) => { if (d.frameId === 0) majTranquille(); });

// Emplacements vides : règles propres au site dès l'arrivée sur la page, puis noms de classes signalés par masques.js.
const cacher = (tabId, doc, sels) => { // doc : ce document précis, jamais la page suivante du même onglet
  if (!sels.length) return;
  const css = sels.map((s) => s + '{display:none!important}').join('\n'); // une règle par sélecteur : un refusé n'annule pas les autres
  chrome.scripting.insertCSS({ target: { tabId, documentIds: [doc] }, css, origin: 'USER' }).catch(() => {});
};
// Sites où rien n'est masqué : coupés, ou traités en douceur.
const sansMasques = async () => {
  const { off = [], doux = [], reparations: rep = {}, coupes } = await chrome.storage.local.get(['off', 'doux', 'reparations', 'coupes']);
  return off.concat(doux, rep.doux || [], coupesPour(coupes, 'page'));
};
const pourHote = (m, h) => Object.entries(m || {}).flatMap(([k, l]) => (h === k || h.endsWith('.' + k) ? l : []));
const estYT = (h) => /(^|\.)youtube(-nocookie)?\.com$/.test(h);
chrome.webNavigation.onCommitted.addListener(async (d) => {
  const h = hostOf(d.url);
  if (!/^https?:/.test(d.url) || estYT(h)) return;
  const [{ m }, off, rep] = await Promise.all([listesPretes(), sansMasques(), reparations()]);
  if (isOff(h, off) || (d.frameId && await lecteurExempte('page', h, d.tabId))) return;
  const montrer = pourHote(rep.montrer, h), p = masquesPour(m, h);
  // Les règles sans repère (« libres ») : page principale seulement. Les poser aussi dans chaque petit cadre coûtait 1 à 2 ms par cadre.
  cacher(d.tabId, d.documentId, [...p.css, ...(p.generique && d.frameId === 0 ? m.libres.filter((x) => !p.non.has(x)) : [])].filter((x) => !montrer.includes(x)).concat(pourHote(rep.masquer, h)));
});
async function masquerJetons(l, sender) {
  const h = hostOf(sender.url || '') || hostOf(sender.origin || '');
  if (!h || estYT(h)) return;
  const [{ m }, off, rep] = await Promise.all([listesPretes(), sansMasques(), reparations()]);
  const montrer = pourHote(rep.montrer, h);
  if (isOff(h, off) || isOff(hostOf((sender.tab && sender.tab.url) || ''), off)) return;
  const trouves = [], fins = (k) => { if (Object.hasOwn(m.complexes, k)) trouves.push(...m.complexes[k]); };
  for (const s of l) {
    if (typeof s !== 'string') continue;
    if (s.startsWith('//')) { fins(s); for (let i = s.indexOf('.'); i > 0; i = s.indexOf('.', i + 1)) fins('//*.' + s.slice(i + 1)); } // serveur d'un lien
    else if (m.jetons.has(s)) trouves.push(s); else fins(s);
  }
  if (!trouves.length) return;
  const p = masquesPour(m, h), sels = trouves.filter((s) => !p.non.has(s) && !montrer.includes(s));
  if (!p.generique) return;
  cacher(sender.tab.id, sender.documentId, sels);
  return sels;
}

// ───────── Règles de l'utilisateur ─────────
// Ce qu'il a masqué (« caches ») ou bloqué (« sources ») lui-même, site par site, YouTube compris. Une source bloquée ici ne l'est jamais
// ailleurs, et n'apprend rien à AstraBlocker. La dernière modification de chaque site peut être annulée.
const selecteurSur = (s) => typeof s === 'string' && s.length > 1 && s.length < 600 && !/[{}]|\/\*|<\//.test(s);
const reglesDe = async (site) => {
  const { caches = {}, sources = {}, avantRegles = {} } = await chrome.storage.local.get(['caches', 'sources', 'avantRegles']);
  return { caches, sources, avantRegles, regles: { masques: caches[site] || [], sources: sources[site] || [] }, derniere: avantRegles[site] || null };
};
const cssPerso = (s) => ({ css: s + '{display:none!important}', origin: 'USER' });
// Posées ou retirées tout de suite dans les onglets ouverts sur ce site.
const majOnglets = async (site, avant, apres) => {
  const plus = apres.filter((s) => !avant.includes(s)), moins = avant.filter((s) => !apres.includes(s));
  if (!plus.length && !moins.length) return;
  for (const t of await chrome.tabs.query({ url: ['http://*/*', 'https://*/*'], discarded: false })) {
    if (siteOfTab(t) !== site) continue;
    for (const s of moins) chrome.scripting.removeCSS({ target: { tabId: t.id }, ...cssPerso(s) }).catch(() => {});
    for (const s of plus) chrome.scripting.insertCSS({ target: { tabId: t.id }, ...cssPerso(s) }).catch(() => {});
  }
};
const poserRegle = async (site, x, r, derniere) => {
  const avant = x.regles, a = { ...x.avantRegles };
  delete a[site];
  if (derniere) a[site] = derniere;
  for (const [o, l] of [[x.caches, r.masques.slice(-200)], [x.sources, r.sources.slice(-50)]]) if (l.length) o[site] = l; else delete o[site];
  await chrome.storage.local.set({ caches: x.caches, sources: x.sources, avantRegles: Object.fromEntries(Object.entries(a).slice(-20)) }); // 20 sites, le plus récent en dernier
  await majOnglets(site, avant.masques, x.caches[site] || []);
  if (JSON.stringify(avant.sources) !== JSON.stringify(x.sources[site] || [])) await apply();
};
const changerRegles = (site, f) => new Promise((ok, non) => run(() => (async () => {
  const x = await reglesDe(site), r = structuredClone(x.regles);
  f(r);
  if (JSON.stringify(r) !== JSON.stringify(x.regles)) await poserRegle(site, x, r, x.regles);
})().then(ok, non)));
const annulerRegle = (site) => new Promise((ok, non) => run(() => (async () => {
  const x = await reglesDe(site);
  if (x.derniere) await poserRegle(site, x, structuredClone(x.derniere), null);
})().then(ok, non)));
chrome.webNavigation.onCommitted.addListener(async (d) => {
  if (d.frameId !== 0 || !/^https?:/.test(d.url)) return;
  const h = hostOf(d.url), { caches = {} } = await chrome.storage.local.get('caches'), l = caches[siteOf(h)];
  if (!l || isOff(h, await sansMasques())) return;
  for (const s of l) chrome.scripting.insertCSS({ target: { tabId: d.tabId, documentIds: [d.documentId] }, ...cssPerso(s) }).catch(() => {});
});

// ───────── Copier le lien propre ─────────
let piste = null;
const paramsPiste = () => piste || (piste = fetch(chrome.runtime.getURL('liens.json')).then((r) => r.json()).then((l) => new Set(l.find((r) => r.action.redirect).action.redirect.transform.queryTransform.removeParams)));
const MENUS = [['lien', 'Copier le lien propre', ['link']], ['page', 'Copier le lien propre de cette page', ['page', 'frame', 'selection', 'image', 'video']], ['lire', 'Lire cet article (mode lecture)', ['page', 'selection', 'image']]];
chrome.runtime.onInstalled.addListener(() => chrome.contextMenus.removeAll(() => { for (const [id, title, contexts] of MENUS) chrome.contextMenus.create({ id, title, contexts, documentUrlPatterns: ['http://*/*', 'https://*/*'] }, () => void chrome.runtime.lastError); }));
// Dans la page : copie, puis dit ce qui a été retiré et gardé. Sans droit supplémentaire : si le navigateur veut un geste plus récent que
// le clic droit, le message garde un bouton « Copier ».
// Sans texte à copier : le message seul.
const copierIci = async (texte, titre, lignes) => {
  const copier = async () => {
    try { await navigator.clipboard.writeText(texte); return true; } catch (_) { /* page en http, ou geste trop ancien */ }
    const t = document.createElement('textarea'), avant = document.activeElement;
    t.value = texte;
    t.readOnly = true;
    t.style.cssText = 'position:fixed;top:0;opacity:0';
    document.documentElement.append(t);
    t.focus({ preventScroll: true });
    t.select();
    let ok = false;
    try { ok = document.execCommand('copy'); } catch (_) { /* refusé */ }
    t.remove();
    if (avant && avant.focus) avant.focus({ preventScroll: true });
    return ok;
  };
  document.querySelector('[data-astra-lien]')?.remove();
  const hote = document.createElement('div'), r = hote.attachShadow({ mode: 'closed' }), d = document.createElement('div');
  hote.setAttribute('data-astra-lien', '');
  hote.style.cssText = 'all:initial!important;position:fixed!important;right:16px!important;bottom:16px!important;z-index:2147483647!important';
  d.setAttribute('role', 'status');
  d.style.cssText = 'font:13px/1.45 "Segoe UI",system-ui,sans-serif;color:#f4f4f7;background:#1c1c24;border:1px solid #3a3a48;border-radius:10px;padding:12px 14px;max-width:340px;overflow-wrap:anywhere;box-shadow:0 8px 28px rgba(0,0,0,.4)';
  r.append(d);
  let fin = 0;
  const dire = (ok) => {
    d.textContent = '';
    const b = document.createElement('b');
    b.textContent = ok ? titre : 'Lien propre prêt';
    d.append(b);
    for (const l of lignes) { const p = document.createElement('div'); p.textContent = l; p.style.marginTop = '4px'; d.append(p); }
    if (!ok) {
      const c = document.createElement('button');
      c.textContent = 'Copier';
      c.style.cssText = 'all:unset;display:block;margin-top:8px;padding:6px 12px;border-radius:7px;background:#5a4be0;color:#fff;cursor:pointer';
      c.onclick = async (e) => { if (e.isTrusted) dire(await copier()); };
      d.append(c);
    }
    clearTimeout(fin);
    fin = setTimeout(() => hote.remove(), ok ? 6000 : 15000);
  };
  const ok = !texte || await copier();
  document.documentElement.append(hote);
  dire(ok);
  return ok;
};
const motsLien = (r) => {
  const l = (x) => x.slice(0, 8).map((n) => n.slice(0, 40)).join(', ') + (x.length > 8 ? '…' : '');
  if (r.protege) return ['Lien copié tel quel', [r.protege === 'jeton' ? 'Il contient un code personnel ou une signature : y toucher le casserait. Évitez de le partager.' : 'C\'est une page de connexion, de paiement ou de téléchargement : rien n\'est retiré.']];
  const lignes = [r.detour && `Détour retiré : ${r.detour}`, r.retires.length && `Retiré : ${l(r.retires)}`, r.gardes.length && `Gardé, car la page peut en avoir besoin : ${l(r.gardes)}`].filter(Boolean);
  return r.detour || r.retires.length ? ['Lien propre copié', lignes] : ['Lien copié : il était déjà propre', []];
};
chrome.contextMenus.onClicked.addListener(async (info, tab) => {
  if (info.menuItemId === 'lire') {
    if (!tab) return;
    const [x] = await chrome.scripting.executeScript({ target: { tabId: tab.id }, files: ['lecture.js'] }).catch(() => []);
    if (x && x.result && x.result.ok === false) chrome.scripting.executeScript({ target: { tabId: tab.id }, func: copierIci, args: ['', 'Mode lecture', ['Aucun article trouvé sur cette page.']] }).catch(() => {});
    return;
  }
  const r = lienPropre(info.menuItemId === 'lien' ? info.linkUrl : info.pageUrl || (tab && tab.url), await paramsPiste());
  if (!r || !tab) return;
  chrome.scripting.executeScript({ target: { tabId: tab.id }, func: copierIci, args: [r.propre, ...motsLien(r)] }).catch(() => {});
});

// ───────── Réparations publiées ─────────
const reparations = async () => (await chrome.storage.local.get('reparations')).reparations || {};
let repEnCours = false;
// Retirer aussi les marques injectées dans le cache partagé, sans effacer les autres sources.
async function poserReparations(avant, neuf) {
  if (JSON.stringify(neuf) === JSON.stringify(avant)) return;
  const changement = { reparations: neuf };
  const anciennes = avant.youtube?.marques || [], nouvelles = neuf.youtube.marques;
  if (anciennes.length || nouvelles.length) {
    const { marquesYT: m = {} } = await chrome.storage.local.get('marquesYT');
    const autres = (m.liste || []).filter(x => !anciennes.includes(x));
    const liste = [...new Set([...nouvelles, ...autres])].slice(0, 12);
    changement.marquesYT = { ...m, liste };
    if (anciennes.includes(m.bonne) && !liste.includes(m.bonne)) changement.marquesYT.bonne = null;
  }
  await chrome.storage.local.set(changement);
  run(apply);
}
async function lireReparations(force) {
  if (repEnCours) return;
  repEnCours = true;
  try {
    const { repLu = 0, repVersion, repN = 0, reparations: cache = {} } = await chrome.storage.local.get(['repLu', 'repVersion', 'repN', 'reparations']);
    const pour = chrome.runtime.getManifest().version;
    let avant = cache;
    // Périmées, reçues avant que la signature soit exigée, ou signées par une clé retirée depuis : oubliées.
    if ((cache.max && !versionAuMoins(cache.max, pour)) || (Object.keys(cache).length && !CLES_REPARATIONS.some((c) => c.id === cache.cle))) {
      avant = { ...validerReparations({ v: 1 }, pour), pour };
      await poserReparations(cache, avant);
    }
    if (!force && Date.now() - repLu < 6 * 3600000 && repVersion === pour) return;
    await chrome.storage.local.set({ repLu: Date.now(), repVersion: pour });
    const r = await fetch(REPARATIONS_URL, { cache: 'no-cache', credentials: 'omit', referrerPolicy: 'no-referrer', signal: AbortSignal.timeout(15000) });
    // Un retrait passe par un document valide aux listes vides, jamais par un échec de lecture.
    if (!r.ok) return;
    const texte = await r.text();
    if (!texte || texte.length >= 200000) return;
    const doc = JSON.parse(texte), cle = await signataire(doc);
    if (!cle) return;
    const lues = validerReparations(doc, pour, true);
    if (!lues || lues.n < repN) return; // un vieux fichier remis en ligne garde une bonne signature, mais son numéro est dépassé
    await poserReparations(avant, { ...lues, cle, pour });
    await chrome.storage.local.set({ repN: lues.n });
  } catch (_) { /* sans réseau : revu plus tard */ } finally { repEnCours = false; }
}

// ───────── Bouclier anti-arnaque ─────────
let boucEnCours = null;
const recevoirNoms = async (l, noms) => {
  for (const u of [l.url, l.secours]) {
    try {
      const r = await fetch(u, { cache: 'no-cache', credentials: 'omit', referrerPolicy: 'no-referrer', signal: AbortSignal.timeout(60000) });
      const n = r.ok ? await noms.lire(r.body) : 0;
      if (n) return n;
    } catch (_) { /* copie suivante */ }
  }
  return 0;
};
const majBouclier = (force) => (boucEnCours || (boucEnCours = (async () => {
  const n0 = choix.bouclier, { bouclier: e = {} } = await chrome.storage.local.get('bouclier');
  if (n0 !== choix.bouclier || e.coupe || (force !== true && (Date.now() - (e.t || 0) < JOUR || Date.now() - (e.essai || 0) < 3600000))) return;
  await chrome.storage.local.set({ bouclier: { ...e, essai: Date.now() } });
  const noms = recueil();
  for (const l of ARNAQUES) if (await recevoirNoms(l, noms) < l.min) return; // liste absente ou tronquée : l'ancienne reste
  await ecrireBase('arnaques', (await rangerTiroirs(noms.codes())).map((t, i) => [i, t]));
  if (n0 !== choix.bouclier) return; // coupé pendant la réception : l'interrupteur vide derrière
  await chrome.storage.local.set({ bouclier: { t: Date.now(), essai: Date.now(), n: noms.n } });
})().catch((x) => console.warn('AstraBlocker : bouclier', x)).finally(() => { boucEnCours = null; })));
const quittes = new Map(); // onglet -> « Revenir » cliqué
const avertis = new Map(); // onglet -> dernier nom vérifié, pour ne pas chercher deux fois la même page
const arrivees = new Map(), precedents = new Map(); // onglet -> heure d'arrivée sur ce site ; dernière page d'un autre site où l'on est resté
// Fenêtre ouverte par une page : refermée, elle n'a rien demandé à l'utilisateur.
const fermerSiNee = (tabId) => {
  if (!born.has(tabId)) return false;
  const b = born.get(tabId);
  born.delete(tabId);
  sansMur(tabId);
  chrome.tabs.remove(tabId).catch(() => {});
  bump(b.src, 'popup');
  return true;
};
async function verifierArnaque(d) {
  if (d.frameId !== 0 || d.tabId < 0 || !/^https?:/.test(d.url) || d.documentLifecycle === 'prerender') return; // page préparée d'avance : vue quand elle s'affiche
  const h = hostOf(d.url).toLowerCase().replace(/\.$/, '');
  if (!h || avertis.get(d.tabId) === h) return;
  avertis.set(d.tabId, h);
  // Tout est demandé en même temps : l'avertissement doit passer avant la page. L'adresse d'avant sert au bouton « Revenir ».
  const [{ bouclier: e = {}, confiance = [], off = [], reparations: rep = {} }, quoi, onglet] = await Promise.all([
    chrome.storage.local.get(['bouclier', 'confiance', 'off', 'reparations']), estArnaque(h, siteOf(h)), chrome.tabs.get(d.tabId).catch(() => null)]);
  const avant = onglet && /^https?:/.test(onglet.url || '') && hostOf(onglet.url).toLowerCase() !== h ? onglet.url : '';
  // Une page traversée en un éclair (redirection de pub) n'est pas un endroit où revenir.
  if (avant && Date.now() - (arrivees.get(d.tabId) || 0) > 3000) precedents.set(d.tabId, avant);
  arrivees.set(d.tabId, Date.now());
  if (e.coupe || rep.coupe?.includes('bouclier') || isOff(h, off) || isOff(h, confiance) || isOff(h, rep.laisser || [])) return;
  if (!quoi || avertis.get(d.tabId) !== h) return;
  bump(-1, 'arnaque');
  if (fermerSiNee(d.tabId)) return;
  if (Date.now() - (quittes.get(d.tabId) || 0) < 3000) { chrome.tabs.update(d.tabId, { url: 'chrome://newtab/' }).catch(() => {}); return; } // « Revenir » ne ramène jamais au site dangereux
  const q = new URLSearchParams({ u: d.url, g: quoi.genre, ...(quoi.vrai ? { v: quoi.vrai } : {}), ...(quoi.marque ? { m: quoi.marque } : {}), ...(avant ? { r: avant } : {}) });
  chrome.tabs.update(d.tabId, { url: chrome.runtime.getURL('arnaque.html') + '#' + q }).catch(() => {});
}
// Fausse alerte Windows reconnue dans une page (alertes.js). Rend « vider » (un cadre de pub : lui seul est effacé),
// « laisser », « quitter » (la page est prête à être quittée une fois ce mot reçu), ou rien.
async function fausseAlerte(m, sender) {
  const id = sender.tab.id, h = hostOf(sender.tab.url || sender.url).toLowerCase();
  const { bouclier: e = {}, confiance = [], off = [], reparations: rep = {} } = await chrome.storage.local.get(['bouclier', 'confiance', 'off', 'reparations']);
  if (!['appel', 'virus', 'commande'].includes(m.fausseAlerte) || e.coupe || rep.coupe?.includes('bouclier') || [off, confiance, rep.laisser || []].some((l) => isOff(h, l))) return 'laisser';
  const vider = sender.frameId && !(m.l * m.h > 0.7 * sender.tab.width * sender.tab.height);
  if (!vider && m.pret !== true) return 'quitter';
  bump(-1, 'arnaque');
  if (vider) return 'vider';
  if (fermerSiNee(id)) return '';
  const avant = [precedents.get(id), m.d].find((u) => typeof u === 'string' && /^https?:\/\//.test(u) && hostOf(u).toLowerCase() !== h) || '';
  const q = new URLSearchParams({ u: sender.tab.url || sender.url, g: m.fausseAlerte, ...(avant ? { r: avant } : {}) });
  await chrome.tabs.update(id, { url: chrome.runtime.getURL('arnaque.html') + '#' + q });
  return '';
}
chrome.webNavigation.onBeforeNavigate.addListener((d) => { verifierArnaque(d).catch(() => {}); });
chrome.tabs.onUpdated.addListener((tabId, c) => { // redirection, ou page préparée d'avance qui s'affiche
  if (!c.url) return;
  if (!/^https?:/.test(c.url)) avertis.delete(tabId);
  else verifierArnaque({ frameId: 0, tabId, url: c.url }).catch(() => {});
});
chrome.tabs.onRemoved.addListener((t) => { for (const l of [avertis, quittes, arrivees, precedents]) l.delete(t); });

// ───────── « Ce site marche mal » ─────────
// La recherche elle-même est dans enquete.js. Ici : ce qui est coupé pendant et après, et la remise en place si elle est abandonnée.
const enqueteLue = chrome.storage.local.get('enquete').then((x) => { enquete = x.enquete || null; }, () => {});
const cadresDe = async (tabId, site) => {
  const l = await chrome.webNavigation.getAllFrames({ tabId }).catch(() => null);
  return [...new Set((l || []).filter((f) => f.frameId).map((f) => siteOf(hostOf(f.url))))].filter((s) => s && s !== site && s.includes('.') && s.length < 254 && SITE_RX.test(s)).slice(0, 40);
};
const poserCoupe = (coupes, site, c) => {
  delete coupes[site];
  if (c && c.g.length) coupes[site] = { g: c.g, c: c.c, t: Date.now() };
  return Object.fromEntries(Object.entries(coupes).sort((a, b) => a[1].t - b[1].t).slice(-300));
};
async function mener(m) {
  await enqueteLue;
  const site = siteOf(m.enquete), t = Date.now();
  let { coupes = {}, doux = [] } = await chrome.storage.local.get(['coupes', 'doux']);
  const quitter = (e) => { coupes = poserCoupe(coupes, e.site, e.avant); if (e.doux) doux = [...new Set([...doux, e.site])]; };
  let r;
  if (m.action === 'debut') {
    if (enquete) quitter(enquete); // recherche laissée ouverte ailleurs
    const poses = (await chrome.scripting.getRegisteredContentScripts()).map((x) => x.id);
    await loaded;
    const { appris = {} } = await chrome.storage.local.get('appris'), arretees = (perTab.get(m.tab)?.bl || []).filter((h) => appris[h] && !appris[h].non?.includes(site) && (isGlobal(appris[h]) || appris[h].s.includes(site)));
    r = ouvrirEnquete(site, coupes[site], await cadresDe(m.tab, site), t, [...['vitesse', 'av1'].filter((k) => !poses.includes(k)), ...(arretees.length ? [] : ['appris'])]);
    if (r) { r.e.tab = m.tab; r.e.appris = arretees; r.e.doux = doux.includes(site); doux = doux.filter((d) => d !== site); } else r = { e: null, fin: 'rien', coupe: coupes[site] };
  } else if (!enquete || enquete.site !== site) return { e: null };
  else r = m.action === 'stop' ? { e: null, fin: 'stop', coupe: enquete.avant } : avancerEnquete(enquete, m.action === 'oui', await cadresDe(m.tab, site), t);
  // En cause : ce qui a été appris. La décision elle-même est corrigée, rien d'autre ne reste coupé pour elle.
  const corrige = r.fin && [].concat(r.quoi || []).includes('appris') ? enquete.appris : null;
  if (corrige) { r.coupe = { ...r.coupe, g: r.coupe.g.filter((k) => k !== 'appris') }; await corrigerAppris(corrige, site); }
  if (enquete && (r.fin === 'stop' || r.fin === 'ailleurs')) quitter(enquete); else coupes = poserCoupe(coupes, site, r.coupe);
  enquete = r.e;
  await chrome.storage.local.set({ coupes, doux, enquete });
  await apply();
  if (r.fin === 'trouve' && r.quoi === 'listes') noterCasse(site).catch(() => {}); // les listes, et elles seules
  return { e: r.e, fin: r.fin, quoi: r.quoi, corrige, coupe: coupes[site] || null };
}
const abandonner = () => { const e = enquete; if (e) run(() => (enquete === e ? mener({ enquete: e.site, tab: e.tab, action: 'stop' }) : null)); };
chrome.tabs.onRemoved.addListener((t) => { if (enquete && enquete.tab === t) abandonner(); });
// Un lecteur exempté chez un site sert aussi à d'autres. Le navigateur n'écarte un script que d'après l'adresse du cadre, donc
// partout : dès que ce lecteur s'ouvre ailleurs, ses protections lui sont rendues ici.
let coupesMem = null;
chrome.storage.onChanged.addListener((c, zone) => { if (zone === 'local' && c.coupes) coupesMem = null; });
const coupesLues = () => coupesMem || (coupesMem = chrome.storage.local.get('coupes').then((x) => x.coupes || {}, () => ({})));
const hautDe = async (tabId) => hostOf((await chrome.tabs.get(tabId).catch(() => null))?.url || '');
const lecteurExempte = async (quoi, h, tabId) => {
  const coupes = await coupesLues();
  return isOff(h, cadresPour(coupes, quoi)) && coupeIci(coupes, quoi, h, await hautDe(tabId));
};
chrome.webNavigation.onCommitted.addListener(async (d) => {
  if (!/^https?:/.test(d.url)) return;
  const h = hostOf(d.url), coupes = await coupesLues();
  const quoi = Object.keys(PROTECTIONS).filter((k) => isOff(h, cadresPour(coupes, k)));
  if (!quoi.length) return;
  const haut = d.frameId ? await hautDe(d.tabId) : h;
  const rendues = quoi.filter((k) => !coupeIci(coupes, k, h, haut));
  if (!rendues.length) return;
  // Les autres raisons de ne rien mettre ici (site coupé, mode doux, vérification anti-robot) valent toujours.
  const reglages = await chrome.storage.local.get(REGLAGES), target = { tabId: d.tabId, documentIds: [d.documentId] };
  reglages.coupes = Object.fromEntries(Object.entries(coupes).map(([s, v]) => [s, { ...v, c: [] }]));
  for (const s of scriptsDe(reglages)) {
    if (!rendues.includes(GROUPE_DE[s.id]) || (s.id === 'twitch' && !isOff(h, ['twitch.tv'])) || isOff(h, s.excludeMatches.map((m) => m.slice(4, -2).replace('*.', '')))) continue;
    if (s.css) chrome.scripting.insertCSS({ target, files: s.css }).catch(() => {});
    if (s.js) chrome.scripting.executeScript({ target, files: s.js, world: s.world || 'ISOLATED', injectImmediately: true }).catch(() => {});
  }
});

// ───────── Règles avancées ─────────
// Rangées par site : une page n'ouvre que ses propres tiroirs, et un site sans règle ne reçoit rien.
const AVANCEES_LISTES = /^uBlock (filters|quick fixes|privacy|unbreak)$/;
let avancOn = null;
const avanceesOn = async () => {
  if (avancOn === null) { const { avancees: a = {}, reparations: rep = {} } = await chrome.storage.local.get(['avancees', 'reparations']); avancOn = !!a.on && !rep.coupe?.includes('avancees'); }
  return avancOn;
};
chrome.storage.onChanged.addListener((c, zone) => { if (zone === 'local' && (c.avancees || c.reparations)) avancOn = null; });
// Vrai une fois rangées. Coupées pendant le travail : rien n'est noté.
async function rangerAvancees(textes) {
  const n0 = choix.avancees;
  if (!textes || !textes.length || !(await avanceesOn())) return false;
  const { m, nb } = await compilerAvancees(textes);
  if (m.size < 100 || n0 !== choix.avancees) return false;
  await ecrireBase('avancees', [...m]);
  avancMem.clear();
  if (n0 !== choix.avancees) return false;
  await chrome.storage.local.set({ avancees: { on: true, n: nb, sites: m.size, t: Date.now() } });
  return true;
}
// Retour en arrière : celles de la version remise. Une version gardée avant la 1.30 ne les a pas : en pause, plutôt que laisser celles de la
// version fautive.
const remettreAvancees = async (fines, gel) => {
  const n0 = choix.avancees;
  if (!(await avanceesOn()) || await rangerAvancees(fines) || n0 !== choix.avancees) return;
  await ecrireBase('avancees', []);
  avancMem.clear();
  if (n0 === choix.avancees) await chrome.storage.local.set({ avancees: { on: true, pause: gel } });
};
// Demandées dans le panneau : tirées des listes en place, gardées avec elles ; sinon les quatre listes d'uBlock sont reçues. Elles marchent
// donc aussi quand les listes publiques sont coupées, et n'annulent jamais l'attente qui suit un retour en arrière.
const majAvancees = () => seulListes(async () => {
  const n0 = choix.avancees;
  if (!(await avanceesOn())) return;
  const { listesPub: e = {} } = await chrome.storage.local.get('listesPub'), gel = !e.coupe && e.gel > Date.now() ? e.gel : 0;
  const tete = !e.coupe && e.actuelle ? await teteVersion(e.actuelle).catch(() => null) : null;
  if (tete && await rangerAvancees(tete.fines)) return;
  if (!gel) {
    const l = LISTES_PUB.filter((x) => AVANCEES_LISTES.test(x.nom)), t = await Promise.all(l.map((x) => recevoir(x)));
    if (l.every((x, i) => t[i] || !/filters|unbreak/.test(x.nom)) && await rangerAvancees(t.filter(Boolean))) return; // les exceptions sont indispensables
  }
  if (n0 === choix.avancees) await chrome.storage.local.set({ avancees: { on: true, ...(gel ? { pause: gel } : { echec: Date.now() }) } });
}).catch((e) => console.warn('AstraBlocker : règles avancées', e));
const basculerAvancees = async (on) => {
  const n0 = ++choix.avancees;
  avancOn = null;
  await chrome.storage.local.set({ avancees: { on } });
  if (on) await majAvancees(); else await seulListes(async () => { // le travail en cours est fini : tiroirs vidés, et le choix écrit en dernier
    if (n0 !== choix.avancees) return;
    await ecrireBase('avancees', []);
    avancMem.clear();
    if (n0 === choix.avancees) await chrome.storage.local.set({ avancees: { on: false } });
  });
  return (await chrome.storage.local.get('avancees')).avancees;
};
const basculerListes = async (on) => {
  const n0 = ++choix.listes;
  arretMaj?.abort();
  if (on) {
    const { listesPub: etat = {} } = await chrome.storage.local.get('listesPub');
    if (n0 === choix.listes) await chrome.storage.local.set({ listesPub: { ...etat, coupe: false, aVider: undefined } });
    while (majEnCours) await majEnCours;
    if (n0 === choix.listes) await majListes('choix');
  } else {
    await chrome.storage.local.set({ listesPub: { coupe: true, aVider: 1 } });
    await seulListes(async () => {
      if (n0 !== choix.listes) return;
      await poserRegles([]);
      await chrome.storage.local.remove(['listesRegies', 'regiesCodes', 'listesMasques']);
      listesMem = regiesMem = codesRegies = null;
      if (n0 === choix.listes) await chrome.storage.local.set({ listesPub: { coupe: true } });
    });
  }
  return (await chrome.storage.local.get('listesPub')).listesPub;
};
const avancMem = new Map(); // hôte -> règles, lues dès le départ vers la page
const avanceesPour = (h) => {
  let p = avancMem.get(h);
  if (!p) {
    p = lireBase('avancees', clesDuSite(h)).then(reunirAvancees, () => null);
    avancMem.set(h, p);
    if (avancMem.size > 60) avancMem.delete(avancMem.keys().next().value);
    setTimeout(() => avancMem.delete(h), 60000);
  }
  return p;
};
chrome.webNavigation.onBeforeNavigate.addListener(async (d) => { if (/^https?:/.test(d.url) && await avanceesOn()) avanceesPour(hostOf(d.url)); });
chrome.webNavigation.onCommitted.addListener(async (d) => {
  if (!/^https?:/.test(d.url) || !(await avanceesOn())) return;
  const h = hostOf(d.url);
  if (estYT(h)) return;
  const [r, off] = await Promise.all([avanceesPour(h), sansMasques()]);
  if (!r || isOff(h, off) || (d.frameId && await lecteurExempte('page', h, d.tabId))) return;
  const target = { tabId: d.tabId, documentIds: [d.documentId] };
  if (r.s.length) chrome.scripting.executeScript({ target, world: 'MAIN', injectImmediately: true, func: jouerAvancees, args: [r.s] }).catch(() => {});
  if (r.y.length) chrome.scripting.insertCSS({ target, css: r.y.map(([sel, st]) => `${sel}{${st.replace(/;?\s*$/, '')}}`).join('\n'), origin: 'USER' }).catch(() => {});
  if (r.p.length) chrome.scripting.executeScript({ target, func: jouerMasquages, args: [r.p] }).catch(() => {});
});

// ───────── Passages sponsorisés (SponsorBlock) ─────────
// Le serveur reçoit les 4 premiers caractères d'un code calculé à partir de la vidéo : un sur 65 536, donc commun à des milliers de
// vidéos. Il répond pour toutes, le tri se fait ici.
const CATS = ['sponsor', 'selfpromo', 'interaction'];
const spMem = new Map(); // vidéo -> { t, l }
async function passagesDe(vid) {
  const { sponsors: s = {} } = await chrome.storage.local.get('sponsors');
  if (s.coupe) return [];
  const veut = Array.isArray(s.cats) ? s.cats : ['sponsor'];
  const m = spMem.get(vid);
  let l = m && Date.now() - m.t < (m.l ? 3600000 : 60000) ? m.l || [] : null;
  if (!l) {
    const h = [...new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(vid)))].map((x) => x.toString(16).padStart(2, '0')).join('');
    const u = `https://sponsor.ajay.app/api/skipSegments/${h.slice(0, 4)}?categories=${encodeURIComponent(JSON.stringify(CATS))}&actionTypes=${encodeURIComponent('["skip"]')}`;
    let recu = null;
    try {
      const r = await fetch(u, { credentials: 'omit', referrerPolicy: 'no-referrer', signal: AbortSignal.timeout(10000) });
      if (r.status === 404) recu = [];
      else if (r.ok) recu = ((await r.json()).find((x) => x.videoID === vid)?.segments || []);
    } catch (_) { /* pas de réponse : nouvel essai dans une minute au plus tôt */ }
    if (recu) recu = recu.filter((x) => CATS.includes(x.category) && Array.isArray(x.segment) && x.segment.every(Number.isFinite))
      .map((x) => ({ a: x.segment[0], b: x.segment[1], c: x.category, d: Number(x.videoDuration) || 0 })).slice(0, 60);
    spMem.set(vid, { t: Date.now(), l: recu });
    if (spMem.size > 60) spMem.delete(spMem.keys().next().value);
    l = recu || [];
  }
  return l.filter((x) => veut.includes(x.c));
}

// ───────── Onglets de pub ouverts par une page ─────────
let ads = null;
async function adSets() {
  if (ads) return ads;
  const block = new Set(), allow = new Set();
  for (const file of ['rules.json', 'listes.json']) {
    try {
      const rules = await (await fetch(chrome.runtime.getURL(file))).json();
      for (const r of rules) {
        if (!r.action || r.action.type !== 'block' || !r.condition) continue;
        for (const d of r.condition.requestDomains || []) block.add(d);
        for (const d of r.condition.excludedRequestDomains || []) allow.add(d);
        const m = /^\|\|([a-z0-9.-]+)\^$/.exec(r.condition.urlFilter || '');
        if (m) block.add(m[1]);
      }
    } catch (e) { console.warn('AstraBlocker', file, e); }
  }
  return (ads = { block, allow });
}

async function isAd(host) {
  const { block, allow } = await adSets(), publiques = await regiesPretes();
  for (let h = host; h;) {
    if (allow.has(h)) return false;
    if (block.has(h) || learnedEverywhere.has(h) || publiques.has(h)) return true;
    const i = h.indexOf('.');
    if (i < 0) break;
    h = h.slice(i + 1);
  }
  return false;
}

const born = new Map(); // onglet ouvert par une page -> { t, src, srcHost, via, mur }
const hostOf = (u) => { try { return new URL(u).hostname; } catch (_) { return ''; } };
const isOff = (host, off) => off.some((d) => host === d || host.endsWith('.' + d));
// Lien direct de régie (« /4/<numéro de zone> ») dans un onglet qu'une page vient d'ouvrir.
const DIRECT = /^\/4\/\d{6,9}\/?$/;
// Adresse typique d'une régie, quel que soit son domaine (la même que dans garde.js).
const SIGNE = /\/afu\.php\?|[?&](zone_?id|banner_?id|popunder|ad_?zone)=[\w-]/i;
const UTILE = /(^|[/._-])(oauth2?|openid|sso|saml|auth|authorize|accounts?|login|signin|sign-in|connexion|share|sharer|sharing|intent|checkout|payments?|paiement|pay|3ds?2?)([/._?-]|$)/i;

// ───────── Mode « mur de pubs » ─────────
// Le clic de l'utilisateur sur le lien de pub du site est annoncé par la page (garde.js, au moment du clic). L'onglet
// ouvert vers ce lien est autorisé à tout charger (règle de session limitée à cet onglet), pour que la pub s'affiche
// vraiment ; il n'est gardé que si ce clic a bien eu lieu, sinon il est refermé comme n'importe quel pop-up.
const armed = new Map(); // onglet du site -> { t, site } : clic sur un lien de pub du site, en mode « mur de pubs »
const murTabs = new Set();
const sansMur = (tabId) => {
  if (!murTabs.delete(tabId)) return;
  chrome.declarativeNetRequest.updateSessionRules({ removeRuleIds: [tabId] }).catch(() => {});
};
async function murTab(tabId, url) {
  let x;
  try { x = new URL(url); } catch (_) { return false; }
  if (!/^https?:$/.test(x.protocol)) return false;
  const site = siteOf(x.hostname);
  const { murs = {}, redirs = {}, off = [] } = await chrome.storage.local.get(['murs', 'redirs', 'off']);
  if (!murOf(site, murs) || offHere(site, off) || !isWallLink(x.pathname, redirsOf(site, redirs))) return false;
  murTabs.add(tabId);
  await chrome.declarativeNetRequest.updateSessionRules({
    removeRuleIds: [tabId],
    addRules: [{ id: tabId, priority: 1000, action: { type: 'allowAllRequests' }, condition: { tabIds: [tabId], resourceTypes: ['main_frame', 'sub_frame'] } }],
  }).catch(() => {});
  return true;
}
// Règles de session restées d'un service de fond arrêté : celles des onglets fermés depuis sont retirées.
chrome.declarativeNetRequest.getSessionRules().then(async (rules) => {
  const gone = [];
  for (const r of rules) {
    if (r.id > SESSION_BASE) continue;
    try { await chrome.tabs.get(r.id); murTabs.add(r.id); } catch (_) { gone.push(r.id); }
  }
  if (gone.length) chrome.declarativeNetRequest.updateSessionRules({ removeRuleIds: gone }).catch(() => {});
}, () => {});

async function verify(tabId, url) {
  const b = born.get(tabId);
  if (!b) return;
  const mur = await b.mur;
  if (Date.now() - b.t > (mur ? 30000 : 10000)) { born.delete(tabId); return; }
  const host = hostOf(url);
  if (!host) return;
  if (b.srcHost === undefined) {
    try { b.srcHost = hostOf((await chrome.tabs.get(b.src)).url || ''); } catch (_) { b.srcHost = ''; }
  }
  let path = '';
  try { path = new URL(url).pathname; } catch (_) { /* rien */ }
  if (b.srcHost && siteOf(host) === siteOf(b.srcHost)) { b.via = path; return; } // encore sur le site : son lien de pub ?
  if (mur) {
    if (!born.has(tabId)) return;
    born.delete(tabId);
    const a = armed.get(b.src);
    if (a && Date.now() - a.t < 30000 && a.site === siteOf(b.srcHost)) { armed.delete(b.src); return; } // pub ouverte par le clic : laissée
    // Lien de pub du site ouvert sans ce clic (script, calque) : refermé.
    sansMur(tabId);
    chrome.tabs.remove(tabId).catch(() => {});
    bump(b.src, 'popup');
    return;
  }
  // Mur sans lien à jeton (bouton, lien direct) d'un site que l'utilisateur laisse ouvrir ses pubs : son clic garde l'onglet.
  const clic = armed.get(b.src);
  if (clic && Date.now() - clic.t < 5000 && clic.site === siteOf(b.srcHost)) {
    const { murs = {} } = await chrome.storage.local.get('murs');
    if (murOf(clic.site, murs) && born.has(tabId)) { armed.delete(b.src); born.delete(tabId); return; }
  }
  const regie = (await isAd(host)) || DIRECT.test(path) || SIGNE.test(url);
  if (!regie) {
    // Fenêtre ouverte vide puis envoyée ailleurs, sur un site déjà pris à piéger les clics : refermée, avec un avis.
    if (!b.vide || NEVER.has(domaineOf(host)) || UTILE.test(host + path)) return;
    const r = await reglagesSite(siteOf(b.srcHost));
    if (!r.strict || r.libre) return;
  }
  if (isOff(b.srcHost, await sansPopups())) return;
  if (!born.has(tabId)) return;
  born.delete(tabId);
  chrome.tabs.remove(tabId).catch(() => {});
  bump(b.src, 'popup');
  if (regie) prendre(siteOf(b.srcHost), b.src);
  else chrome.tabs.sendMessage(b.src, { avis: url }, { frameId: 0 }).catch(() => {});
  if (b.via && regie) learnRedir(siteOf(b.srcHost), b.via, b.src);
}

chrome.webNavigation.onCreatedNavigationTarget.addListener((d) => {
  born.set(d.tabId, { t: Date.now(), src: d.sourceTabId, vide: !/^https?:/.test(d.url), mur: murTab(d.tabId, d.url) });
  verify(d.tabId, d.url);
});
chrome.webNavigation.onBeforeNavigate.addListener((d) => { if (d.frameId === 0 && born.has(d.tabId)) verify(d.tabId, d.url); });
chrome.webNavigation.onCommitted.addListener((d) => { if (d.frameId === 0 && born.has(d.tabId)) verify(d.tabId, d.url); });
// Onglet d'une pub du mur où l'utilisateur va ailleurs lui-même (adresse tapée, favori, recherche) : le blocage y reprend.
const USER_NAV = new Set(['typed', 'auto_bookmark', 'generated', 'keyword', 'keyword_generated', 'start_page']);
chrome.webNavigation.onCommitted.addListener((d) => {
  if (d.frameId === 0 && murTabs.has(d.tabId) && (USER_NAV.has(d.transitionType) || (d.transitionQualifiers || []).includes('from_address_bar'))) sansMur(d.tabId);
});
// Onglet qu'une page vient d'ouvrir et dont l'adresse est bloquée (lien de pub du site, régie) : refermé au lieu de
// rester sur une page d'erreur.
chrome.webNavigation.onErrorOccurred.addListener(async (d) => {
  if (d.frameId !== 0 || !born.has(d.tabId) || !/ERR_BLOCKED_BY_CLIENT/.test(d.error || '')) return;
  const b = born.get(d.tabId);
  if (await b.mur) return; // onglet d'une pub du mur : jamais bloqué par AstraBlocker
  if (isOff(b.srcHost, await sansPopups())) return;
  if (!born.has(d.tabId)) return;
  born.delete(d.tabId);
  if (Date.now() - b.t > 10000) return;
  chrome.tabs.remove(d.tabId).catch(() => {});
  bump(b.src, 'popup');
});

// Fenêtres d'un site toujours autorisées (choix de l'utilisateur, réversible dans le panneau).
const autoriser = (site, on, tabId) => run(async () => {
  if (!site || !SITE_RX.test(site)) return;
  const { popok = [] } = await chrome.storage.local.get('popok');
  await chrome.storage.local.set({ popok: on ? [...new Set([...popok, site])].slice(-500) : popok.filter((s) => s !== site) });
  await donnerReglages(site, tabId);
});

// ───────── Messages : relais de page et panneau ─────────
// Demande sans pub (page.js) : quand plus aucune marque connue ne marche, les nouvelles sont lues dans la liste publique
// d'uBlock Origin, corrigée par ses auteurs dès que YouTube change. Seulement en cas de panne, au plus toutes les 6 h.
// Rien n'est envoyé (ni compte, ni vidéo) ; on n'en garde que de courts textes, vérifiés ici puis par page.js.
const SOURCES_MARQUES = ['https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/quick-fixes.txt', 'https://ublockorigin.github.io/uAssets/filters/quick-fixes.txt'];
const MARQUE_RX = /^(?:[A-Za-z0-9_-]{2,64}|@[a-z]{2,16})$/; // « @nom » : méthode écrite dans page.js
const marquesDans = (texte) => {
  const vues = new Set();
  for (const l of texte.split('\n')) {
    if (l.startsWith('!') || !l.includes('youtube.com##')) continue;
    for (const x of l.matchAll(/"params":"([A-Za-z0-9_=%-]{2,80})"/g)) {
      const v = x[1].replace(/%3D/gi, '').replace(/=+$/, '');
      if (MARQUE_RX.test(v)) vues.add(v);
    }
    if (/"clientScreen":"CHANNEL"/.test(l)) vues.add('@chaine');
    if (/"adPlaybackContext":\{[^}]*"pyv":true/.test(l)) vues.add('@pyv');
  }
  return [...vues].slice(0, 12);
};
let chercheEnCours = false;
async function chercheMarques() {
  if (chercheEnCours) return;
  chercheEnCours = true;
  try {
    const { marquesYT = {} } = await chrome.storage.local.get('marquesYT');
    if (Date.now() < (marquesYT.prochain || 0)) return;
    let liste = null;
    for (const u of SOURCES_MARQUES) {
      try {
        const r = await fetch(u, { cache: 'no-store', credentials: 'omit', referrerPolicy: 'no-referrer', signal: AbortSignal.timeout(15000) });
        const t = r.ok ? await r.text() : '';
        if (t.length > 1000 && t.length < 4e6) { liste = marquesDans(t); if (liste.length) break; }
      } catch (_) { /* source suivante */ }
    }
    // Relu juste avant l'écriture : une marque a pu marcher entre-temps. Sans réponse, nouvel essai dans 30 minutes.
    const { marquesYT: m = {} } = await chrome.storage.local.get('marquesYT');
    await chrome.storage.local.set({ marquesYT: { ...m, ...(liste?.length ? { liste, bonne: null } : {}), prochain: Date.now() + (liste?.length ? 6 * 3600000 : 1800000) } });
  } finally { chercheEnCours = false; }
}
chrome.runtime.onMessage.addListener((m, sender, reply) => {
  if (!m || sender.id !== chrome.runtime.id) return;
  if (m.marque && typeof m.marque === 'object' && sender.tab && !sender.frameId) {
    if (!/(^|\.)youtube(-nocookie)?\.com$/.test(hostOf(sender.url || ''))) return;
    if (m.marque.panne) chercheMarques().catch(() => {});
    else if (MARQUE_RX.test(String(m.marque.bonne))) {
      chrome.storage.local.get('marquesYT').then(({ marquesYT: x = {} }) => {
        if (x.bonne !== m.marque.bonne) return chrome.storage.local.set({ marquesYT: { ...x, bonne: m.marque.bonne } });
      }).catch(() => {});
    }
    return;
  }
  // Témoignage d'une page YouTube ou Twitch : une vidéo vue sans pub, ou une pub passée.
  if (m.temoin && sender.tab && !sender.frameId) {
    const h = hostOf(sender.url || '');
    const zone = estYT(h) ? (m.temoin.court ? 'shorts' : 'youtube') : /(^|\.)twitch\.tv$/.test(h) ? 'twitch' : '';
    if (zone) temoin(zone, m.temoin.ok === true);
    return;
  }
  if (m.alertesVues && (sender.url || '').startsWith(chrome.runtime.getURL('panneau.html'))) {
    surPannes((_, alertes) => { for (const a of Object.values(alertes)) if (a.depuis) a.vu = Date.now(); return ['vue', '']; }).then(() => reply(true));
    return true;
  }
  if (typeof m.sponsors === 'string' && sender.tab) {
    if (!/^[\w-]{11}$/.test(m.sponsors) || !estYT(hostOf(sender.url || ''))) return;
    passagesDe(m.sponsors).then(reply, () => reply([]));
    return true;
  }
  if (typeof m.sponsorPasse === 'number' && sender.tab) {
    bump(-1, 'sponsor');
    bump(-1, 'gagne', Math.max(0, Math.min(3600, Math.round(m.sponsorPasse)) || 0));
    return;
  }
  // Page d'avertissement du bouclier : revenir, ou continuer malgré tout (retenu pour ce site).
  if ((m.quitterArnaque || typeof m.confiance === 'string') && sender.tab && (sender.url || '').startsWith(chrome.runtime.getURL('arnaque.html'))) {
    if (m.quitterArnaque) {
      const id = sender.tab.id;
      const p = new URLSearchParams(new URL(sender.url).hash.slice(1)), avant = p.get('r') || '';
      if (/^https?:\/\//.test(avant)) chrome.tabs.update(id, { url: avant }).catch(() => {});
      else if (['appel', 'virus', 'commande'].includes(p.get('g'))) chrome.tabs.update(id, { url: 'chrome://newtab/' }).catch(() => {}); // la page d'avant est la fausse alerte
      else { quittes.set(id, Date.now()); chrome.tabs.goBack(id).catch(() => chrome.tabs.update(id, { url: 'chrome://newtab/' })).catch(() => {}); }
      return;
    }
    if (!REP_HOTE.test(m.confiance)) return;
    chrome.storage.local.get('confiance').then(({ confiance = [] }) => chrome.storage.local.set({ confiance: [...new Set([...confiance, m.confiance])].slice(-300) })).then(() => reply(true), () => reply(false));
    return true;
  }
  if (typeof m.fausseAlerte === 'string' && sender.tab) { fausseAlerte(m, sender).then(reply, () => reply('')); return true; }
  if (Array.isArray(m.jetons) && sender.tab) { masquerJetons(m.jetons.slice(0, 4000), sender).then((l) => reply(l || null), () => reply(null)); return true; }
  if (m.compte && sender.tab) {
    for (const k of ['pub', 'masque', 'popup', 'cookie', 'cookieAttente', 'cookieMasque', 'cookieEchec']) {
      const n = Math.min(Number(m.compte[k]) || 0, 50);
      if (n > 0) bump(sender.tab.id, k, n);
    }
    return;
  }
  // État des couches YouTube de l'onglet (page.js via relais.js), gardé avec ses compteurs pour le panneau.
  if (m.sante && typeof m.sante === 'object' && sender.tab && !sender.frameId) {
    const yt = {};
    for (const k of ['demande', 'relais', 'recup']) {
      const c = m.sante[k] || {};
      yt[k] = { ok: Math.min(Number(c.ok) || 0, 1e6), echec: Math.min(Number(c.echec) || 0, 1e6), coupe: !!c.coupe, raison: String(c.raison || '').slice(0, 80) };
    }
    if (MARQUE_RX.test(String(m.sante.demande?.marque))) yt.demande.marque = m.sante.demande.marque;
    yt.stats = {};
    for (const k of ['filtres','pubs','reprises','incidents','retours','boucles'])
      yt.stats[k] = Math.max(0, Math.min(1e6, Math.floor(Number(m.sante.stats?.[k]) || 0)));
    const tabId = sender.tab.id;
    loaded.then(() => {
      const c = perTab.get(tabId) || ZERO();
      c.yt = yt;
      perTab.set(tabId, c);
      if (!flushTimer) flushTimer = setTimeout(flush, 1000);
    });
    return;
  }
  // Liens de pub du site lui-même connus pour la page (donnés à son anti pop-up), et mode « mur de pubs » du site.
  if (m.redirs && sender.tab && !sender.frameId) {
    const site = siteOf(hostOf(sender.url || ''));
    if (site) reglagesSite(site).then(reply, () => reply(null)); else reply(null);
    return true;
  }
  // Clic piégé, mur de pubs reconnu, fenêtre retenue dans le doute : signalés par la page principale.
  if ((m.piege || m.murVu || m.avis) && sender.tab && !sender.frameId) {
    const site = siteOf(hostOf(sender.url || ''));
    if (m.piege) prendre(site, sender.tab.id);
    if (typeof m.murVu === 'string') learnRedir(site, m.murVu, sender.tab.id);
    if (typeof m.avis !== 'string') return;
    (async () => {
      const h = hostOf(m.avis);
      const regie = !h || (!m.mur && ((await isAd(h)) || SIGNE.test(m.avis)));
      if (regie && h) prendre(site, sender.tab.id);
      reply({ montrer: !regie && (m.mur || !(await reglagesSite(site)).strict) });
    })().catch(() => reply(null));
    return true;
  }
  // Avis de la page : l'utilisateur a choisi d'ouvrir la fenêtre retenue, ou de toujours autoriser celles de ce site.
  if (typeof m.ouvrir === 'string' && sender.tab && !sender.frameId) {
    if (/^https?:\/\//.test(m.ouvrir)) chrome.tabs.create({ url: m.ouvrir, index: sender.tab.index + 1, windowId: sender.tab.windowId }).catch(() => {});
    if (m.toujours) autoriser(siteOf(hostOf(sender.url || '')), true, sender.tab.id);
    return;
  }
  // Avis d'un mur : l'utilisateur laisse ce site ouvrir ses pubs (même réglage que dans le panneau).
  if (m.murIci && sender.tab && !sender.frameId) {
    const site = siteOf(hostOf(sender.url || ''));
    if (site && SITE_RX.test(site)) run(async () => {
      const { murs = {} } = await chrome.storage.local.get('murs');
      murs[site] = true;
      await chrome.storage.local.set({ murs });
      await donnerReglages(site, sender.tab.id);
    });
    return;
  }
  // Clic de l'utilisateur sur un lien de pub du site, en mode « mur de pubs » : l'onglet qui va s'ouvrir sera gardé.
  if (m.murOuvert && sender.tab && !sender.frameId) {
    armed.set(sender.tab.id, { t: Date.now(), site: siteOf(hostOf(sender.url || '')) });
    return;
  }
  if (m.appris && sender.tab) {
    const site = siteOfTab(sender.tab), host = String(m.appris.host || ''), fort = !!m.appris.fort, raison = m.appris.page ? 'page' : 'popup';
    if (!sender.frameId) { learnHosts([host], site, fort, raison); return; } // page principale : déjà vérifié par relais.js
    // Cadre secondaire : il ne voit pas la page principale, qui dit si ce domaine sert le site lui-même (CDN maison).
    chrome.tabs.sendMessage(sender.tab.id, { partenaire: host }, { frameId: 0 })
      .then((p) => p === true, () => false)
      .then((p) => { if (!p) learnHosts([host], site, fort, raison); });
    return;
  }
  // Domaines qui servent la mise en page ou le code d'origine de ce site : s'ils ont été appris par erreur, ils sont
  // oubliés et la page est rechargée une fois (ses propres scripts n'y sont plus bloqués).
  if (m.partenaires && sender.tab && !sender.frameId) {
    const site = siteOfTab(sender.tab), tabId = sender.tab.id;
    const clean = (x) => (Array.isArray(x) ? x.filter((s) => typeof s === 'string' && s.length < 254 && SITE_RX.test(s)).slice(0, 80) : []);
    const sites = clean(m.partenaires.sites), hosts = clean(m.partenaires.hosts);
    if (!site || !sites.length) return;
    run(async () => {
      await memoirePrete();
      const { appris = {} } = await chrome.storage.local.get('appris');
      let gone = 0;
      for (const [h, v] of Object.entries(appris)) {
        if (hosts.includes(h) || (sites.includes(domaineOf(h)) && v.s.includes(site))) { delete appris[h]; noterRevue(h, 'partenaire', site); gone++; }
      }
      if (!gone) return;
      await chrome.storage.local.set({ appris, memoire: mem });
      await apply();
      chrome.tabs.reload(tabId).catch(() => {});
    });
    return;
  }
  // « Bloquer un élément » (picker.js) : règle retenue pour ce site, et serveur bloqué ici seulement si l'utilisateur l'a coché.
  if (m.cacher && sender.tab && !sender.frameId && selecteurSur(m.cacher.selector)) {
    const site = siteOfTab(sender.tab);
    if (!site || !SITE_RX.test(site)) return;
    const hosts = (Array.isArray(m.cacher.hosts) ? m.cacher.hosts : []).map((h) => String(h).toLowerCase()).filter((h) => h.length < 254 && SITE_RX.test(h) && h.includes('.') && !estSuffixe(h) && siteOf(h) !== site).slice(0, 5);
    changerRegles(site, (r) => { r.masques = [...r.masques.filter((s) => s !== m.cacher.selector), m.cacher.selector]; r.sources = [...new Set([...r.sources, ...hosts])]; }).then(() => reply(true), () => reply(false));
    return true;
  }
  if (m.annulerRegle && sender.tab && !sender.frameId) { annulerRegle(siteOfTab(sender.tab)).then(() => reply(true), () => reply(false)); return true; }
  if (!(sender.url || '').startsWith(chrome.runtime.getURL('panneau.html'))) return; // la suite vient du panneau uniquement
  if (typeof m.etat === 'number') {
    (async () => {
      await loaded;
      const { off = [], appris = {}, caches = {}, sources = {}, redirs = {}, murs = {}, popok = [], pieges = {}, doux = [], coupes = {}, comptes2 } = await chrome.storage.local.get(['comptes2', 'sources', 'off', 'appris', 'caches', 'redirs', 'murs', 'popok', 'pieges', 'doux', 'coupes']);
      await enqueteLue;
      const site = siteOf(typeof m.site === 'string' ? m.site : '');
      const all = Object.values(appris);
      reply({
        ...(perTab.get(m.etat) || ZERO()), total, off: typeof m.site === 'string' && isOff(m.site, off), offPar: typeof m.site === 'string' ? off.filter((d) => isOff(m.site, [d])) : [],
        appris: all.length, ici: all.filter((v) => isGlobal(v) || v.s.includes(site)).length, caches: (caches[site] || []).length + (sources[site] || []).length, depuis: comptes2,
        mur: site && (redirsOf(site, redirs).length || typeof murs[site] === 'boolean') ? murOf(site, murs) : null, // null : pas de mur de pubs connu ici
        libre: popok.includes(site), strict: estStrict(pieges[site]), doux: isOff(typeof m.site === 'string' ? m.site : '', doux), jours,
        coupe: coupes[site] || null, enquete: enquete && enquete.site === site ? enquete : null,
      });
    })();
    return true;
  }
  // « Mes règles » : lire, retirer, corriger, annuler la dernière.
  if (typeof m.mesRegles === 'string' && SITE_RX.test(m.mesRegles) && m.mesRegles.length < 254) {
    const site = siteOf(m.mesRegles), lire = async () => { const { regles, derniere } = await reglesDe(site); return { ...regles, derniere: !!derniere }; };
    (async () => {
      if (m.action === 'annuler') await annulerRegle(site);
      else if (m.action === 'retirer') await changerRegles(site, (r) => { r.masques = r.masques.filter((s) => s !== m.regle); r.sources = r.sources.filter((s) => s !== m.regle); });
      else if (m.action === 'corriger' && selecteurSur(m.par)) await changerRegles(site, (r) => { const i = r.masques.indexOf(m.regle); if (i >= 0) r.masques[i] = m.par; r.masques = [...new Set(r.masques)]; });
      reply(await lire());
    })().catch(() => reply(null));
    return true;
  }
  if (typeof m.lien === 'string') { paramsPiste().then((p) => reply(lienPropre(m.lien, p)), () => reply(null)); return true; }
  // Mode « mur de pubs » changé dans le panneau : retenu pour ce site et donné tout de suite à la page.
  if (typeof m.murSite === 'string' && SITE_RX.test(m.murSite) && m.murSite.length < 254) {
    const site = siteOf(m.murSite), on = !!m.on;
    run(async () => {
      const { murs = {} } = await chrome.storage.local.get('murs');
      murs[site] = on;
      await chrome.storage.local.set({ murs });
      if (typeof m.tab === 'number') await donnerReglages(site, m.tab);
      reply({ mur: on });
    });
    return true;
  }
  if (typeof m.libreSite === 'string' && SITE_RX.test(m.libreSite) && m.libreSite.length < 254) {
    autoriser(siteOf(m.libreSite), !!m.on, typeof m.tab === 'number' ? m.tab : -1).then(() => reply({ libre: !!m.on }));
    return true;
  }
  // « Ce site marche mal » : une étape de la recherche, ou protection coupée remise.
  if (typeof m.enquete === 'string' && SITE_RX.test(m.enquete) && m.enquete.length < 254 && typeof m.tab === 'number' && /^(debut|oui|non|stop)$/.test(m.action)) {
    run(async () => { let r = null; try { r = await mener(m); } finally { reply(r); } });
    return true;
  }
  if (typeof m.remettre === 'string' && SITE_RX.test(m.remettre) && m.remettre.length < 254) {
    run(async () => {
      const { coupes = {} } = await chrome.storage.local.get('coupes');
      delete coupes[siteOf(m.remettre)];
      await chrome.storage.local.set({ coupes });
      try { await apply(); } finally { reply(true); }
    });
    return true;
  }
  if (m.listesRetour === true) { revenirListes(false).then(reply, () => reply(false)); return true; }
  // Ancien mode doux (avant la 1.24) : remis comme avant.
  if (typeof m.bugue === 'string' && SITE_RX.test(m.bugue) && m.bugue.length < 254) {
    const site = siteOf(m.bugue);
    run(async () => {
      const { doux = [] } = await chrome.storage.local.get('doux');
      await chrome.storage.local.set({ doux: m.on ? [...new Set([...doux, site])].slice(-300) : doux.filter((d) => d !== site) });
      try { await apply(); } finally { reply({ doux: !!m.on }); }
    });
    return true;
  }
  // Sponsors et règles avancées : réglages du panneau.
  if (m.sponsorsReglage && typeof m.sponsorsReglage === 'object') {
    const cats = (Array.isArray(m.sponsorsReglage.cats) ? m.sponsorsReglage.cats : []).filter((c) => CATS.includes(c));
    run(async () => {
      await chrome.storage.local.set({ sponsors: { coupe: !!m.sponsorsReglage.coupe, cats: cats.length ? cats : ['sponsor'] } });
      try { await apply(); } finally { reply(true); }
    });
    return true;
  }
  if (typeof m.bouclier === 'boolean') {
    (async () => {
      const n0 = ++choix.bouclier;
      await chrome.storage.local.set({ bouclier: m.bouclier ? {} : { coupe: true } });
      run(apply); // pose ou retire la surveillance des fausses alertes
      while (boucEnCours) await boucEnCours;
      if (n0 === choix.bouclier) { if (m.bouclier) await majBouclier(true); else await ecrireBase('arnaques', []); }
      reply((await chrome.storage.local.get('bouclier')).bouclier);
    })().catch(() => reply(null));
    return true;
  }
  if (typeof m.vite === 'boolean') {
    run(async () => {
      await chrome.storage.local.set({ vite: m.vite ? {} : { coupe: true } });
      try { await apply(); } finally { reply(true); }
    });
    return true;
  }
  if (typeof m.av1 === 'boolean') {
    run(async () => {
      const { av1 = {} } = await chrome.storage.local.get('av1');
      await chrome.storage.local.set({ av1: { ...av1, on: m.av1 } });
      try { await apply(); } finally { reply(true); }
    });
    return true;
  }
  if (typeof m.avancees === 'boolean') { basculerAvancees(m.avancees).then(reply, () => reply(null)); return true; }
  // Listes publiques coupées ou remises dans le panneau (ou relues tout de suite).
  if (typeof m.listesPub === 'boolean') { basculerListes(m.listesPub).then(reply, () => reply(null)); return true; }
  if (typeof m.basculer === 'string' && SITE_RX.test(m.basculer) && m.basculer.length < 254) {
    run(async () => {
      const off = await offList();
      // Coupé par son site principal (« journal.fr » vaut pour « photo.journal.fr ») : c'est ce réglage-là qui est retiré, sinon rien ne changerait.
      const par = off.filter((d) => isOff(m.basculer, [d]));
      await chrome.storage.local.set({ off: par.length ? off.filter((d) => !par.includes(d)) : [...off, m.basculer].sort() });
      try { await apply(); } finally { reply({ off: !par.length, par }); }
    });
    return true;
  }
  // Liste des régies apprises (celles actives sur ce site d'abord, puis les plus récentes).
  if (typeof m.liste === 'string') {
    (async () => {
      await memoirePrete();
      const { appris = {} } = await chrome.storage.local.get('appris'), t = Date.now();
      const site = siteOf(m.liste);
      const list = Object.entries(appris).map(([h, v]) => {
        const s = mem.h[h] || {};
        return { h, partout: isGlobal(v), ici: v.s.includes(site), n: v.s.length, t: v.t || 0, c: confianceDe(v, s, t, mem.depuis), r: Object.keys(s.r || {}), vu: Math.max(v.t || 0, s.vu || 0), k: s.k || 0, e: !!v.e, non: v.non || [], p: prochaineDe(v, s, t, mem.depuis) };
      });
      list.sort((a, b) => (b.ici || b.partout) - (a.ici || a.partout) || b.t - a.t);
      reply(list.slice(0, 500));
    })();
    return true;
  }
  // Régie retirée à la main : débloquée partout, et plus jamais apprise.
  if (typeof m.retirer === 'string' && SITE_RX.test(m.retirer) && m.retirer.length < 254) {
    run(async () => {
      const { appris = {}, exclus = [] } = await chrome.storage.local.get(['appris', 'exclus']);
      delete appris[m.retirer];
      await memoirePrete();
      delete mem.h[m.retirer];
      garderMemoire();
      const next = [...exclus.filter((h) => h !== m.retirer), m.retirer].slice(-500);
      await chrome.storage.local.set({ appris, exclus: next });
      try { await apply(); } finally { reply({ ok: true }); }
    });
    return true;
  }
  // « Oublier ce site » : ce qui a été appris ou bloqué à la main sur ce site est effacé.
  if (typeof m.oublier === 'string' && SITE_RX.test(m.oublier)) {
    const site = siteOf(m.oublier);
    run(async () => {
      const { appris = {}, caches = {}, sources = {}, avantRegles = {}, redirs = {}, murs = {}, pieges = {}, popok = [] } = await chrome.storage.local.get(['avantRegles', 'sources', 'appris', 'caches', 'redirs', 'murs', 'pieges', 'popok']);
      await memoirePrete();
      for (const x of [...Object.values(mem.h), ...Object.values(mem.pardons)]) for (const k of ['c', 'x', 's', 'v']) if (x[k]) x[k] = x[k].filter((q) => q !== site);
      mem.revues = mem.revues.filter((x) => x.s !== site);
      garderMemoire();
      for (const [h, v] of Object.entries(appris)) {
        if (v.non) { v.non = v.non.filter((s) => s !== site); if (!v.non.length) delete v.non; }
        if (siteOf(h) === site) { delete appris[h]; continue; } // un domaine de ce site pris pour une régie ailleurs
        if (!v.s.includes(site)) continue;
        if (v.f || v.s.length <= 1) delete appris[h];
        else v.s = v.s.filter((s) => s !== site);
      }
      delete caches[site];
      delete sources[site];
      delete avantRegles[site];
      delete redirs[site];
      delete murs[site];
      delete pieges[site];
      await chrome.storage.local.set({ avantRegles, appris, caches, sources, redirs, murs, pieges, popok: popok.filter((s) => s !== site) });
      try { await apply(); } finally { reply({ ok: true }); }
    });
    return true;
  }
});

// ───────── Mise à jour par AstraHub ─────────
// Le navigateur ne relit une extension non empaquetée qu'à son redémarrage. Quand AstraHub a réécrit ses fichiers
// (nouvelle version d'AstraBlocker, ou listes anti-pub changées), elle se recharge d'elle-même, sans attendre.
const RELUS = ['manifest.json', 'listes.json', 'reglages-youtube.js'];
let reluA = 0;
const lireDisque = async (f) => {
  const r = await fetch(chrome.runtime.getURL(f), { cache: 'no-store' });
  if (!r.ok) throw new Error(f);
  return r.text();
};
const empreinte = (t) => {
  let h = 5381;
  for (let i = 0; i < t.length; i++) h = ((h << 5) + h + t.charCodeAt(i)) | 0;
  return t.length + ':' + (h >>> 0).toString(36);
};
async function relire() {
  if (Date.now() - reluA < 60000) return; // une fois par minute au plus
  reluA = Date.now();
  try {
    const textes = await Promise.all(RELUS.map(lireDisque));
    const version = JSON.parse(textes[0]).version;
    const sig = textes.map(empreinte).join(';');
    const { relu } = await chrome.storage.session.get('relu'); // état des fichiers au chargement de l'extension
    if (!relu) { await chrome.storage.session.set({ relu: sig }); if (version === chrome.runtime.getManifest().version) return; }
    else if (relu === sig) return;
    const { recharge = 0 } = await chrome.storage.local.get('recharge');
    if (Date.now() - recharge < 300000) return; // jamais en boucle
    await chrome.storage.local.set({ recharge: Date.now() });
    await loaded; // compteurs gardés
    clearTimeout(flushTimer);
    await chrome.storage.local.set({ total, jours });
    chrome.runtime.reload();
  } catch (_) { /* fichier en cours d'écriture ou illisible : revu plus tard */ }
}
relire();
chrome.webNavigation.onCommitted.addListener((d) => { if (d.frameId === 0) relire(); });
