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

  // Alerte de panne : ce qui repasse, ce qu'AstraBlocker a déjà fait, et ce qu'il reste à faire.
  const OU = { youtube: 'sur YouTube', shorts: 'dans les Shorts', twitch: 'sur Twitch', sites: 'sur plusieurs sites' };
  const SUITE = {
    youtube: 'Sur YouTube, AstraBlocker coupe leur son et les passe quand il peut.',
    shorts: 'Dans les Shorts, AstraBlocker les passe dès qu\'il les reconnaît.',
    twitch: 'Sur Twitch, AstraBlocker les masque et coupe leur son en attendant.',
    sites: 'Les listes publiques sont relues.',
  };
  const et = (l) => (l.length > 1 ? `${l.slice(0, -1).join(', ')} et ${l.at(-1)}` : l[0]);
  const alerter = async () => {
    const { alertes = {}, reparations: rep = {} } = await chrome.storage.local.get(['alertes', 'reparations']);
    const t = Date.now(), l = alertesEnCours(alertes, t), pubs = l.filter((a) => OU[a.zone]), finies = alertesFinies(alertes, t).filter((z) => OU[z]);
    $('alerte').hidden = !l.length && !finies.length;
    $('alerte').classList.toggle('finie', !l.length);
    $('alerteOk').hidden = !l.length || l.every((a) => a.vu);
    if (l.length) {
      const vieux = t - Math.min(...l.map((a) => a.depuis)) > 24 * 3600000;
      const date = (x) => new Date(x).toLocaleDateString('fr-FR', { weekday: 'long', day: 'numeric', month: 'long' });
      $('alerteTitre').textContent = pubs.length ? `Des pubs repassent ${et(pubs.map((a) => OU[a.zone]))}` : 'Les listes ne se mettent plus à jour';
      $('alerteTexte').textContent = pubs.length
        ? `Remarqué ${date(Math.min(...pubs.map((a) => a.depuis)))}. ${pubs.map((a) => SUITE[a.zone]).join(' ')} ${vieux ? 'Aucune réparation trouvée pour l\'instant : regardez si AstraHub a une mise à jour.' : 'Il cherche déjà une réparation : rien à faire pour le moment.'}`
        : 'Les anciennes listes restent actives, mais les nouvelles pubs peuvent passer. Vérifiez qu\'un pare-feu ou un VPN ne bloque pas GitHub.';
    } else if (finies.length) {
      $('alerteTitre').textContent = `C'est réparé ${et(finies.map((z) => OU[z]))}`;
      $('alerteTexte').textContent = 'Les pubs ne repassent plus.';
    }
    $('veille').textContent = (rep.coupe || []).includes('pannes') ? '' : l.length ? '' : 'Alerte de panne : rien à signaler. AstraBlocker vous prévient ici si des pubs repassent.';
  };
  alerter();
  chrome.storage.onChanged.addListener((c, zone) => { if (zone === 'local' && c.alertes) alerter(); });
  $('alerteOk').onclick = () => chrome.runtime.sendMessage({ alertesVues: 1 }).catch(() => null);

  const duree = (s) => (s < 60 ? `${s} s` : s < 3600 ? `${Math.round(s / 60)} min` : `${Math.floor(s / 3600)} h ${String(Math.round(s % 3600 / 60)).padStart(2, '0')}`);
  const bilan = (jours) => {
    const d = new Date(), j = [];
    for (let i = 6; i >= 0; i--) {
      const x = new Date(d.getFullYear(), d.getMonth(), d.getDate() - i);
      const v = jours[`${x.getFullYear()}-${String(x.getMonth() + 1).padStart(2, '0')}-${String(x.getDate()).padStart(2, '0')}`] || {};
      j.push({ nom: x.toLocaleDateString('fr-FR', { weekday: 'long' }), n: (v.pub || 0) + (v.popup || 0), v });
    }
    const som = (k) => j.reduce((a, x) => a + (x.v[k] || 0), 0), n = j.reduce((a, x) => a + x.n, 0), max = Math.max(1, ...j.map((x) => x.n));
    $('bilan').hidden = !n;
    $('barres').textContent = '';
    j.forEach((x, i) => { const b = document.createElement('div'); b.style.height = `${Math.round(x.n / max * 100)}%`; b.title = `${x.nom} : ${fmt(x.n)}`; if (i === 6) b.className = 'auj'; $('barres').append(b); });
    $('barres').setAttribute('aria-label', j.map((x) => `${x.nom} ${fmt(x.n)}`).join(', '));
    $('bilanTexte').textContent = [`${fmt(n)} éléments bloqués`, som('gagne') && `${duree(som('gagne'))} de sponsors passés`, som('arnaque') && `${fmt(som('arnaque'))} ${som('arnaque') > 1 ? 'sites dangereux arrêtés' : 'site dangereux arrêté'}`].filter(Boolean).join(' · ');
  };
  const show = (s) => {
    $('pub').textContent = fmt(s.pub);
    $('popup').textContent = fmt(s.popup);
    $('total').textContent = fmt((s.total.pub || 0) + (s.total.popup || 0));
    $('liens').textContent = fmt(s.total.lien);
    $('cookies').textContent = fmt(s.total.cookie);
    $('show').hidden = !(s.appris > 0);
    $('on').checked = !s.off;
    bilan(s.jours || {});
    // « Ce site bugue » : mode doux d'abord, coupure complète ensuite. YouTube a son propre diagnostic.
    const yt0 = /(^|\.)youtube(?:-nocookie)?\.com$/.test(site);
    $('bugue').hidden = !site || s.off || yt0;
    $('bugue').textContent = s.doux ? 'Toujours cassé : couper ici' : 'Ce site bugue';
    $('bugueNote').hidden = $('bugueFin').hidden = !s.doux || s.off || yt0;
    $('label').textContent = s.off ? 'Coupé sur ce site' : 'Actif sur ce site';
    $('appris').textContent = fmt(s.appris);
    $('ici').textContent = fmt(s.ici);
    $('forget').hidden = !site || !(s.ici > 0 || s.caches > 0);
    // Mode « mur de pubs » : seulement sur un site dont les liens de pub sont connus.
    const wall = typeof s.mur === 'boolean' && !s.off;
    $('murRow').hidden = !wall;
    $('murNote').hidden = !wall;
    // Fenêtres du site : visible si l'utilisateur les a autorisées, ou si le site est traité en mode strict.
    $('libreRow').hidden = s.off || !(s.libre || s.strict);
    $('libre').checked = !!s.libre;
    $('strictNote').hidden = s.off || !s.strict || !!s.libre;
    // YouTube : couches mises à l'écart (voir page.js, « Santé des couches »).
    const yt = s.yt;
    $('youtube').hidden = !yt || s.off || !/(^|\.)youtube(?:-nocookie)?\.com$/.test(site);
    if (yt) {
      const noms = { demande: 'demande sans pub', relais: 'relais iPhone', recup: 'récupération des vidéos bloquées' };
      const off = Object.keys(noms).filter((k) => yt[k] && yt[k].coupe);
      $('yt').textContent = yt.sansIphone ? 'Méthodes iPhone coupées par vous · filtrage des pubs actif' : off.length
        ? `YouTube : protection réduite (${off.map((k) => `${noms[k]} mis à l'écart, ${yt[k].raison || 'échecs répétés'}`).join(' ; ')}). `
          + 'Nouvel essai après cinq minutes.'
        : 'Protection active · session de cet onglet';
      const t = yt.stats || {};
      $('mesures').textContent = [
        fmt(t.filtres) + ' éléments filtrés · ' + fmt(t.pubs) + ' pubs détectées en lecture',
        fmt(yt.demande?.ok) + ' vidéos demandées sans pub',
        fmt(yt.relais.ok) + ' lectures avec relais iOS · ' + fmt(yt.recup.ok) + ' avec récupération',
        fmt((yt.demande?.echec || 0) + yt.relais.echec + yt.recup.echec) + ' échecs · ' + fmt(t.incidents) + ' blocages · ' + fmt(t.boucles) + ' boucles arrêtées',
        fmt(t.reprises) + ' reprises sans actualiser · ' + fmt(t.retours) + ' rechargements'
      ].join('\n');
      $('yt').classList.toggle('warn', off.length > 0 && !yt.sansIphone);
    }
    $('mur').checked = !!s.mur;
    $('murLabel').textContent = s.mur ? 'Mur de pubs : ouvert au clic' : 'Mur de pubs : bloqué';
    $('murNote').textContent = s.mur
      ? 'Seul votre clic sur le bouton du site (« Continuer ») ouvre sa pub, pour de vrai. Tous les autres pop-ups restent bloqués.'
      : 'Les pubs du mur ne s\'ouvrent pas. Continuez à cliquer sur le bouton du site ; si la vidéo reste bloquée, activez ce réglage.';
  };
  const state = (await chrome.runtime.sendMessage({ etat: tab.id, site }).catch(() => null)) || { pub: 0, popup: 0, total: { pub: 0, popup: 0 }, off: false, appris: 0, ici: 0, caches: 0 };
  show(state);
  // Coupe ou remet les méthodes iPhone dans tous les onglets YouTube ouverts (relais.js transmet à la page).
  $('iphone').checked = (await chrome.storage.local.get('iphoneYT')).iphoneYT !== false;
  $('iphone').onchange = async () => {
    await chrome.storage.local.set({ iphoneYT: $('iphone').checked });
    if (state.yt) { state.yt.sansIphone = !$('iphone').checked; show(state); }
  };
  const sp = (await chrome.storage.local.get('sponsors')).sponsors || {};
  const catsCoches = [...document.querySelectorAll('#sponsorsCats input')];
  $('sponsors').checked = !sp.coupe;
  for (const c of catsCoches) c.checked = (sp.cats || []).includes(c.value);
  $('sponsorsCats').hidden = !$('sponsors').checked;
  const sponsorsChange = () => {
    $('sponsorsCats').hidden = !$('sponsors').checked;
    chrome.runtime.sendMessage({ sponsorsReglage: { coupe: !$('sponsors').checked, cats: ['sponsor', ...catsCoches.filter((c) => c.checked).map((c) => c.value)] } }).catch(() => null);
  };
  for (const c of [$('sponsors'), ...catsCoches]) c.addEventListener('change', sponsorsChange);
  // Texte à envoyer en cas de souci : versions et compteurs, jamais une vidéo, une adresse ni un compte.
  $('diagnostic').onclick = async () => {
    const yt = state.yt || {};
    const couche = (nom, c) => c && `${nom} : ${c.ok} réussies, ${c.echec} échecs${c.coupe ? ', à l\'écart' : ''}${c.raison ? ` (${c.raison})` : ''}`;
    const t = yt.stats || {};
    const pannes = alertesEnCours((await chrome.storage.local.get('alertes')).alertes, Date.now()).map((a) => a.zone);
    const texte = [
      `AstraBlocker ${chrome.runtime.getManifest().version} · Chromium ${/Chrome\/(\d+)/.exec(navigator.userAgent)?.[1] || '?'}`,
      `Méthodes iPhone : ${$('iphone').checked ? 'actives' : 'coupées'}`,
      `Pannes : ${pannes.join(', ') || 'aucune'}`,
      couche('Demande sans pub', yt.demande) + (yt.demande?.marque ? ` · marque ${yt.demande.marque}` : ''),
      couche('Relais', yt.relais),
      couche('Récupération', yt.recup),
      `Filtrés ${t.filtres || 0} · pubs en lecture ${t.pubs || 0} · blocages ${t.incidents || 0} · boucles ${t.boucles || 0} · reprises ${t.reprises || 0} · rechargements ${t.retours || 0}`
    ].filter(Boolean).join('\n');
    const fait = await navigator.clipboard.writeText(texte).then(() => true, () => false);
    $('diagnostic').textContent = fait ? 'Diagnostic copié' : 'Copie refusée par le navigateur';
  };
  const defaut = { badges: [], cles: [] };
  const affichage = v => { $('regles').value = JSON.stringify(v || defaut); };
  affichage((await chrome.storage.local.get('reglesYT')).reglesYT);
  $('appliquer').onclick = async () => {
    try {
      const data = JSON.parse($('regles').value);
      const { badges, cles } = data;
      if (Object.keys(data).length !== 2 || !Array.isArray(badges) || !Array.isArray(cles) ||
          badges.length + cles.length > 64 ||
          !badges.every(b => typeof b === 'string' && b.length <= 24 && b.trim()) ||
          !cles.every(k => typeof k === 'string' && /^[a-zA-Z][a-zA-Z0-9]{1,60}Renderer$/.test(k))) throw Error();
      await chrome.storage.local.set({ reglesYT: { badges, cles } });
      $('resultat').textContent = 'Règles enregistrées pour les prochains contenus.';
    } catch { $('resultat').textContent = 'Impossible d’appliquer ces règles. Anciennes règles conservées.'; }
  };
  $('origine').onclick = async () => {
    await chrome.storage.local.remove('reglesYT');
    affichage(defaut);
    $('resultat').textContent = 'Règles par défaut rétablies. Actualisez le fil.';
  };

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

  // Bouclier anti-arnaque et règles avancées.
  const etatPlus = async () => {
    const { bouclier: b = {}, avancees: a = {} } = await chrome.storage.local.get(['bouclier', 'avancees']);
    $('bouclier').checked = !b.coupe;
    $('bouclierNote').textContent = b.coupe ? 'Coupé : aucun avertissement avant un site dangereux.' : b.n ? `Vous prévient avant d'ouvrir l'un des ${fmt(b.n)} sites d'arnaque connus. Rien n'est envoyé.` : 'Première réception en cours…';
    $('avancees').checked = !!a.on;
    $('avanceesNote').textContent = a.on ? (a.n ? `${fmt(a.n)} règles pour ${fmt(a.sites)} sites, appliquées seulement chez eux.` : 'Réception en cours…') : 'Pour les pubs et les murs qui passent encore sur certains sites.';
  };
  etatPlus();
  chrome.storage.onChanged.addListener((c, zone) => { if (zone === 'local' && (c.bouclier || c.avancees)) etatPlus(); });
  for (const k of ['bouclier', 'avancees']) $(k).addEventListener('change', async () => {
    $(k).disabled = true;
    await chrome.runtime.sendMessage({ [k]: $(k).checked }).catch(() => null);
    $(k).disabled = false;
    etatPlus();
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
  const douceur = async (on) => {
    await chrome.runtime.sendMessage({ bugue: site, on }).catch(() => null);
    state.doux = on;
    show(state);
    $('note').textContent = on ? 'Mode doux : la page se recharge. Si elle bugue encore, rouvrez ce panneau.' : 'Blocage complet remis : la page se recharge.';
    chrome.tabs.reload(tab.id);
  };
  $('bugue').addEventListener('click', async () => {
    $('bugue').disabled = true;
    if (!state.doux) await douceur(true); else $('on').click(); // déjà en douceur : coupé sur ce site
    $('bugue').disabled = false;
  });
  $('bugueFin').addEventListener('click', () => douceur(false));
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
  // Listes publiques (EasyList, uBlock Origin…) : reçues chaque jour par le service de fond.
  const listes = (e) => {
    $('listesPub').checked = !(e && e.coupe);
    $('listesNote').textContent = e && e.coupe ? 'Coupées : seules les règles d\'AstraBlocker sont utilisées.'
      : e && e.t ? `${fmt(e.domaines)} domaines de pub et de pistage · mises à jour le ${new Date(e.t).toLocaleDateString('fr-FR')}`
        : 'Première réception en cours…';
  };
  listes((await chrome.storage.local.get('listesPub')).listesPub);
  chrome.storage.onChanged.addListener((c, zone) => { if (zone === 'local' && c.listesPub) listes(c.listesPub.newValue); });
  $('listesPub').addEventListener('change', async () => {
    $('listesPub').disabled = true;
    await chrome.runtime.sendMessage({ listesPub: $('listesPub').checked }).catch(() => null);
    $('listesPub').disabled = false;
  });
  $('libre').addEventListener('change', async () => {
    $('libre').disabled = true;
    const r = await chrome.runtime.sendMessage({ libreSite: site, on: $('libre').checked, tab: tab.id }).catch(() => null);
    if (r) { state.libre = r.libre; show(state); }
    $('libre').disabled = false;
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
