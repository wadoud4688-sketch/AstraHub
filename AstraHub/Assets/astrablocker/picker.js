// AstraBlocker — « Bloquer un élément » (lancé depuis l'icône, page principale).
// 1. On survole la pub, la molette agrandit ou réduit la sélection, un clic la choisit. Échap annule.
// 2. Une fenêtre demande quoi en faire : la masquer une fois, toujours sur ce site, avec celles qui lui ressemblent (montrées avant),
//    ou bloquer aussi le serveur qui l'envoie. Rien n'est retenu, et aucun serveur n'est bloqué, sans ce choix.
// Un calque transparent capte la souris pendant le choix : cliquer sur une pub (souvent un cadre) ne l'ouvre jamais.
(() => {
  'use strict';
  if (window.__astraPicker) return;
  window.__astraPicker = true;

  const host = document.createElement('div');
  host.style.cssText = 'all:initial;position:fixed;inset:0;z-index:2147483647;pointer-events:none';
  const root = host.attachShadow({ mode: 'closed' });
  root.innerHTML = `<style>
    *{box-sizing:border-box}
    .box{position:fixed;border:2px solid #6d5df6;background:rgba(109,93,246,.18);border-radius:4px;pointer-events:none}
    .box.autre{border-style:dashed}
    .bar,.choix{position:fixed;left:50%;transform:translateX(-50%);pointer-events:auto;background:#15141c;color:#ecebf3;
      font:13px/1.45 "Segoe UI",system-ui,sans-serif;border-radius:10px;box-shadow:0 6px 24px rgba(0,0,0,.35)}
    .bar{top:12px;display:flex;gap:12px;align-items:center;padding:9px 14px}
    .choix{bottom:16px;padding:14px;width:min(380px,calc(100vw - 24px));max-height:calc(100vh - 32px);overflow:auto}
    .choix p{margin:0 0 10px}
    .choix .note{color:#b5b2c6;font-size:12px}
    b{color:#a89cff}
    button{all:unset;box-sizing:border-box;cursor:pointer;background:#2b2938;padding:6px 10px;border-radius:7px}
    button:hover{background:#3a3848}
    button:focus-visible,input:focus-visible{outline:2px solid #a89cff;outline-offset:2px}
    .choix button{display:block;width:100%;margin:0 0 6px;text-align:left}
    .choix button.fort{background:#5a4be0}
    .choix button.fort:hover{background:#6d5df6}
    label{display:flex;gap:8px;align-items:flex-start;margin:4px 0 10px;cursor:pointer}
    input{margin:3px 0 0;accent-color:#6d5df6}
    [hidden]{display:none!important}
    .cap{position:fixed;inset:0;pointer-events:auto;cursor:crosshair;background:transparent}
  </style>
  <div class="cap"></div>
  <div class="cadres"></div>
  <div class="bar"><span><b>AstraBlocker</b> · Cliquez sur la pub à bloquer · molette : agrandir · Échap : annuler</span><button data-act="fin">Annuler</button></div>
  <div class="choix" role="dialog" aria-label="Que faire de cet élément ?" hidden>
    <p><b>AstraBlocker</b> · Que faire de cet élément ?</p>
    <button data-act="site" class="fort">Masquer toujours sur ce site</button>
    <button data-act="fois">Masquer une fois (jusqu'au prochain chargement)</button>
    <button data-act="semblables" hidden></button>
    <p class="note" data-note hidden></p>
    <label hidden><input type="checkbox"><span></span></label>
    <button data-act="autre">Choisir un autre élément</button>
    <button data-act="fin">Annuler</button>
  </div>
  <div class="choix" data-fini role="status" hidden><p></p><button data-act="annuler" class="fort">Annuler ce masquage</button><button data-act="fin">Fermer</button></div>`;
  document.documentElement.appendChild(host);
  const [cap, cadres, bar, choix, fini] = ['.cap', '.cadres', '.bar', '.choix', '[data-fini]'].map((s) => root.querySelector(s));

  let base = null, depth = 0, target = null, etape = 'viser', proches = null, serveurs = [], defaire = null, minuterie = 0;
  const encadrer = (els) => {
    cadres.textContent = '';
    for (const [i, el] of els.entries()) {
      const r = el.getBoundingClientRect(), d = document.createElement('div');
      d.className = i ? 'box autre' : 'box';
      Object.assign(d.style, { left: r.left + 'px', top: r.top + 'px', width: r.width + 'px', height: r.height + 'px' });
      cadres.append(d);
    }
  };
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
    encadrer(el ? [el] : []);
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

  // Serveurs de l'élément (cadres, scripts, images) : proposés, jamais bloqués d'office. Ni le site lui-même, ni ce qui sert sa mise en
  // page (feuilles de style d'origine, polices : son CDN maison).
  const { domaineOf, estSuffixe } = globalThis.astraSites;
  const hostOf = (u) => { try { const x = new URL(u, location.href); return /^https?:$/.test(x.protocol) ? x.hostname : ''; } catch (_) { return ''; } };
  const own = new Set([domaineOf(location.hostname)]);
  for (const l of document.querySelectorAll('link[rel~="stylesheet"][href]:not([data-astra-by])')) own.add(domaineOf(hostOf(l.href)));
  for (const e of performance.getEntriesByType('resource')) if (e.initiatorType === 'css' && /\.(woff2?|ttf|otf|eot)(\?|#|$)/i.test(e.name)) own.add(domaineOf(hostOf(e.name)));
  const hostsIn = (el) => {
    const out = new Set();
    const add = (h) => { if (h && !own.has(domaineOf(h)) && !estSuffixe(h)) out.add(h); };
    for (const f of [el, ...el.querySelectorAll('iframe,script[src],embed,object')]) if (f.src || f.data) add(hostOf(f.src || f.data));
    const by = el.closest('[data-astra-by]') || el.querySelector('[data-astra-by]');
    if (by) add(by.getAttribute('data-astra-by'));
    return [...out].slice(0, 5);
  };

  // Éléments semblables : même nom, même forme. Jamais une partie de la page (menu, contenu principal), ni un nom qui sert à autre chose.
  const PAGE = 'html,body,main,[role="main"],nav,header';
  const visible = (e) => { const r = e.getBoundingClientRect(); return r.width > 8 && r.height > 8; };
  const semblables = (el) => {
    const nom = (e) => { const c = [...e.classList].filter(stable); return c.length ? e.tagName.toLowerCase() + c.slice(0, 3).map((x) => '.' + CSS.escape(x)).join('') : ''; };
    const r = el.getBoundingClientRect(), essais = [], moi = nom(el);
    if (moi) essais.push(moi);
    const h = /^(IFRAME|IMG)$/.test(el.tagName) ? hostOf(el.src) : '';
    if (h && !own.has(domaineOf(h))) essais.push(`${el.tagName.toLowerCase()}[src*="//${h}/"]`);
    for (let p = el.parentElement, i = 0; p && p !== document.body && i < 3; p = p.parentElement, i++) { const n = nom(p); if (n) essais.push(i ? `${n} ${moi || el.tagName.toLowerCase()}` : `${n} > ${moi || el.tagName.toLowerCase()}`); }
    for (const s of essais) {
      let l;
      try { l = [...document.querySelectorAll(s)].filter(visible); } catch (_) { continue; }
      if (l.length < 2 || l.length > 80 || !l.includes(el) || l.some((e) => e.matches(PAGE) || e.querySelector('main,[role="main"]'))) continue;
      const pareils = l.filter((e) => Math.abs(e.getBoundingClientRect().width - r.width) <= Math.max(60, r.width * 0.4)).length;
      if (pareils >= l.length * 0.8) return { selector: s, l };
    }
    return null;
  };

  const dire = (m) => { try { return chrome.runtime.sendMessage(m).catch(() => null); } catch (_) { return Promise.resolve(null); } };
  const demander = () => {
    etape = 'choisir';
    cap.style.cursor = 'default';
    bar.hidden = true;
    choix.hidden = false;
    proches = semblables(target);
    serveurs = hostsIn(target);
    const b = choix.querySelector('[data-act="semblables"]'), note = choix.querySelector('[data-note]'), label = choix.querySelector('label');
    b.hidden = !proches;
    if (proches) b.textContent = `Masquer aussi les éléments semblables (${proches.l.length} dans cette page)`;
    const a = target.getBoundingClientRect();
    const part = Math.max(0, Math.min(a.right, innerWidth) - Math.max(a.left, 0)) * Math.max(0, Math.min(a.bottom, innerHeight) - Math.max(a.top, 0)) / (innerWidth * innerHeight);
    note.hidden = !(part >= 0.5 || target.matches(PAGE) || target.querySelector('main,[role="main"]'));
    note.textContent = 'Attention : cette sélection couvre une grande partie de la page. Une plus petite éviterait de masquer autre chose.';
    label.hidden = !serveurs.length;
    label.querySelector('input').checked = false;
    label.querySelector('span').textContent = `Bloquer aussi sa source sur ce site : ${serveurs.join(', ')}. À laisser décoché si ce serveur envoie aussi de vraies images.`;
    choix.querySelector('[data-act="site"]').focus({ preventScroll: true });
    encadrer([target]);
  };
  const viser = () => { etape = 'viser'; cap.style.cursor = ''; bar.hidden = false; choix.hidden = true; proches = null; base = target = null; encadrer([]); };
  const masquer = async (quoi) => {
    const plusieurs = quoi === 'semblables' && proches, els = plusieurs ? proches.l : [target];
    const hosts = quoi !== 'fois' && serveurs.length && choix.querySelector('input').checked ? serveurs : [];
    // « Une fois » : dans la page seulement. Sinon, AstraBlocker retient la règle, et c'est lui qui la pose et la retire.
    const avant = els.map((e) => [e, e.style.getPropertyValue('display'), e.style.getPropertyPriority('display')]);
    if (quoi === 'fois') for (const [e] of avant) e.style.setProperty('display', 'none', 'important');
    const r = quoi === 'fois' || await dire({ cacher: { selector: plusieurs ? proches.selector : selectorOf(target), hosts } });
    if (r) document.dispatchEvent(new CustomEvent('astrablocker', { detail: 'masque' }));
    defaire = quoi === 'fois' ? () => { for (const [e, v, p] of avant) if (v) e.style.setProperty('display', v, p); else e.style.removeProperty('display'); } : () => dire({ annulerRegle: 1 });
    choix.hidden = true;
    encadrer([]);
    cap.remove();
    etape = 'fini';
    fini.hidden = false;
    fini.querySelector('p').textContent = !r ? 'Impossible de retenir ce choix. Rechargez la page, puis réessayez.'
      : (els.length > 1 ? `${els.length} éléments masqués` : 'Élément masqué') + (quoi === 'fois' ? ', jusqu\'au prochain chargement.'
        : ` sur ${location.hostname.replace(/^www\./, '')}.${hosts.length ? ` Source bloquée ici : ${hosts.join(', ')}.` : ''} À retrouver dans « Mes règles ».`);
    fini.querySelector('[data-act="annuler"]').hidden = !r;
    minuterie = setTimeout(end, 12000);
  };

  // Vu de la page, tout ce qui est dans la fenêtre a pour cible « host » : la position dit quel bouton est dessous.
  const sous = (e) => (e.target === host ? root.elementFromPoint(e.clientX, e.clientY) : null);
  const dedans = (e) => { const x = sous(e); return !!x && x !== cap; };
  const stop = (e) => { if (!dedans(e) && etape !== 'fini') { e.preventDefault(); e.stopImmediatePropagation(); } else if (dedans(e)) e.stopImmediatePropagation(); };
  const move = (e) => { if (etape !== 'viser' || dedans(e)) return; base = at(e.clientX, e.clientY); depth = 0; lift(); };
  const wheel = (e) => {
    if (etape === 'fini' || dedans(e)) return;
    e.preventDefault();
    if (etape !== 'viser' || !base) return;
    depth = Math.max(0, depth + (e.deltaY < 0 ? 1 : -1));
    lift();
  };
  const agir = async (act) => {
    if (act === 'fin') end(); else if (act === 'autre') viser(); else if (act === 'annuler') { await defaire(); end(); } else if (act && etape === 'choisir') masquer(act);
  };
  const click = (e) => {
    if (e.target === host && e.detail === 0) return; // clavier : traité dans la fenêtre, où le bouton est connu
    const x = sous(e);
    if (!x || x === cap) { if (etape !== 'fini') stop(e); if (etape === 'viser' && target && e.isTrusted) demander(); return; }
    e.stopImmediatePropagation();
    const b = x.closest('[data-act]');
    if (b && e.isTrusted) agir(b.dataset.act); // la page ne choisit pas à la place de l'utilisateur
  };
  root.addEventListener('click', (e) => {
    if (e.detail !== 0) return;
    e.stopPropagation();
    const b = e.target.closest('[data-act]');
    if (b && e.isTrusted) agir(b.dataset.act);
  });
  // Aperçu : les éléments semblables sont entourés quand la souris ou le clavier est sur ce bouton.
  const apercu = (e) => { if (etape === 'choisir') encadrer(proches && e.target.dataset && e.target.dataset.act === 'semblables' ? [target, ...proches.l.filter((x) => x !== target)] : [target]); };
  choix.addEventListener('pointerover', apercu);
  choix.addEventListener('focusin', apercu);
  const key = (e) => { if (e.key === 'Escape') { e.preventDefault(); e.stopImmediatePropagation(); if (etape === 'choisir') viser(); else end(); } };
  const defiler = () => { if (etape === 'choisir') encadrer([target]); else if (etape === 'viser') lift(); };
  const TYPES = ['pointerdown', 'mousedown', 'pointerup', 'mouseup', 'auxclick', 'contextmenu'];
  function end() {
    clearTimeout(minuterie);
    window.removeEventListener('mousemove', move, true);
    window.removeEventListener('wheel', wheel, { capture: true });
    window.removeEventListener('click', click, true);
    window.removeEventListener('keydown', key, true);
    window.removeEventListener('scroll', defiler, true);
    for (const t of TYPES) window.removeEventListener(t, stop, true);
    host.remove();
    window.__astraPicker = false;
  }
  window.addEventListener('mousemove', move, true);
  window.addEventListener('wheel', wheel, { capture: true, passive: false });
  window.addEventListener('click', click, true);
  window.addEventListener('keydown', key, true);
  window.addEventListener('scroll', defiler, true);
  for (const t of TYPES) window.addEventListener(t, stop, true);
})();
