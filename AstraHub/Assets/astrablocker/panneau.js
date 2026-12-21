// AstraBlocker — panneau de l'icône : compteurs de l'onglet, coupure sur le site courant, mode « mur de pubs » (sites
// dont les pubs passent par leurs propres liens), « Bloquer un élément » et oubli de ce qui a été appris sur le site.
'use strict';
const $ = (id) => document.getElementById(id);
const fmt = (n) => Number(n || 0).toLocaleString('fr-FR');

(async () => {
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  let host = '';
  try { const u = new URL(tab.url); if (/^https?:$/.test(u.protocol)) host = u.hostname; } catch (_) { /* page interne */ }
  const site = host.replace(/^www\./, '');
  $('site').textContent = site || 'Page du navigateur';

  const show = (s) => {
    $('pub').textContent = fmt(s.pub);
    $('popup').textContent = fmt(s.popup);
    $('total').textContent = fmt((s.total.pub || 0) + (s.total.popup || 0));
    $('liens').textContent = fmt(s.total.lien);
    $('cookies').textContent = fmt(s.total.cookie);
    $('show').hidden = !(s.appris > 0);
    $('on').checked = !s.off;
    $('label').textContent = s.off ? 'Coupé sur ce site' : 'Actif sur ce site';
    $('appris').textContent = fmt(s.appris);
    $('ici').textContent = fmt(s.ici);
    $('forget').hidden = !site || !(s.ici > 0 || s.caches > 0);
    // Mode « mur de pubs » : seulement sur un site dont les liens de pub sont connus.
    const wall = typeof s.mur === 'boolean' && !s.off;
    $('murRow').hidden = !wall;
    $('murNote').hidden = !wall;
    // YouTube : couches mises à l'écart (voir page.js, « Santé des couches »).
    const yt = s.yt;
    $('yt').hidden = !yt;
    if (yt) {
      const noms = { relais: 'relais iPhone', recup: 'récupération des vidéos bloquées' };
      const off = Object.keys(noms).filter((k) => yt[k] && yt[k].coupe);
      $('yt').textContent = off.length
        ? `YouTube : protection réduite (${off.map((k) => `${noms[k]} mis à l'écart, ${yt[k].raison || 'échecs répétés'}`).join(' ; ')}). `
          + 'Les pubs qui passent sont coupées et sautées. Un nouvel onglet réessaie tout.'
        : 'YouTube : protection complète.';
      $('yt').classList.toggle('warn', off.length > 0);
    }
    $('mur').checked = !!s.mur;
    $('murLabel').textContent = s.mur ? 'Mur de pubs : ouvert au clic' : 'Mur de pubs : bloqué';
    $('murNote').textContent = s.mur
      ? 'Seul votre clic sur le bouton du site (« Continuer ») ouvre sa pub, pour de vrai. Tous les autres pop-ups restent bloqués.'
      : 'Les pubs du mur ne s\'ouvrent pas. Si le site vérifie qu\'elles s\'ouvrent, la vidéo reste bloquée.';
  };
  const state = (await chrome.runtime.sendMessage({ etat: tab.id, site }).catch(() => null)) || { pub: 0, popup: 0, total: { pub: 0, popup: 0 }, off: false, appris: 0, ici: 0, caches: 0 };
  show(state);

  // Liste des régies apprises : chacune peut être retirée (débloquée partout, plus jamais apprise).
  const fill = async () => {
    const list = (await chrome.runtime.sendMessage({ liste: site }).catch(() => null)) || [];
    const ul = $('list');
    ul.textContent = '';
    if (!list.length) {
      const li = document.createElement('li');
      li.className = 'empty';
      li.textContent = 'Aucune régie apprise.';
      ul.append(li);
      return;
    }
    for (const e of list) {
      const li = document.createElement('li');
      const h = document.createElement('span');
      h.className = 'h';
      h.textContent = e.h;
      h.title = e.h;
      const tag = document.createElement('span');
      tag.className = 'tag' + (e.ici ? ' here' : '');
      tag.textContent = e.partout ? 'partout' : e.ici ? 'ce site' : e.n > 1 ? `${e.n} sites` : '1 site';
      const x = document.createElement('button');
      x.className = 'x';
      x.textContent = '×';
      x.title = 'Retirer : débloquée partout, et plus jamais apprise';
      x.setAttribute('aria-label', 'Retirer ' + e.h);
      x.addEventListener('click', async () => {
        x.disabled = true;
        await chrome.runtime.sendMessage({ retirer: e.h }).catch(() => null);
        li.remove();
        $('note').textContent = `${e.h} retirée. Rechargez la page pour la voir sans blocage.`;
        const s = await chrome.runtime.sendMessage({ etat: tab.id, site }).catch(() => null);
        if (s) { show(s); $('show').hidden = false; }
      });
      li.append(h, tag, x);
      ul.append(li);
    }
  };
  $('show').addEventListener('click', async () => {
    const open = $('list').hidden;
    if (open) await fill();
    $('list').hidden = !open;
    $('show').textContent = open ? 'Masquer' : 'Voir la liste';
  });

  if (!site) {
    $('row').classList.add('disabled');
    $('on').disabled = true;
    $('pick').disabled = true;
    $('note').textContent = 'AstraBlocker n\'agit pas sur les pages internes du navigateur.';
    return;
  }
  $('pick').disabled = state.off;
  $('pick').addEventListener('click', async () => {
    try {
      await chrome.scripting.executeScript({ target: { tabId: tab.id }, files: ['picker.js'] });
      window.close();
    } catch (_) {
      $('note').textContent = 'Impossible sur cette page.';
    }
  });
  $('forget').addEventListener('click', async () => {
    $('forget').disabled = true;
    await chrome.runtime.sendMessage({ oublier: site }).catch(() => null);
    $('note').textContent = 'Oublié : la page se recharge.';
    chrome.tabs.reload(tab.id);
    const s = await chrome.runtime.sendMessage({ etat: tab.id, site }).catch(() => null);
    if (s) show(s);
  });
  $('mur').addEventListener('change', async () => {
    $('mur').disabled = true;
    const r = await chrome.runtime.sendMessage({ murSite: site, on: $('mur').checked, tab: tab.id }).catch(() => null);
    if (r) { state.mur = r.mur; show(state); }
    $('mur').disabled = false;
  });
  $('on').addEventListener('change', async () => {
    $('on').disabled = true;
    const r = await chrome.runtime.sendMessage({ basculer: site });
    show({ ...state, off: r.off });
    $('pick').disabled = r.off;
    $('note').textContent = r.off ? 'Coupé : la page se recharge sans blocage.' : 'Réactivé : la page se recharge.';
    chrome.tabs.reload(tab.id);
    $('on').disabled = false;
  });
})();
