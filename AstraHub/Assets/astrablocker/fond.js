// AstraBlocker — service de fond.
// - Inscrit les scripts de la page (YouTube, anti pop-up, relais, masquage) en excluant les sites où l'utilisateur
//   a coupé AstraBlocker, et autorise tout sur ces sites (règle réseau prioritaire).
// - Compte ce qui est bloqué, par onglet (pastille de l'icône) et au total.
// - Ferme les onglets et fenêtres ouverts par une page qui mènent à une régie publicitaire connue.
// - Retient les liens de pub du site lui-même (« murs de pubs » : /go/<jeton> renvoyé vers une régie), connus d'avance
//   ou appris quand un tel onglet aboutit chez une régie, et les donne à l'anti pop-up de la page : ils n'ouvrent plus rien.
//   Mode « mur de pubs » (par site) : pour un site qui vérifie que ses pubs s'ouvrent avant de lancer la vidéo, seul
//   le clic de l'utilisateur sur le bouton du site ouvre la pub, pour de vrai ; tous les autres pop-ups restent bloqués.
// - Apprend les régies prises sur le fait par la page (pop-up refusé, cadre ou bloc de pub détecté, élément bloqué
//   à la main) : leurs requêtes sont bloquées sur ce site, puis partout dès qu'elles sont vues sur deux sites
//   (ou tout de suite pour un pop-up au clic dans le vide).
// - Nettoie les liens des paramètres de pistage (règles « liens ») et compte les bandeaux de cookies refusés.
// - Reçoit chaque jour les listes publiques (listes.js) et masque les emplacements de pub vides (masques.js).
// - Prévient avant d'ouvrir un site d'arnaque connu (bouclier.js), sans jamais donner l'adresse à personne.
// - Demande à SponsorBlock les passages sponsorisés d'une vidéo YouTube, avec un code commun à beaucoup de vidéos.
// - Lit les réparations publiées pour AstraBlocker (reparations.js) : des réglages vérifiés, jamais du code.
// - Remarque quand des pubs repassent (pannes.js), cherche une réparation et le dit dans le panneau.
// Le reste ne quitte pas le navigateur.
'use strict';
importScripts('listes.js'); // listes publiques : sources et traduction
importScripts('apprentissage.js'); // reconnaître un pisteur à sa conduite
importScripts('bouclier.js'); // sites d'arnaque, et base du navigateur
importScripts('reparations.js'); // réglages publiés : vérification
importScripts('pannes.js'); // remarquer que des pubs repassent
importScripts('avancees.js'); // règles avancées des listes (coupées d'office)

const YT = ['*://*.youtube.com/*', '*://*.youtube-nocookie.com/*'];
const ALL = ['<all_urls>'];
const SITE_RX = /^(?=.*[a-z])[a-z0-9-]+(\.[a-z0-9-]+)*$/;
const siteOf = (host) => {
  host = String(host || '').toLowerCase().replace(/\.$/, '');
  if (!host || /^[\d.]+$/.test(host) || host.includes(':')) return host;
  const p = host.split('.');
  if (p.length <= 2) return host;
  const n = p[p.length - 2].length <= 3 && p[p.length - 1].length <= 2 ? 3 : 2;
  return p.slice(-n).join('.');
};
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
const scriptsFor = (off, doux = [], coupe = []) => {
  const motifs = (l) => l.map((d) => `*://*.${d}/*`);
  const ex = motifs(off).concat(VERIF), exDoux = ex.concat(motifs(doux));
  const s = (o, page) => ({ ...o, excludeMatches: page ? exDoux : ex });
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
  ].filter((x) => !coupe.includes(x.id));
};

const SESSION_BASE = 2100000000; // au-dessus des numéros d'onglets, qui servent aussi de numéros de règles (murTab)
async function apply() {
  const { off = [], appris = {}, doux: douxIci = [], reparations: rep = {} } = await chrome.storage.local.get(['off', 'appris', 'doux', 'reparations']);
  const doux = [...new Set([...douxIci, ...(rep.doux || [])])].filter((d) => !/(^|\.)youtube(-nocookie)?\.com$/.test(d));
  const want = scriptsFor(off, doux, rep.coupe || []);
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
  // Réparations publiées.
  if (rep.laisser?.length) rules.push({ id: 4, priority: 60, action: { type: 'allow' }, condition: { requestDomains: rep.laisser } });
  if (rep.bloquer?.length) rules.push({ id: 5, priority: 40, action: { type: 'block' }, condition: { requestDomains: rep.bloquer, excludedResourceTypes: ['main_frame'] } });
  // Régies apprises : partout, ou seulement sur les sites où elles ont été prises.
  const entries = Object.entries(appris);
  const everywhere = entries.filter(([, v]) => isGlobal(v)).map(([h]) => h);
  if (everywhere.length) rules.push({ id: 2, priority: 1, action: { type: 'block' }, condition: { requestDomains: everywhere, excludedResourceTypes: ['main_frame'], ...(doux.length ? { excludedInitiatorDomains: doux } : {}) } });
  const bySite = new Map();
  for (const [h, v] of entries) {
    if (isGlobal(v)) continue;
    for (const s of v.s) { if (doux.includes(s)) continue; if (!bySite.has(s)) bySite.set(s, []); bySite.get(s).push(h); }
  }
  let id = 10;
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
    const vieux = (await dnr.getDynamicRules()).filter((r) => r.id < LISTES_BASE).map((r) => r.id);
    await dnr.updateDynamicRules({ removeRuleIds: vieux, addRules: rules.filter((r) => r.id === 1) });
    await chrome.storage.local.set({ offPose: pose });
  }
}

// Les changements passent l'un après l'autre.
let chain = Promise.resolve();
const run = (f) => (chain = chain.then(f).catch((e) => console.error('AstraBlocker', e)));
const offList = async () => (await chrome.storage.local.get('off')).off || [];
let learnedEverywhere = new Set();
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
chrome.runtime.onStartup.addListener(() => {}); // réveille le service au lancement : les règles de session sont reposées
let applyTimer = 0;
const applySoon = () => { clearTimeout(applyTimer); applyTimer = setTimeout(() => run(apply), 1200); };

// ───────── Apprentissage ─────────
const siteOfTab = (tab) => { try { return siteOf(new URL(tab.url).hostname); } catch (_) { return ''; } };
const offHere = (site, off) => off.some((d) => d === site || d.endsWith('.' + site) || site.endsWith('.' + d));
function learnHosts(hosts, site, fort) {
  hosts = hosts.map((h) => String(h || '').toLowerCase().replace(/^www\./, '')).filter((h) => {
    const hs = siteOf(h);
    return h.length < 254 && SITE_RX.test(h) && hs.includes('.') && hs !== site && !NEVER.has(hs) && !/^google\.[a-z.]+$/.test(hs);
  });
  if (!hosts.length || !site || !SITE_RX.test(site)) return;
  run(async () => {
    const { appris = {}, off = [], exclus = [] } = await chrome.storage.local.get(['appris', 'off', 'exclus']);
    if (offHere(site, off)) return;
    let changed = false, vieux = false;
    for (const h of hosts) {
      if (exclus.includes(h)) continue; // retirée à la main : plus jamais apprise
      const v = appris[h] || { s: [], f: 0, t: 0 };
      const was = JSON.stringify(v);
      if (!v.s.includes(site)) v.s = [...v.s, site].slice(-20);
      if (fort) v.f = 1;
      if (JSON.stringify(v) !== was || !appris[h]) changed = true;
      if (Date.now() - v.t > 86400000) vieux = true;
      v.t = Date.now();
      appris[h] = v;
    }
    if (!changed && !vieux) return; // rien de neuf : écrire réveillerait tous les onglets ouverts
    const keys = Object.keys(appris);
    if (keys.length > MAX_HOSTS) keys.sort((a, b) => appris[a].t - appris[b].t).slice(0, keys.length - MAX_HOSTS).forEach((k) => delete appris[k]);
    await chrome.storage.local.set({ appris });
    if (changed) applySoon();
  });
}

// Pisteurs : chaque réponse d'un autre site est jugée sur ce qu'elle rend (apprentissage.js). Gardé en mémoire, écrit au plus
// toutes les quatre secondes. Vu sur trois sites, le serveur rejoint les régies apprises : visible et retirable dans le panneau.
const envoyes = new Map();
let pistes = null, ecrire = 0;
const pistesPretes = () => (pistes ? Promise.resolve(pistes) : chrome.storage.local.get('pistes').then((x) => pistes || (pistes = x.pistes || {})));
const SUIVI = { urls: ['http://*/*', 'https://*/*'], types: ['image', 'ping', 'xmlhttprequest', 'stylesheet', 'font', 'media', 'sub_frame'] };
const tiersDe = (d) => {
  if (d.tabId < 0 || !d.initiator || !/^https?:/.test(d.initiator)) return null;
  const hote = hostOf(d.url).toLowerCase(), hs = siteOf(hote), site = siteOf(hostOf(d.initiator));
  return !site || hs === site || !hs.includes('.') || site === 'youtube.com' || NEVER.has(hs) || /^google\.[a-z.]+$/.test(hs) ? null : { hote, site };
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
  pistesPretes().then((p) => {
    const v = p[qui.hote];
    if (v && (v.u || (avis === 'piste' && v.s.includes(qui.site)))) return; // rien de nouveau
    if (noterPiste(p, qui.hote, qui.site, avis, Date.now())) { learnHosts([qui.hote], qui.site, true); delete p[qui.hote]; }
    if (!ecrire) ecrire = setTimeout(() => { ecrire = 0; chrome.storage.local.set({ pistes: elaguerPistes(p, Date.now()) }); }, 4000);
  });
}, SUIVI, ['responseHeaders', 'extraHeaders']);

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
const ZERO = () => ({ pub: 0, popup: 0 });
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
  const l = await chrome.storage.local.get(['total', 'jours', 'alertes']);
  signal = alertesEnCours(l.alertes, Date.now()).some((a) => !a.vu);
  total = l.total || ZERO();
  jours = l.jours || {};
})();

let flushTimer = 0;
const flush = () => {
  flushTimer = 0;
  chrome.storage.session.set({ tabs: Object.fromEntries(perTab) });
  chrome.storage.local.set({ total, jours });
};

const badge = (tabId, c) => {
  const n = c.pub + c.popup;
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

// Requêtes bloquées par les règles réseau ; le cadre ou l'image bloqués sont repliés dans la page.
if (chrome.declarativeNetRequest.onRuleMatchedDebug) {
  chrome.declarativeNetRequest.onRuleMatchedDebug.addListener((i) => {
    const r = i.request;
    const id = i.rule.ruleId;
    // Le navigateur signale aussi les règles qui laissent passer : rien n'y est bloqué, donc rien à compter ni à masquer.
    if (i.rule.rulesetId === '_dynamic' && (id === 1 || id >= LISTES_EXC)) return; // coupure par site, exception d'une liste
    if (i.rule.rulesetId === '_session' && (id <= SESSION_BASE + 1 || id === SESSION_BASE + 3 || id === SESSION_BASE + 4)) return; // pub du mur ouverte par l'utilisateur, coupure par site, site en douceur, réparation
    if (i.rule.rulesetId === 'liens') { bump(-1, 'lien'); return; } // lien nettoyé (compté au total seulement)
    bump(r.tabId, 'pub');
    temoinSite(r.tabId, true);
    if (r.tabId < 0 || !['sub_frame', 'image', 'object', 'media'].includes(r.type)) return;
    const frameId = r.type === 'sub_frame' ? r.parentFrameId : r.frameId;
    if (frameId >= 0) chrome.tabs.sendMessage(r.tabId, { masquer: r.url }, { frameId }).catch(() => {});
  });
}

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
  if (zone === 'sites') majListes(true);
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
  const { off = [], doux = [], murs = {}, reparations: rep = {}, listesPub = {} } = await chrome.storage.local.get(['off', 'doux', 'murs', 'reparations', 'listesPub']);
  if (listesPub.coupe || !listesPub.t || isOff(h, off.concat(doux, rep.doux || [])) || murs[siteOf(h)] === true) return; // choix de l'utilisateur : pas une panne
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
    v: 1, version: chrome.runtime.getManifest().version, navigateur: brand(), total, coupes: off.length,
    jours: Object.fromEntries(Object.entries(jours).sort((a, b) => (a[0] < b[0] ? 1 : -1)).slice(0, 70)),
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
const VIDE = () => ({ m: { precis: {}, sauf: {}, jetons: new Set(), sansGen: new Set(), sansTout: new Set() } });
const regiesPretes = () => (regiesMem || (regiesMem = chrome.storage.local.get('listesRegies').then(({ listesRegies = '' }) => new Set(listesRegies.split(' ')), () => new Set())));
const listesPretes = () => (listesMem || (listesMem = chrome.storage.local.get('listesMasques').then(({ listesMasques: m }) => (m ? {
  m: { ...m, jetons: new Set(m.jetons), sansGen: new Set(m.sansGen), sansTout: new Set(m.sansTout) },
} : VIDE()), VIDE)));
async function poserRegles(ajout) {
  const dnr = chrome.declarativeNetRequest;
  const anciennes = (await dnr.getDynamicRules()).filter((r) => r.id >= LISTES_BASE).map((r) => r.id);
  // Une seule règle refusée fait échouer tout le lot : elle est retirée et le lot est reposé.
  for (let essai = 0; ; essai++) {
    try { await dnr.updateDynamicRules({ removeRuleIds: anciennes, addRules: ajout }); return ajout.length; } catch (e) {
      const m = /rule with id (\d+)/i.exec(String(e));
      if (!m || essai >= 60) throw e;
      ajout = ajout.filter((r) => r.id !== Number(m[1]));
    }
  }
}
// Une liste publique, ou sa copie de secours quand son serveur ne la donne plus.
const recevoir = async (l) => {
  for (const u of [l.url, l.secours]) {
    if (!u) continue;
    try {
      const r = await fetch(u, { cache: 'no-cache', credentials: 'omit', referrerPolicy: 'no-referrer', signal: AbortSignal.timeout(60000) });
      const texte = r.ok ? await r.text() : '';
      if (texte.length > 5000 && texte.length < 6e7 && !/^\s*</.test(texte)) return texte;
    } catch (_) { /* copie suivante */ }
  }
  return '';
};
let majEnCours = null, listesJugees = 0;
const majListes = (force) => (majEnCours || (majEnCours = (async () => {
  const { listesPub: etat = {} } = await chrome.storage.local.get('listesPub');
  const version = chrome.runtime.getManifest().version;
  if (etat.coupe) return;
  if (!force && etat.version === version && Date.now() - (etat.t || 0) < JOUR) return;
  if (!force && Date.now() - (etat.essai || 0) < 3600000 && etat.version === version) return;
  await chrome.storage.local.set({ listesPub: { ...etat, version, essai: Date.now() } });
  const recues = await Promise.all(LISTES_PUB.map(async (l) => {
    const texte = await recevoir(l);
    return texte ? { ...l, texte } : null;
  }));
  const bonnes = recues.filter(Boolean);
  // Sans les listes principales ou celle des exceptions, un site pourrait casser : on garde les précédentes.
  if (!recues[0] || !recues.at(-1) || bonnes.length < LISTES_PUB.length - 2) return;
  // Une grande liste manque : les précédentes restent, une semaine au plus, si leurs règles sont bien encore en place.
  const enPlace = (await chrome.declarativeNetRequest.getDynamicRules()).filter((r) => r.id >= LISTES_BASE).length;
  if (enPlace > (etat.regles || 0) / 2 && etat.t && etat.version === version && Date.now() - etat.t < 7 * JOUR && LISTES_PUB.some((l, i) => l.domaines && !recues[i])) return;
  const place = (chrome.declarativeNetRequest.MAX_NUMBER_OF_DYNAMIC_RULES || 5000) - 2500; // reste : régies apprises
  const r = compilerListes(bonnes, place);
  const n = await poserRegles(r.regles);
  const { listesPub: apres = {} } = await chrome.storage.local.get('listesPub');
  if (apres.coupe) { await poserRegles([]); return; } // coupées pendant la réception
  await chrome.storage.local.set({
    listesRegies: r.regies.join(' '), listesMasques: r.masques,
    listesPub: { version, essai: Date.now(), t: Date.now() - (bonnes.length < LISTES_PUB.length ? JOUR - 3600000 : 0), domaines: r.domaines, regles: n, listes: bonnes.length },
  });
  listesMem = regiesMem = null;
  await rangerAvancees(bonnes);
})().catch((e) => console.warn('AstraBlocker : listes publiques', e)).finally(() => {
  majEnCours = null;
  if (navigator.onLine === false || Date.now() - listesJugees < 600000) return;
  listesJugees = Date.now();
  chrome.storage.local.get('listesPub').then(({ listesPub = {} }) => surPannes((_, alertes) => { const q = temoinListes(alertes, listesPub, Date.now()); return q && [q, 'listes']; }));
})));
// Listes déjà en place : la mise à jour attend 20 secondes, pour ne jamais tomber pendant le lancement du navigateur.
let majPrevue = 0;
const majTranquille = async () => {
  if (majPrevue || majEnCours) return;
  const { listesPub: etat = {} } = await chrome.storage.local.get('listesPub');
  lireReparations();
  if (!etat.t) majListes().then(majBouclier);
  else if (!majPrevue) majPrevue = setTimeout(() => { majPrevue = 0; majListes().then(majBouclier); }, 20000);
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
  const { off = [], doux = [], reparations: rep = {} } = await chrome.storage.local.get(['off', 'doux', 'reparations']);
  return off.concat(doux, rep.doux || []);
};
const pourHote = (m, h) => Object.entries(m || {}).flatMap(([k, l]) => (h === k || h.endsWith('.' + k) ? l : []));
const estYT = (h) => /(^|\.)youtube(-nocookie)?\.com$/.test(h);
chrome.webNavigation.onCommitted.addListener(async (d) => {
  const h = hostOf(d.url);
  if (!/^https?:/.test(d.url) || estYT(h)) return;
  const [{ m }, off, rep] = await Promise.all([listesPretes(), sansMasques(), reparations()]);
  if (isOff(h, off)) return;
  const montrer = pourHote(rep.montrer, h);
  cacher(d.tabId, d.documentId, [...masquesPour(m, h).css.filter((x) => !montrer.includes(x)), ...pourHote(rep.masquer, h)]);
});
async function masquerJetons(l, sender) {
  const h = hostOf(sender.url || '') || hostOf(sender.origin || '');
  if (!h || estYT(h)) return;
  const [{ m }, off, rep] = await Promise.all([listesPretes(), sansMasques(), reparations()]);
  const montrer = pourHote(rep.montrer, h);
  if (isOff(h, off) || isOff(hostOf((sender.tab && sender.tab.url) || ''), off)) return;
  const trouves = l.filter((s) => typeof s === 'string' && m.jetons.has(s));
  if (!trouves.length) return;
  const p = masquesPour(m, h);
  if (p.generique) cacher(sender.tab.id, sender.documentId, trouves.filter((s) => !p.non.has(s) && !montrer.includes(s)));
}

// ───────── Réparations publiées ─────────
const reparations = async () => (await chrome.storage.local.get('reparations')).reparations || {};
let repEnCours = false;
async function lireReparations(force) {
  if (repEnCours) return;
  repEnCours = true;
  try {
    const { repLu = 0, reparations: avant = {} } = await chrome.storage.local.get(['repLu', 'reparations']);
    if (!force && Date.now() - repLu < 6 * 3600000 && avant.pour === chrome.runtime.getManifest().version) return;
    await chrome.storage.local.set({ repLu: Date.now() });
    const r = await fetch(REPARATIONS_URL, { cache: 'no-cache', credentials: 'omit', referrerPolicy: 'no-referrer', signal: AbortSignal.timeout(15000) });
    if (!r.ok && r.status !== 404) return; // panne : les dernières réparations restent
    const texte = r.ok ? await r.text() : '';
    const pour = chrome.runtime.getManifest().version;
    let lues = null;
    if (texte && texte.length < 200000) try { lues = validerReparations(JSON.parse(texte), pour); } catch (_) { return; } // fichier abîmé : ignoré
    const neuf = { ...(lues || {}), pour };
    if (JSON.stringify(neuf) === JSON.stringify(avant)) return;
    await chrome.storage.local.set({ reparations: neuf });
    if (lues?.youtube.marques.length) {
      const { marquesYT: m = {} } = await chrome.storage.local.get('marquesYT');
      await chrome.storage.local.set({ marquesYT: { ...m, liste: [...new Set([...lues.youtube.marques, ...(m.liste || [])])].slice(0, 12) } });
    }
    run(apply);
  } catch (_) { /* sans réseau : revu plus tard */ } finally { repEnCours = false; }
}

// ───────── Bouclier anti-arnaque ─────────
let boucEnCours = null;
const majBouclier = (force) => (boucEnCours || (boucEnCours = (async () => {
  const { bouclier: e = {} } = await chrome.storage.local.get('bouclier');
  if (e.coupe || (force !== true && (Date.now() - (e.t || 0) < JOUR || Date.now() - (e.essai || 0) < 3600000))) return;
  await chrome.storage.local.set({ bouclier: { ...e, essai: Date.now() } });
  const noms = [];
  for (const l of ARNAQUES) {
    const n = nomsDe(await recevoir(l));
    if (n.length < l.min) return; // liste absente ou tronquée : l'ancienne reste
    for (const x of n) noms.push(x);
  }
  await ecrireBase('arnaques', rangerTiroirs(noms).map((t, i) => [i, t]));
  const { bouclier: apres = {} } = await chrome.storage.local.get('bouclier');
  if (apres.coupe) { await ecrireBase('arnaques', []); return; } // coupé pendant la réception
  await chrome.storage.local.set({ bouclier: { t: Date.now(), essai: Date.now(), n: noms.length } });
})().catch((x) => console.warn('AstraBlocker : bouclier', x)).finally(() => { boucEnCours = null; })));
const quittes = new Map(); // onglet -> « Revenir » cliqué
const avertis = new Map(); // onglet -> dernier nom vérifié, pour ne pas chercher deux fois la même page
async function verifierArnaque(d) {
  if (d.frameId !== 0 || d.tabId < 0 || !/^https?:/.test(d.url) || d.documentLifecycle === 'prerender') return; // page préparée d'avance : vue quand elle s'affiche
  const h = hostOf(d.url).toLowerCase().replace(/\.$/, '');
  if (!h || avertis.get(d.tabId) === h) return;
  avertis.set(d.tabId, h);
  // Tout est demandé en même temps : l'avertissement doit passer avant la page. L'adresse d'avant sert au bouton « Revenir ».
  const [{ bouclier: e = {}, confiance = [], off = [], reparations: rep = {} }, quoi, onglet] = await Promise.all([
    chrome.storage.local.get(['bouclier', 'confiance', 'off', 'reparations']), estArnaque(h, siteOf(h)), chrome.tabs.get(d.tabId).catch(() => null)]);
  if (e.coupe || rep.coupe?.includes('bouclier') || isOff(h, off) || isOff(h, confiance) || isOff(h, rep.laisser || [])) return;
  if (!quoi || avertis.get(d.tabId) !== h) return;
  bump(-1, 'arnaque');
  if (born.has(d.tabId)) { // fenêtre ouverte par une page : refermée, elle n'a rien demandé à l'utilisateur
    const b = born.get(d.tabId);
    born.delete(d.tabId);
    sansMur(d.tabId);
    chrome.tabs.remove(d.tabId).catch(() => {});
    bump(b.src, 'popup');
    return;
  }
  if (Date.now() - (quittes.get(d.tabId) || 0) < 3000) { chrome.tabs.update(d.tabId, { url: 'chrome://newtab/' }).catch(() => {}); return; } // « Revenir » ne ramène jamais au site dangereux
  const avant = onglet && /^https?:/.test(onglet.url || '') && hostOf(onglet.url).toLowerCase() !== h ? onglet.url : '';
  const q = new URLSearchParams({ u: d.url, ...(quoi === 'liste' ? {} : { m: quoi }), ...(avant ? { r: avant } : {}) });
  chrome.tabs.update(d.tabId, { url: chrome.runtime.getURL('arnaque.html') + '#' + q }).catch(() => {});
}
chrome.webNavigation.onBeforeNavigate.addListener((d) => { verifierArnaque(d).catch(() => {}); });
chrome.tabs.onUpdated.addListener((tabId, c) => { // redirection, ou page préparée d'avance qui s'affiche
  if (!c.url) return;
  if (!/^https?:/.test(c.url)) avertis.delete(tabId);
  else verifierArnaque({ frameId: 0, tabId, url: c.url }).catch(() => {});
});
chrome.tabs.onRemoved.addListener((t) => { avertis.delete(t); quittes.delete(t); });

// ───────── Règles avancées ─────────
// Rangées par site : une page n'ouvre que ses propres tiroirs, et un site sans règle ne reçoit rien.
const AVANCEES_LISTES = /^uBlock (filters|quick fixes|privacy|unbreak)$/;
let avancOn = null;
const avanceesOn = async () => {
  if (avancOn === null) { const { avancees: a = {}, reparations: rep = {} } = await chrome.storage.local.get(['avancees', 'reparations']); avancOn = !!a.on && !rep.coupe?.includes('avancees'); }
  return avancOn;
};
chrome.storage.onChanged.addListener((c, zone) => { if (zone === 'local' && (c.avancees || c.reparations)) avancOn = null; });
async function rangerAvancees(listes) {
  if (!(await avanceesOn())) return;
  const { m, nb } = compilerAvancees(listes.filter((l) => AVANCEES_LISTES.test(l.nom)).map((l) => l.texte));
  if (m.size < 100) return;
  await ecrireBase('avancees', [...m]);
  await chrome.storage.local.set({ avancees: { on: true, n: nb, sites: m.size } });
}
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
  if (!r || isOff(h, off)) return;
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
    if (!b.vide || NEVER.has(siteOf(host)) || UTILE.test(host + path)) return;
    const r = await reglagesSite(siteOf(b.srcHost));
    if (!r.strict || r.libre) return;
  }
  if (isOff(b.srcHost, await offList())) return;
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
      const avant = new URLSearchParams(new URL(sender.url).hash.slice(1)).get('r') || '';
      if (/^https?:\/\//.test(avant)) chrome.tabs.update(id, { url: avant }).catch(() => {});
      else { quittes.set(id, Date.now()); chrome.tabs.goBack(id).catch(() => chrome.tabs.update(id, { url: 'chrome://newtab/' })).catch(() => {}); }
      return;
    }
    if (!REP_HOTE.test(m.confiance)) return;
    chrome.storage.local.get('confiance').then(({ confiance = [] }) => chrome.storage.local.set({ confiance: [...new Set([...confiance, m.confiance])].slice(-300) })).then(() => reply(true), () => reply(false));
    return true;
  }
  if (Array.isArray(m.jetons) && sender.tab) { masquerJetons(m.jetons.slice(0, 4000), sender).catch(() => {}); return; }
  if (m.compte && sender.tab) {
    for (const k of ['pub', 'popup', 'cookie']) {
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
    const site = siteOfTab(sender.tab), host = String(m.appris.host || ''), fort = !!m.appris.fort;
    if (!sender.frameId) { learnHosts([host], site, fort); return; } // page principale : déjà vérifié par relais.js
    // Cadre secondaire : il ne voit pas la page principale, qui dit si ce domaine sert le site lui-même (CDN maison).
    chrome.tabs.sendMessage(sender.tab.id, { partenaire: host }, { frameId: 0 })
      .then((p) => p === true, () => false)
      .then((p) => { if (!p) learnHosts([host], site, fort); });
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
      const { appris = {} } = await chrome.storage.local.get('appris');
      let gone = 0;
      for (const [h, v] of Object.entries(appris)) {
        if (hosts.includes(h) || (sites.includes(siteOf(h)) && v.s.includes(site))) { delete appris[h]; gone++; }
      }
      if (!gone) return;
      await chrome.storage.local.set({ appris });
      await apply();
      chrome.tabs.reload(tabId).catch(() => {});
    });
    return;
  }
  // Élément bloqué à la main : masqué sur ce site, et ses régies apprises pour ce site.
  if (m.cacher && sender.tab && typeof m.cacher.selector === 'string' && m.cacher.selector.length < 600) {
    const site = siteOfTab(sender.tab);
    if (!site) return;
    run(async () => {
      const { caches = {} } = await chrome.storage.local.get('caches');
      const list = caches[site] || [];
      if (!list.includes(m.cacher.selector)) caches[site] = [...list, m.cacher.selector].slice(-200);
      await chrome.storage.local.set({ caches });
    });
    if (Array.isArray(m.cacher.hosts)) learnHosts(m.cacher.hosts.slice(0, 20), site, false);
    return;
  }
  if (!(sender.url || '').startsWith(chrome.runtime.getURL('panneau.html'))) return; // la suite vient du panneau uniquement
  if (typeof m.etat === 'number') {
    (async () => {
      await loaded;
      const { off = [], appris = {}, caches = {}, redirs = {}, murs = {}, popok = [], pieges = {}, doux = [] } = await chrome.storage.local.get(['off', 'appris', 'caches', 'redirs', 'murs', 'popok', 'pieges', 'doux']);
      const site = siteOf(typeof m.site === 'string' ? m.site : '');
      const all = Object.values(appris);
      reply({
        ...(perTab.get(m.etat) || ZERO()), total, off: typeof m.site === 'string' && off.includes(m.site),
        appris: all.length, ici: all.filter((v) => isGlobal(v) || v.s.includes(site)).length, caches: (caches[site] || []).length,
        mur: site && (redirsOf(site, redirs).length || typeof murs[site] === 'boolean') ? murOf(site, murs) : null, // null : pas de mur de pubs connu ici
        libre: popok.includes(site), strict: estStrict(pieges[site]), doux: isOff(typeof m.site === 'string' ? m.site : '', doux), jours,
      });
    })();
    return true;
  }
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
  // « Ce site bugue » : traité en douceur, ou remis comme avant.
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
      if (boucEnCours) await boucEnCours;
      await chrome.storage.local.set({ bouclier: m.bouclier ? {} : { coupe: true } });
      if (m.bouclier) await majBouclier(true); else await ecrireBase('arnaques', []);
      reply((await chrome.storage.local.get('bouclier')).bouclier);
    })().catch(() => reply(null));
    return true;
  }
  if (typeof m.avancees === 'boolean') {
    (async () => {
      await chrome.storage.local.set({ avancees: { on: m.avancees } });
      if (majEnCours) await majEnCours;
      if (m.avancees) await majListes(true); else await ecrireBase('avancees', []);
      reply((await chrome.storage.local.get('avancees')).avancees);
    })().catch(() => reply(null));
    return true;
  }
  // Listes publiques coupées ou remises dans le panneau (ou relues tout de suite).
  if (typeof m.listesPub === 'boolean') {
    (async () => {
      const { listesPub: etat = {} } = await chrome.storage.local.get('listesPub');
      await chrome.storage.local.set({ listesPub: m.listesPub ? { ...etat, coupe: false } : { coupe: true } });
      if (m.listesPub) { if (majEnCours) await majEnCours; await majListes(true); } else {
        await poserRegles([]);
        await chrome.storage.local.remove(['listesRegies', 'listesMasques']);
        listesMem = regiesMem = null;
      }
      reply((await chrome.storage.local.get('listesPub')).listesPub);
    })().catch(() => reply(null));
    return true;
  }
  if (typeof m.basculer === 'string' && SITE_RX.test(m.basculer) && m.basculer.length < 254) {
    run(async () => {
      const off = await offList();
      const was = off.includes(m.basculer);
      const next = was ? off.filter((d) => d !== m.basculer) : [...off, m.basculer].sort();
      await chrome.storage.local.set({ off: next });
      try { await apply(); } finally { reply({ off: !was }); }
    });
    return true;
  }
  // Liste des régies apprises (celles actives sur ce site d'abord, puis les plus récentes).
  if (typeof m.liste === 'string') {
    (async () => {
      const { appris = {} } = await chrome.storage.local.get('appris');
      const site = siteOf(m.liste);
      const list = Object.entries(appris).map(([h, v]) => ({ h, partout: isGlobal(v), ici: v.s.includes(site), n: v.s.length, t: v.t || 0 }));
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
      const { appris = {}, caches = {}, redirs = {}, murs = {}, pieges = {}, popok = [] } = await chrome.storage.local.get(['appris', 'caches', 'redirs', 'murs', 'pieges', 'popok']);
      for (const [h, v] of Object.entries(appris)) {
        if (siteOf(h) === site) { delete appris[h]; continue; } // un domaine de ce site pris pour une régie ailleurs
        if (!v.s.includes(site)) continue;
        if (v.f || v.s.length <= 1) delete appris[h];
        else v.s = v.s.filter((s) => s !== site);
      }
      delete caches[site];
      delete redirs[site];
      delete murs[site];
      delete pieges[site];
      await chrome.storage.local.set({ appris, caches, redirs, murs, pieges, popok: popok.filter((s) => s !== site) });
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
