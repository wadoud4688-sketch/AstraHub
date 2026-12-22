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
// Tout reste dans le navigateur : rien n'est envoyé nulle part.
'use strict';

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
// Certains sites vérifient pourtant, sur leur serveur, que la pub s'est vraiment ouverte, et la vidéo reste bloquée :
// le mode « mur de pubs » (« mur » : actif d'office sur ces sites, interrupteur dans le panneau pour tous) laisse alors
// le clic de l'utilisateur sur le lien du site ouvrir sa pub dans un vrai onglet, chargé sans blocage. Le site n'est
// jamais trompé : une pub comptée est une pub ouverte.
const REDIR_CONNUS = [{ site: /^senpai-stream\.[a-z]+$/, chemin: '/go/', mur: true }];
const MAX_REDIRS = 200;
const TOKEN = /^[A-Za-z0-9_-]{20,}/;
const redirsOf = (site, redirs) => [...new Set([
  ...REDIR_CONNUS.filter((k) => k.site.test(site)).map((k) => k.chemin),
  ...((redirs[site] && redirs[site].p) || []),
])];
// Mode « mur de pubs » du site : le choix fait dans le panneau, sinon actif d'office sur les sites qui vérifient.
const murOf = (site, murs) => (typeof murs[site] === 'boolean' ? murs[site] : REDIR_CONNUS.some((k) => k.mur && k.site.test(site)));
const wallOf = (site, redirs, murs) => ({ p: redirsOf(site, redirs), mur: murOf(site, murs) });
const isWallLink = (path, paths) => paths.some((p) => path.startsWith(p) && TOKEN.test(path.slice(p.length)));

// ───────── Scripts de page et coupure par site ─────────
// Cadres de vérification « Je ne suis pas un robot » : ils contrôlent que le navigateur est d'origine. Aucun script
// d'AstraBlocker n'y entre, sinon la vérification tourne sans fin.
const VERIF = ['*://challenges.cloudflare.com/*', '*://*.hcaptcha.com/*', '*://*.recaptcha.net/*', '*://*.arkoselabs.com/*',
  '*://*.funcaptcha.com/*', '*://*.captcha-delivery.com/*'];
const scriptsFor = (off) => {
  const ex = off.map((d) => `*://*.${d}/*`).concat(VERIF);
  const s = (o) => ({ ...o, excludeMatches: ex });
  return [
    s({ id: 'yt-page', matches: YT, js: ['reglages-youtube.js', 'page.js'], runAt: 'document_start', world: 'MAIN', allFrames: true }),
    s({ id: 'yt-css', matches: YT, css: ['page.css'], runAt: 'document_start', allFrames: true }),
    s({ id: 'garde', matches: ALL, js: ['garde.js'], runAt: 'document_start', world: 'MAIN', allFrames: true, matchOriginAsFallback: true }),
    s({ id: 'relais', matches: ALL, js: ['relais.js'], runAt: 'document_start', allFrames: true, matchOriginAsFallback: true }),
    s({ id: 'chasseur', matches: ALL, js: ['chasseur.js'], runAt: 'document_start', allFrames: true, matchOriginAsFallback: true }),
    s({ id: 'cosmetique', matches: ALL, css: ['cosmetique.css'], runAt: 'document_start', allFrames: true }),
    s({ id: 'cookies', matches: ALL, js: ['cookies.js'], runAt: 'document_start', allFrames: true }),
  ];
};

async function apply() {
  const { off = [], appris = {} } = await chrome.storage.local.get(['off', 'appris']);
  const want = scriptsFor(off);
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
  // Régies apprises : partout, ou seulement sur les sites où elles ont été prises.
  const entries = Object.entries(appris);
  const everywhere = entries.filter(([, v]) => isGlobal(v)).map(([h]) => h);
  if (everywhere.length) rules.push({ id: 2, priority: 1, action: { type: 'block' }, condition: { requestDomains: everywhere, excludedResourceTypes: ['main_frame'] } });
  const bySite = new Map();
  for (const [h, v] of entries) {
    if (isGlobal(v)) continue;
    for (const s of v.s) { if (!bySite.has(s)) bySite.set(s, []); bySite.get(s).push(h); }
  }
  let id = 10;
  for (const [s, hosts] of bySite) {
    rules.push({ id: id++, priority: 1, action: { type: 'block' }, condition: { requestDomains: hosts, initiatorDomains: [s], excludedResourceTypes: ['main_frame'] } });
  }
  learnedEverywhere = new Set(everywhere);
  pontSoon();
  const cur = await chrome.declarativeNetRequest.getDynamicRules();
  if (JSON.stringify(cur.map(({ id, priority, action, condition }) => ({ id, priority, action, condition }))) !== JSON.stringify(rules)) {
    await chrome.declarativeNetRequest.updateDynamicRules({ removeRuleIds: cur.map((r) => r.id), addRules: rules });
  }
}

// Les changements passent l'un après l'autre.
let chain = Promise.resolve();
const run = (f) => (chain = chain.then(f).catch((e) => console.error('AstraBlocker', e)));
const offList = async () => (await chrome.storage.local.get('off')).off || [];
let learnedEverywhere = new Set();
run(apply);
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
    let changed = false;
    for (const h of hosts) {
      if (exclus.includes(h)) continue; // retirée à la main : plus jamais apprise
      const v = appris[h] || { s: [], f: 0, t: 0 };
      const was = JSON.stringify(v);
      if (!v.s.includes(site)) v.s = [...v.s, site].slice(-20);
      if (fort) v.f = 1;
      if (JSON.stringify(v) !== was || !appris[h]) changed = true;
      v.t = Date.now();
      appris[h] = v;
    }
    const keys = Object.keys(appris);
    if (keys.length > MAX_HOSTS) keys.sort((a, b) => appris[a].t - appris[b].t).slice(0, keys.length - MAX_HOSTS).forEach((k) => delete appris[k]);
    await chrome.storage.local.set({ appris });
    if (changed) applySoon();
  });
}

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
    if (nouveau && tabId >= 0) {
      const { murs = {} } = await chrome.storage.local.get('murs');
      chrome.tabs.sendMessage(tabId, { redirs: wallOf(site, redirs, murs) }, { frameId: 0 }).catch(() => {});
    }
  });
}

// ───────── Compteurs ─────────
const ZERO = () => ({ pub: 0, popup: 0 });
const perTab = new Map();
let total = ZERO();
const loaded = (async () => {
  const s = await chrome.storage.session.get('tabs');
  for (const [k, v] of Object.entries(s.tabs || {})) perTab.set(Number(k), v);
  total = (await chrome.storage.local.get('total')).total || ZERO();
})();

let flushTimer = 0;
const flush = () => {
  flushTimer = 0;
  chrome.storage.session.set({ tabs: Object.fromEntries(perTab) });
  chrome.storage.local.set({ total });
};

const badge = (tabId, c) => {
  const n = c.pub + c.popup;
  chrome.action.setBadgeText({ tabId, text: n ? (n > 999 ? '999+' : String(n)) : '' }).catch(() => {});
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
    if (i.rule.rulesetId === '_dynamic' && i.rule.ruleId === 1) return; // coupure par site
    if (i.rule.rulesetId === '_session') return; // onglet d'une pub du mur ouverte par l'utilisateur
    if (i.rule.rulesetId === 'liens') { bump(-1, 'lien'); return; } // lien nettoyé (compté au total seulement)
    bump(r.tabId, 'pub');
    if (r.tabId < 0 || !['sub_frame', 'image', 'object', 'media'].includes(r.type)) return;
    const frameId = r.type === 'sub_frame' ? r.parentFrameId : r.frameId;
    if (frameId >= 0) chrome.tabs.sendMessage(r.tabId, { masquer: r.url }, { frameId }).catch(() => {});
  });
}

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
  const { block, allow } = await adSets();
  for (let h = host; h;) {
    if (allow.has(h)) return false;
    if (block.has(h) || learnedEverywhere.has(h)) return true;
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
  if (!(await isAd(host)) && !DIRECT.test(path)) return;
  if (isOff(b.srcHost, await offList())) return;
  if (!born.has(tabId)) return;
  born.delete(tabId);
  chrome.tabs.remove(tabId).catch(() => {});
  bump(b.src, 'popup');
  if (b.via) learnRedir(siteOf(b.srcHost), b.via, b.src);
}

chrome.webNavigation.onCreatedNavigationTarget.addListener((d) => {
  born.set(d.tabId, { t: Date.now(), src: d.sourceTabId, mur: murTab(d.tabId, d.url) });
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

// ───────── Messages : relais de page et panneau ─────────
chrome.runtime.onMessage.addListener((m, sender, reply) => {
  if (!m || sender.id !== chrome.runtime.id) return;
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
    for (const k of ['relais', 'recup']) {
      const c = m.sante[k] || {};
      yt[k] = { ok: Math.min(Number(c.ok) || 0, 1e6), echec: Math.min(Number(c.echec) || 0, 1e6), coupe: !!c.coupe, raison: String(c.raison || '').slice(0, 80) };
    }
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
    chrome.storage.local.get(['redirs', 'murs']).then(({ redirs = {}, murs = {} }) => reply(site ? wallOf(site, redirs, murs) : null), () => reply(null));
    return true;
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
      const { off = [], appris = {}, caches = {}, redirs = {}, murs = {} } = await chrome.storage.local.get(['off', 'appris', 'caches', 'redirs', 'murs']);
      const site = siteOf(typeof m.site === 'string' ? m.site : '');
      const all = Object.values(appris);
      reply({
        ...(perTab.get(m.etat) || ZERO()), total, off: typeof m.site === 'string' && off.includes(m.site),
        appris: all.length, ici: all.filter((v) => isGlobal(v) || v.s.includes(site)).length, caches: (caches[site] || []).length,
        mur: site && redirsOf(site, redirs).length ? murOf(site, murs) : null, // null : pas de mur de pubs connu ici
      });
    })();
    return true;
  }
  // Mode « mur de pubs » changé dans le panneau : retenu pour ce site et donné tout de suite à la page.
  if (typeof m.murSite === 'string' && SITE_RX.test(m.murSite) && m.murSite.length < 254) {
    const site = siteOf(m.murSite), on = !!m.on;
    run(async () => {
      const { murs = {}, redirs = {} } = await chrome.storage.local.get(['murs', 'redirs']);
      murs[site] = on;
      await chrome.storage.local.set({ murs });
      if (typeof m.tab === 'number') chrome.tabs.sendMessage(m.tab, { redirs: wallOf(site, redirs, murs) }, { frameId: 0 }).catch(() => {});
      reply({ mur: on });
    });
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
      const { appris = {}, caches = {}, redirs = {} } = await chrome.storage.local.get(['appris', 'caches', 'redirs']);
      for (const [h, v] of Object.entries(appris)) {
        if (siteOf(h) === site) { delete appris[h]; continue; } // un domaine de ce site pris pour une régie ailleurs
        if (!v.s.includes(site)) continue;
        if (v.f || v.s.length <= 1) delete appris[h];
        else v.s = v.s.filter((s) => s !== site);
      }
      delete caches[site];
      delete redirs[site];
      await chrome.storage.local.set({ appris, caches, redirs });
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
    await chrome.storage.local.set({ total });
    chrome.runtime.reload();
  } catch (_) { /* fichier en cours d'écriture ou illisible : revu plus tard */ }
}
relire();
chrome.webNavigation.onCommitted.addListener((d) => { if (d.frameId === 0) relire(); });
