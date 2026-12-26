// AstraBlocker — passages sponsorisés dans les vidéos YouTube (monde isolé de l'extension).
// Ces passages font partie de la vidéo : aucun bloqueur de pub ne peut les retirer. SponsorBlock est une base publique où des
// spectateurs notent leur début et leur fin ; ils sont sautés pendant la lecture, avec un bouton « Revenir ».
// Le service de fond pose la question avec un code partagé par beaucoup de vidéos, jamais avec celle qui est regardée.
(() => {
  'use strict';
  if (window.__astraSponsors) return;
  window.__astraSponsors = true;
  const NOMS = { sponsor: 'Sponsor passé', selfpromo: 'Autopromotion passée', interaction: 'Rappel « abonnez-vous » passé' };
  const COULEURS = { sponsor: '#00d400', selfpromo: '#ffff00', interaction: '#cc00ff' };
  const vidDe = () => {
    const u = new URL(location.href);
    const m = /^\/(?:embed|live)\/([\w-]{11})/.exec(u.pathname);
    const v = m ? m[1] : u.pathname === '/watch' ? u.searchParams.get('v') : '';
    return /^[\w-]{11}$/.test(v || '') ? v : '';
  };
  let vid = '', video = null, recus = [], passages = [], laisses = new Set(), minuterie = 0, geste = -1e9, mien = 0, dessine = '';
  for (const t of ['pointerdown', 'keydown']) window.addEventListener(t, () => { geste = performance.now(); }, true);

  const lecteur = () => document.querySelector('#movie_player');
  const enPub = (p) => !!p && (p.classList.contains('ad-showing') || p.classList.contains('ad-interrupting'));
  // Durée notée par SponsorBlock : si la vidéo a été remontée depuis, ses repères ne valent plus rien.
  const bons = () => {
    const d = video && video.duration;
    if (!Number.isFinite(d) || !(d > 0)) return [];
    const l = recus.filter((s) => s.a >= 0 && s.b > s.a + 0.5 && s.a < d && (!s.d || Math.abs(s.d - d) < 3))
      .map((s) => ({ ...s, b: Math.min(s.b, d) })).sort((x, y) => x.a - y.a);
    const r = [];
    for (const s of l) { // passages qui se touchent : un seul saut
      const p = r.at(-1);
      if (p && s.a <= p.b + 0.3) p.b = Math.max(p.b, s.b); else r.push(s);
    }
    return r;
  };
  const cle = (s) => s.a.toFixed(1);

  const regarder = () => {
    clearTimeout(minuterie);
    if (!video || !passages.length || video.paused || video.seeking || enPub(lecteur())) return;
    const t = video.currentTime;
    for (const s of passages) {
      if (laisses.has(cle(s)) || t >= s.b - 0.4) continue;
      if (t >= s.a - 0.05) { sauter(s, t); return; }
      const dans = (s.a - t) / (video.playbackRate || 1);
      if (dans < 1.2) minuterie = setTimeout(regarder, dans * 1000); // plus fin que les quatre signaux par seconde du lecteur
      return;
    }
  };
  const sauter = (s, t) => {
    mien = performance.now();
    laisses.add(cle(s)); // une fois par passage : y revenir ensuite est un choix
    video.currentTime = s.b >= video.duration - 0.5 ? Math.max(0, video.duration - 0.2) : s.b;
    avis(s, t);
    try { chrome.runtime.sendMessage({ sponsorPasse: Math.max(0, Math.round(s.b - t)) }).catch(() => {}); } catch (_) { /* extension rechargée */ }
  };
  // Aller soi-même dans un passage (clic sur la barre, flèches) : il est lu.
  const deplace = () => {
    if (!video || performance.now() - mien < 400 || performance.now() - geste > 1500) return;
    const t = video.currentTime;
    for (const s of passages) if (t > s.a + 0.3 && t < s.b) laisses.add(cle(s)); else if (t < s.a - 1) laisses.delete(cle(s));
  };

  // ───────── Avis et repères ─────────
  let boite = null;
  const avis = (s, t) => {
    if (boite) boite.fin();
    const p = lecteur();
    if (!p) return;
    const hote = document.createElement('div');
    hote.setAttribute('data-astra-sponsor', '');
    hote.style.cssText = 'all:initial!important;position:absolute!important;right:16px!important;bottom:76px!important;z-index:70!important';
    const r = hote.attachShadow({ mode: 'closed' });
    const style = document.createElement('style');
    style.textContent = 'div{display:flex;align-items:center;gap:10px;font:13px/1.3 "Segoe UI",system-ui,sans-serif;color:#f4f4f7;background:rgba(28,28,36,.92);border-radius:9px;padding:8px 10px 8px 13px}button{font:inherit;color:#f4f4f7;background:#6d5df6;border:0;border-radius:7px;padding:5px 11px;cursor:pointer}button:hover{background:#7f70ff}button:focus-visible{outline:2px solid #a89dff;outline-offset:2px}';
    const d = document.createElement('div'), n = document.createElement('span'), b = document.createElement('button');
    d.setAttribute('role', 'status');
    const sec = Math.max(1, Math.round(s.b - t));
    n.textContent = NOMS[s.c] + ' (' + (sec < 60 ? sec + ' s' : Math.floor(sec / 60) + ' min ' + String(sec % 60).padStart(2, '0')) + ')';
    b.type = 'button';
    b.textContent = 'Revenir';
    d.append(n, b);
    r.append(style, d);
    const fin = () => { clearTimeout(m); hote.remove(); boite = null; };
    // Rien ne remonte au lecteur : un clic ici ne met pas la vidéo en pause.
    for (const k of ['pointerdown', 'mousedown', 'pointerup', 'mouseup', 'click', 'dblclick', 'keydown', 'keyup']) hote.addEventListener(k, (e) => e.stopPropagation());
    b.addEventListener('click', () => { mien = performance.now(); if (video) video.currentTime = s.a; fin(); });
    const m = setTimeout(fin, 6000);
    boite = { fin };
    p.append(hote);
  };
  const reperes = () => {
    const barre = document.querySelector('#movie_player .ytp-progress-bar');
    if (!barre || !video) return;
    const veut = passages.map((s) => s.a + '-' + s.b).join() + '|' + Math.round(video.duration);
    let c = barre.querySelector('[data-astra-reperes]');
    if (c && dessine === veut) return;
    if (c) c.remove();
    dessine = veut;
    if (!passages.length) return;
    c = document.createElement('div');
    c.setAttribute('data-astra-reperes', '');
    c.style.cssText = 'position:absolute;left:0;right:0;bottom:0;height:100%;pointer-events:none;z-index:43';
    for (const s of passages) {
      const e = document.createElement('div');
      e.style.cssText = `position:absolute;height:100%;opacity:.75;background:${COULEURS[s.c]};left:${s.a / video.duration * 100}%;width:${(s.b - s.a) / video.duration * 100}%`;
      c.append(e);
    }
    barre.append(c);
  };
  const preparer = () => { passages = enPub(lecteur()) ? passages : bons(); reperes(); regarder(); };

  // ───────── Vidéo en cours ─────────
  const suivre = () => {
    const v = vidDe();
    const e = v ? document.querySelector('#movie_player video') : null;
    if (e !== video) {
      if (video) { video.removeEventListener('timeupdate', regarder); video.removeEventListener('seeking', deplace); video.removeEventListener('durationchange', preparer); video.removeEventListener('playing', preparer); }
      video = e;
      if (video) { video.addEventListener('timeupdate', regarder); video.addEventListener('seeking', deplace); video.addEventListener('durationchange', preparer); video.addEventListener('playing', preparer); }
    }
    if (v === vid) return;
    vid = v; recus = []; passages = []; laisses = new Set(); dessine = '';
    if (boite) boite.fin();
    document.querySelector('[data-astra-reperes]')?.remove();
    if (!v || document.hidden) { if (v) vid = ''; return; } // onglet caché : demandé quand il est regardé
    demander(v);
  };
  const demander = (v) => {
    let p;
    try { p = chrome.runtime.sendMessage({ sponsors: v }); } catch (_) { clearInterval(boucle); return; }
    p.then((l) => { if (v === vid && Array.isArray(l)) { recus = l; preparer(); } }, () => {});
  };
  const boucle = setInterval(suivre, 700);
  document.addEventListener('yt-navigate-finish', suivre);
  document.addEventListener('visibilitychange', suivre);
  suivre();
  chrome.storage.onChanged.addListener((c, zone) => { if (zone === 'local' && c.sponsors) { recus = []; passages = []; reperes(); if (vid) demander(vid); } });
})();
