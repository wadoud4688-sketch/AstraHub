// AstraBlocker — service de fond.
// - Inscrit les scripts de la page (YouTube, anti pop-up, relais, masquage) en excluant les sites où l'utilisateur
//   a coupé AstraBlocker, et autorise tout sur ces sites (règle réseau prioritaire).
// - Compte ce qui est bloqué, par onglet (pastille de l'icône) et au total.
// - Ferme les onglets et fenêtres ouverts par une page qui mènent à une régie publicitaire connue.
// Tout reste dans le navigateur : rien n'est envoyé nulle part.
'use strict';

const YT = ['*://*.youtube.com/*', '*://*.youtube-nocookie.com/*'];
const ALL = ['<all_urls>'];
const SITE_RX = /^(?=.*[a-z])[a-z0-9-]+(\.[a-z0-9-]+)*$/;

// ───────── Scripts de page et coupure par site ─────────
const scriptsFor = (off) => {
  const ex = off.map((d) => `*://*.${d}/*`);
  const s = (o) => (ex.length ? { ...o, excludeMatches: ex } : o);
  return [
    s({ id: 'yt-page', matches: YT, js: ['page.js'], runAt: 'document_start', world: 'MAIN', allFrames: true }),
    s({ id: 'yt-css', matches: YT, css: ['page.css'], runAt: 'document_start', allFrames: true }),
    s({ id: 'garde', matches: ALL, js: ['garde.js'], runAt: 'document_start', world: 'MAIN', allFrames: true, matchOriginAsFallback: true }),
    s({ id: 'relais', matches: ALL, js: ['relais.js'], runAt: 'document_start', allFrames: true, matchOriginAsFallback: true }),
    s({ id: 'cosmetique', matches: ALL, css: ['cosmetique.css'], runAt: 'document_start', allFrames: true }),
  ];
};

async function apply(off) {
  const want = scriptsFor(off);
  const sig = chrome.runtime.getManifest().version + JSON.stringify(want);
  const { sig: old = '' } = await chrome.storage.local.get('sig');
  const have = await chrome.scripting.getRegisteredContentScripts();
  if (sig !== old || have.length !== want.length) {
    if (have.length) await chrome.scripting.unregisterContentScripts({ ids: have.map((x) => x.id) });
    await chrome.scripting.registerContentScripts(want);
    await chrome.storage.local.set({ sig });
  }
  const rules = off.length
    ? [{ id: 1, priority: 100, action: { type: 'allowAllRequests' }, condition: { requestDomains: off, resourceTypes: ['main_frame', 'sub_frame'] } }]
    : [];
  const cur = await chrome.declarativeNetRequest.getDynamicRules();
  if (JSON.stringify(cur.map(({ id, priority, action, condition }) => ({ id, priority, action, condition }))) !== JSON.stringify(rules)) {
    await chrome.declarativeNetRequest.updateDynamicRules({ removeRuleIds: cur.map((r) => r.id), addRules: rules });
  }
}

// Les changements passent l'un après l'autre.
let chain = Promise.resolve();
const run = (f) => (chain = chain.then(f).catch((e) => console.error('AstraBlocker', e)));
const offList = async () => (await chrome.storage.local.get('off')).off || [];
run(async () => apply(await offList()));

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
    c[kind] += n;
    perTab.set(tabId, c);
    badge(tabId, c);
  }
  total[kind] += n;
  if (!flushTimer) flushTimer = setTimeout(flush, 1000);
}

chrome.webNavigation.onCommitted.addListener(async (d) => {
  if (d.frameId !== 0) return;
  await loaded;
  perTab.set(d.tabId, ZERO());
  badge(d.tabId, ZERO());
  if (!flushTimer) flushTimer = setTimeout(flush, 1000);
});
chrome.tabs.onRemoved.addListener((tabId) => { perTab.delete(tabId); born.delete(tabId); });

// Requêtes bloquées par les règles réseau ; le cadre ou l'image bloqués sont repliés dans la page.
if (chrome.declarativeNetRequest.onRuleMatchedDebug) {
  chrome.declarativeNetRequest.onRuleMatchedDebug.addListener((i) => {
    if (i.rule.rulesetId === '_dynamic') return; // coupure par site
    const r = i.request;
    bump(r.tabId, 'pub');
    if (r.tabId < 0 || !['sub_frame', 'image', 'object', 'media'].includes(r.type)) return;
    const frameId = r.type === 'sub_frame' ? r.parentFrameId : r.frameId;
    if (frameId >= 0) chrome.tabs.sendMessage(r.tabId, { masquer: r.url }, { frameId }).catch(() => {});
  });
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
  const { block, allow } = await adSets();
  for (let h = host; h;) {
    if (allow.has(h)) return false;
    if (block.has(h)) return true;
    const i = h.indexOf('.');
    if (i < 0) break;
    h = h.slice(i + 1);
  }
  return false;
}

const born = new Map(); // onglet ouvert par une page -> { t, src }
const hostOf = (u) => { try { return new URL(u).hostname; } catch (_) { return ''; } };
const isOff = (host, off) => off.some((d) => host === d || host.endsWith('.' + d));

async function verify(tabId, url) {
  const b = born.get(tabId);
  if (!b) return;
  if (Date.now() - b.t > 10000) { born.delete(tabId); return; }
  const host = hostOf(url);
  if (!host || !(await isAd(host))) return;
  if (b.srcHost === undefined) {
    try { b.srcHost = hostOf((await chrome.tabs.get(b.src)).url || ''); } catch (_) { b.srcHost = ''; }
  }
  if (isOff(b.srcHost, await offList())) return;
  if (!born.has(tabId)) return;
  born.delete(tabId);
  chrome.tabs.remove(tabId).catch(() => {});
  bump(b.src, 'popup');
}

chrome.webNavigation.onCreatedNavigationTarget.addListener((d) => {
  born.set(d.tabId, { t: Date.now(), src: d.sourceTabId });
  verify(d.tabId, d.url);
});
chrome.webNavigation.onBeforeNavigate.addListener((d) => { if (d.frameId === 0 && born.has(d.tabId)) verify(d.tabId, d.url); });
chrome.webNavigation.onCommitted.addListener((d) => { if (d.frameId === 0 && born.has(d.tabId)) verify(d.tabId, d.url); });

// ───────── Messages : relais de page et panneau ─────────
chrome.runtime.onMessage.addListener((m, sender, reply) => {
  if (!m || sender.id !== chrome.runtime.id) return;
  if (m.compte && sender.tab) {
    for (const k of ['pub', 'popup']) {
      const n = Math.min(Number(m.compte[k]) || 0, 50);
      if (n > 0) bump(sender.tab.id, k, n);
    }
    return;
  }
  if (!(sender.url || '').startsWith(chrome.runtime.getURL('panneau.html'))) return; // la suite vient du panneau uniquement
  if (typeof m.etat === 'number') {
    (async () => {
      await loaded;
      const off = await offList();
      reply({ ...(perTab.get(m.etat) || ZERO()), total, off: typeof m.site === 'string' && off.includes(m.site) });
    })();
    return true;
  }
  if (typeof m.basculer === 'string' && SITE_RX.test(m.basculer) && m.basculer.length < 254) {
    run(async () => {
      const off = await offList();
      const was = off.includes(m.basculer);
      const next = was ? off.filter((d) => d !== m.basculer) : [...off, m.basculer].sort();
      await chrome.storage.local.set({ off: next });
      await apply(next);
      reply({ off: !was });
    });
    return true;
  }
});
