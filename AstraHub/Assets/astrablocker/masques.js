// AstraBlocker — emplacements de pub vides (monde isolé de l'extension, chaque cadre).
// Donne au service de fond les noms de classes et d'identifiants présents dans la page ; il répond en masquant ceux que les
// listes publiques connaissent comme des emplacements de pub. Rien ne sort du navigateur.
(() => {
  'use strict';
  if (window.__astraMasques || /(^|\.)youtube(-nocookie)?\.com$/.test(location.hostname)) return;
  window.__astraMasques = true;
  const vus = new Set();
  let lot = [], minuterie = 0, fini = false;
  const envoyer = () => {
    minuterie = 0;
    const l = lot;
    lot = [];
    for (let i = 0; i < l.length; i += 4000) {
      try { chrome.runtime.sendMessage({ jetons: l.slice(i, i + 4000) }).catch(() => {}); } catch (_) { fini = true; mo.disconnect(); }
    }
  };
  const un = (s) => { if (s.length < 80 && !vus.has(s)) { vus.add(s); lot.push(s); } };
  const lire = (e) => {
    if (e.id && typeof e.id === 'string') un('#' + e.id);
    for (const c of e.classList || []) un('.' + c);
  };
  const plusTard = () => {
    if (lot.length && !minuterie && !fini) minuterie = setTimeout(envoyer, 120);
    if (vus.size > 30000) { fini = true; mo.disconnect(); }
  };
  const mo = new MutationObserver((recs) => {
    for (const r of recs) {
      if (r.type === 'attributes') { lire(r.target); continue; }
      for (const n of r.addedNodes) if (n.nodeType === 1) { lire(n); if (n.firstElementChild) for (const e of n.getElementsByTagName('*')) lire(e); }
    }
    plusTard();
  });
  for (const e of document.getElementsByTagName('*')) lire(e);
  plusTard();
  mo.observe(document, { childList: true, subtree: true, attributes: true, attributeFilter: ['class', 'id'] });
})();
