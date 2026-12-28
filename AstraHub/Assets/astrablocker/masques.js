// AstraBlocker — emplacements de pub vides (monde isolé de l'extension, chaque cadre).
// Donne au service de fond les noms de classes et d'identifiants, et les serveurs des liens, présents dans la page ; il masque ce que les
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
      try { chrome.runtime.sendMessage({ jetons: l.slice(i, i + 4000) }).then(compter, () => {}); } catch (_) { fini = true; mo.disconnect(); moNoms.disconnect(); }
    }
  };
  // Emplacements réellement masqués dans cette page, comptés quand elle est au repos. Un bloc dans un autre ne compte pas.
  const poses = new Set(), comptes = new WeakSet();
  let calcul = 0;
  const compter = (sels) => {
    if (!Array.isArray(sels) || !sels.length) return;
    for (const s of sels) poses.add(s);
    if (!calcul) calcul = setTimeout(() => (window.requestIdleCallback || setTimeout)(() => {
      calcul = 0;
      const l = [...poses];
      poses.clear();
      let trouves = [], n = 0;
      try { trouves = document.querySelectorAll(l.join(',')); } catch (_) { for (const s of l) try { trouves.push(...document.querySelectorAll(s)); } catch (_) { /* sélecteur que ce navigateur ne connaît pas */ } }
      for (const e of trouves) { if (comptes.has(e)) continue; comptes.add(e); if (!(e.parentElement && e.parentElement.closest(l.length < 50 ? l.join(',') : '[data-astra-cache]'))) n++; }
      if (n) try { chrome.runtime.sendMessage({ compte: { masque: Math.min(n, 50) } }).catch(() => {}); } catch (_) { /* extension rechargée */ }
    }, { timeout: 4000 }), 1500);
  };
  const un = (s) => { if (s.length < 80 && !vus.has(s)) { vus.add(s); lot.push(s); } };
  // Des centaines d'éléments portent la même suite de classes : elle n'est découpée qu'une fois.
  const suites = new Set();
  const lire = (e) => {
    const id = e.getAttribute('id'), c = e.getAttribute('class');
    if (id) un('#' + id);
    if (e.localName === 'a') { // serveur du lien : « //regie.example »
      const h = e.getAttribute('href');
      if (h && (h.startsWith('http') || h.startsWith('//'))) { const m = /^(?:https?:)?(\/\/[a-z0-9.-]+)/i.exec(h.slice(0, 120)); if (m) un(m[1].toLowerCase()); }
    }
    if (!c || suites.has(c)) return;
    if (suites.size < 20000) suites.add(c);
    for (const x of c.split(/[\t\n\f\r ]+/)) if (x) un('.' + x);
  };
  const plusTard = () => {
    if (lot.length && !minuterie && !fini) minuterie = setTimeout(envoyer, 120);
    if (vus.size > 30000) { fini = true; mo.disconnect(); moNoms.disconnect(); }
  };
  // Page en cours de lecture : l'avis de chaque élément n'est pas ouvert (cela coûtait plus que sa lecture). La suite est lue d'un trait
  // depuis le dernier élément vu, ou depuis le début si quelque chose a été glissé au milieu.
  const tous = document.getElementsByTagName('*');
  let vusJusque = 0, dernier = null;
  const suite = () => {
    const n = tous.length;
    for (let i = vusJusque && tous[vusJusque - 1] === dernier ? vusJusque : 0; i < n; i++) lire(tous[i]);
    vusJusque = n;
    dernier = n ? tous[n - 1] : null;
  };
  let suivi = document.readyState === 'loading';
  const mo = new MutationObserver((recs) => {
    if (suivi) {
      suite();
      if (document.readyState === 'loading') { plusTard(); return; }
      suivi = false;
    }
    // Un bloc et chacun de ses morceaux peuvent être annoncés séparément : lus avec le bloc, ils ne le sont pas deux fois.
    const lus = new Set();
    for (const r of recs) for (const n of r.addedNodes) {
      if (n.nodeType !== 1 || lus.has(n)) continue;
      lire(n);
      if (n.firstElementChild) for (const e of n.getElementsByTagName('*')) { lus.add(e); lire(e); }
    }
    plusTard();
  });
  const moNoms = new MutationObserver((recs) => { for (const r of recs) lire(r.target); plusTard(); });
  suite();
  plusTard();
  mo.observe(document, { childList: true, subtree: true });
  moNoms.observe(document, { subtree: true, attributes: true, attributeFilter: ['class', 'id'] });
  if (suivi) document.addEventListener('DOMContentLoaded', () => { suite(); suivi = false; plusTard(); }, { once: true });
})();
