// AstraBlocker — panneau de l'icône : compteurs de l'onglet, coupure sur le site courant,
// « Bloquer un élément » et oubli de ce qui a été appris sur le site.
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
    $('on').checked = !s.off;
    $('label').textContent = s.off ? 'Coupé sur ce site' : 'Actif sur ce site';
    $('appris').textContent = fmt(s.appris);
    $('ici').textContent = fmt(s.ici);
    $('forget').hidden = !(s.ici > 0 || s.caches > 0);
  };
  const state = (await chrome.runtime.sendMessage({ etat: tab.id, site }).catch(() => null)) || { pub: 0, popup: 0, total: { pub: 0, popup: 0 }, off: false, appris: 0, ici: 0, caches: 0 };
  show(state);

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
