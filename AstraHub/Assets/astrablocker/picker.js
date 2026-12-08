// AstraBlocker — « Bloquer un élément » (lancé depuis l'icône, page principale).
// On survole la pub, la molette agrandit ou réduit la sélection, un clic la bloque pour de bon sur ce site.
// Les régies qu'elle contient (cadres, scripts) sont apprises pour ce site. Échap annule.
// Un calque transparent capte la souris pendant le choix : cliquer sur une pub (souvent un cadre) ne l'ouvre jamais.
(() => {
  'use strict';
  if (window.__astraPicker) return;
  window.__astraPicker = true;

  const host = document.createElement('div');
  host.style.cssText = 'all:initial;position:fixed;inset:0;z-index:2147483647;pointer-events:none';
  const root = host.attachShadow({ mode: 'closed' });
  root.innerHTML = `<style>
    .box{position:fixed;border:2px solid #6d5df6;background:rgba(109,93,246,.18);border-radius:4px;pointer-events:none;transition:all .06s}
    .bar{position:fixed;top:12px;left:50%;transform:translateX(-50%);display:flex;gap:12px;align-items:center;pointer-events:auto;
      background:#15141c;color:#ecebf3;font:13px "Segoe UI",system-ui,sans-serif;padding:9px 14px;border-radius:10px;box-shadow:0 6px 24px rgba(0,0,0,.35)}
    .bar b{color:#a89cff}
    button{all:unset;cursor:pointer;background:#2b2938;padding:5px 10px;border-radius:7px}
    button:hover{background:#3a3848}
    .cap{position:fixed;inset:0;pointer-events:auto;cursor:crosshair;background:transparent}
  </style>
  <div class="cap"></div>
  <div class="box" hidden></div>
  <div class="bar"><span><b>AstraBlocker</b> · Cliquez sur la pub à bloquer · molette : agrandir · Échap : annuler</span><button>Annuler</button></div>`;
  document.documentElement.appendChild(host);
  const box = root.querySelector('.box');
  const bar = root.querySelector('.bar');

  let base = null, depth = 0, target = null;
  const at = (x, y) => {
    host.style.display = 'none';
    const el = document.elementFromPoint(x, y);
    host.style.display = '';
    return el && el !== document.documentElement && el !== document.body ? el : null;
  };
  const lift = () => {
    let el = base;
    for (let i = 0; i < depth && el && el.parentElement && el.parentElement !== document.body; i++) el = el.parentElement;
    target = el;
    if (!el) { box.hidden = true; return; }
    const r = el.getBoundingClientRect();
    Object.assign(box.style, { left: r.left + 'px', top: r.top + 'px', width: r.width + 'px', height: r.height + 'px' });
    box.hidden = false;
  };

  // Sélecteur stable : identifiants et classes lisibles (pas les noms aléatoires), position parmi les frères.
  const stable = (s) => s && !/\d{3,}|[a-f0-9]{8,}|[A-Z0-9]{6,}/.test(s) && s.length < 40;
  const part = (e) => {
    let s = e.tagName.toLowerCase();
    if (stable(e.id)) return s + '#' + CSS.escape(e.id);
    const cls = [...e.classList].filter(stable).slice(0, 2);
    s += cls.map((c) => '.' + CSS.escape(c)).join('');
    const p = e.parentElement;
    if (p) {
      const same = [...p.children].filter((c) => c.tagName === e.tagName);
      if (same.length > 1) s += `:nth-of-type(${same.indexOf(e) + 1})`;
    }
    return s;
  };
  const selectorOf = (el) => {
    const parts = [];
    for (let e = el; e && e !== document.body && e !== document.documentElement; e = e.parentElement) {
      const p = part(e);
      parts.unshift(p);
      if (p.includes('#')) break;
      const sel = parts.join(' > ');
      try { if (parts.length >= 3 && document.querySelectorAll(sel).length === 1) return sel; } catch (_) { /* rien */ }
    }
    if (!parts[0].includes('#')) parts.unshift('body');
    return parts.join(' > ');
  };
  // Domaines à apprendre : ceux des cadres et scripts de l'élément, jamais le site lui-même ni ce qui sert sa mise en
  // page (feuilles de style d'origine, polices : son CDN maison).
  const siteOf = (h) => {
    const p = String(h || '').toLowerCase().split('.');
    if (p.length <= 2) return p.join('.');
    return p.slice(p[p.length - 2].length <= 3 && p[p.length - 1].length <= 2 ? -3 : -2).join('.');
  };
  const hostOf = (u) => { try { const x = new URL(u, location.href); return /^https?:$/.test(x.protocol) ? x.hostname : ''; } catch (_) { return ''; } };
  const own = new Set([siteOf(location.hostname)]);
  for (const l of document.querySelectorAll('link[rel~="stylesheet"][href]:not([data-astra-by])')) own.add(siteOf(hostOf(l.href)));
  for (const e of performance.getEntriesByType('resource')) if (e.initiatorType === 'css' && /\.(woff2?|ttf|otf|eot)(\?|#|$)/i.test(e.name)) own.add(siteOf(hostOf(e.name)));
  const hostsIn = (el) => {
    const out = new Set();
    const add = (h) => { if (h && !own.has(siteOf(h))) out.add(h); };
    for (const f of [el, ...el.querySelectorAll('iframe,script[src],embed,object')]) if (f.src || f.data) add(hostOf(f.src || f.data));
    const by = el.closest('[data-astra-by]') || el.querySelector('[data-astra-by]');
    if (by) add(by.getAttribute('data-astra-by'));
    return [...out];
  };

  const stop = (e) => { if (!bar.contains(e.composedPath()[0])) { e.preventDefault(); e.stopImmediatePropagation(); } };
  const move = (e) => { base = at(e.clientX, e.clientY); depth = 0; lift(); };
  const wheel = (e) => {
    if (!base) return;
    e.preventDefault();
    depth = Math.max(0, depth + (e.deltaY < 0 ? 1 : -1));
    lift();
  };
  const click = (e) => {
    if (e.composedPath().includes(bar)) return;
    stop(e);
    if (!target) return;
    const el = target;
    const selector = selectorOf(el);
    const hosts = hostsIn(el);
    el.style.setProperty('display', 'none', 'important');
    try { chrome.runtime.sendMessage({ cacher: { selector, hosts } }).catch(() => {}); } catch (_) { /* rien */ }
    document.dispatchEvent(new CustomEvent('astrablocker', { detail: 'pub' }));
    end();
  };
  const key = (e) => { if (e.key === 'Escape') { e.preventDefault(); end(); } };
  const end = () => {
    window.removeEventListener('mousemove', move, true);
    window.removeEventListener('wheel', wheel, { capture: true });
    window.removeEventListener('click', click, true);
    window.removeEventListener('keydown', key, true);
    for (const t of ['pointerdown', 'mousedown', 'mouseup', 'auxclick']) window.removeEventListener(t, stop, true);
    host.remove();
    window.__astraPicker = false;
  };
  root.querySelector('button').addEventListener('click', end);
  window.addEventListener('mousemove', move, true);
  window.addEventListener('wheel', wheel, { capture: true, passive: false });
  window.addEventListener('click', click, true);
  window.addEventListener('keydown', key, true);
  for (const t of ['pointerdown', 'mousedown', 'mouseup', 'auxclick']) window.addEventListener(t, stop, true);
})();
