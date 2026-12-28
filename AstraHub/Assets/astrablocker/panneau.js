// AstraBlocker — panneau de l'icône : compteurs de l'onglet, coupure sur le site courant, mode « mur de pubs » (sites
// dont les pubs passent par leurs propres liens), « Bloquer un élément » et oubli de ce qui a été appris sur le site.
'use strict';
const $ = (id) => document.getElementById(id);
const fmt = (n) => Number(n || 0).toLocaleString('fr-FR');
const arretes = (c) => (c.pub || 0) + (c.traceur || 0) + (c.masque || 0) + (c.avant || 0);
const jour = (t) => new Date(t).toLocaleDateString('fr-FR', { day: 'numeric', month: 'long' });
const majuscule = (t) => t[0].toUpperCase() + t.slice(1);
const mot = (n, un, des) => `${fmt(n)} ${n > 1 ? des : un}`;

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
      j.push({ nom: x.toLocaleDateString('fr-FR', { weekday: 'long' }), n: arretes(v) + (v.popup || 0), v });
    }
    const som = (k) => j.reduce((a, x) => a + (x.v[k] || 0), 0), n = j.reduce((a, x) => a + x.n, 0), max = Math.max(1, ...j.map((x) => x.n));
    $('bilan').hidden = !n;
    $('barres').textContent = '';
    j.forEach((x, i) => { const b = document.createElement('div'); b.style.height = `${Math.round(x.n / max * 100)}%`; b.title = `${x.nom} : ${fmt(x.n)}`; if (i === 6) b.className = 'auj'; $('barres').append(b); });
    $('barres').setAttribute('aria-label', j.map((x) => `${x.nom} ${fmt(x.n)}`).join(', '));
    $('bilanTexte').textContent = [`${fmt(n)} éléments bloqués`, som('gagne') && `${duree(som('gagne'))} de sponsors passés`, som('arnaque') && `${fmt(som('arnaque'))} ${som('arnaque') > 1 ? 'sites dangereux arrêtés' : 'site dangereux arrêté'}`].filter(Boolean).join(' · ');
  };
  const show = (s) => {
    $('pub').textContent = fmt(arretes(s));
    $('popup').textContent = fmt(s.popup);
    $('detail').textContent = arretes(s) ? [s.pub && mot(s.pub, 'pub arrêtée', 'pubs arrêtées'), s.traceur && mot(s.traceur, 'traceur arrêté', 'traceurs arrêtés'), s.masque && mot(s.masque, 'emplacement masqué', 'emplacements masqués')].filter(Boolean).join(' · ') : '';
    const ck = s.cookie ? ['🟢', 'Cookies refusés : le site a fermé son bandeau.'] : s.cookieAttente ? ['🟡', 'Refus des cookies demandé, mais le site ne l\'a pas confirmé.']
      : s.cookieMasque ? ['⚪', 'Bandeau de cookies masqué : il n\'offrait pas de refus. Rien n\'a été accepté.'] : s.cookieEchec ? ['🔴', 'AstraBlocker n\'a pas su répondre à ce bandeau de cookies. À vous de choisir.'] : null;
    $('cookieIci').hidden = !ck || s.off;
    if (ck) $('cookieIci').textContent = ck.join(' ');
    const T = s.total, mo = ((T.pub || 0) + (T.traceur || 0)) * 50 / 1024, depuis = (s.depuis || '').split('-').reverse().join('/');
    $('total').textContent = fmt(arretes(T) + (T.popup || 0));
    $('totaux').textContent = '';
    for (const [nom, v] of [['Pubs arrêtées', T.pub], ['Traceurs arrêtés', T.traceur], ['Emplacements masqués', T.masque], ['Pop-ups empêchés', T.popup], ['Liens nettoyés', T.lien],
      ['Cookies refusés', T.cookie], ['Refus demandés, sans confirmation', T.cookieAttente], ['Bandeaux seulement masqués', T.cookieMasque], ['Bandeaux restés à l\'écran', T.cookieEchec],
      ['Sponsors passés', T.sponsor], ['Données économisées (estimation)', mo >= 1 && (mo < 1000 ? `${fmt(Math.round(mo))} Mo` : `${(mo / 1024).toLocaleString('fr-FR', { maximumFractionDigits: 1 })} Go`)],
      [`Bloqués avant le ${depuis}, sans détail`, T.avant], [`Bandeaux de cookies avant le ${depuis}`, T.cookieAvant]]) if (v) { const a = document.createElement('dt'), b = document.createElement('dd'); a.textContent = nom; b.textContent = typeof v === 'string' ? v : fmt(v); $('totaux').append(a, b); }
    // 50 Ko : le quart bas de ce qui a été mesuré sur 12 sites, chargés avec et sans AstraBlocker (médiane : 116 Ko).
    $('totauxNote').textContent = mo >= 1 ? 'Données économisées : estimation prudente, 50 Ko par pub ou traceur arrêté.' : '';
    $('show').hidden = !(s.appris > 0);
    $('on').checked = !s.off;
    bilan(s.jours || {});
    // « Ce site marche mal » (enquete.js) : une question à la fois. YouTube a son propre diagnostic.
    const yt0 = /(^|\.)youtube(?:-nocookie)?\.com$/.test(site);
    const q = !s.off && !yt0 && s.enquete, coupe = !s.off && !q && s.coupe;
    $('bugue').hidden = !site || s.off || yt0 || !!q;
    $('enquete').hidden = !q;
    if (q) {
      const n = q.ordre.length + 1;
      $('enqueteEtape').textContent = q.etape === 'cadres' ? 'Dernière étape' : q.etape === 'remise' ? `Étape ${n + q.ordre.length - q.i} : encore ${q.i + 1} au plus` : `Étape ${q.etape === 'tout' ? 1 : q.i + 2} sur ${n}`;
      $('enqueteQuestion').textContent = (q.etape === 'tout' ? (q.bis ? 'Encore un essai, avec aussi les lecteurs intégrés à la page.' : 'Tout est coupé ici, juste pour voir.')
        : q.etape === 'une' ? `Seul est coupé ${PROTECTIONS[q.ordre[q.i]]}.`
        : q.etape === 'remise' ? `Il en faut plusieurs. Tout est coupé, sauf ${PROTECTIONS[q.ordre[q.i]]} et ce qui est déjà innocenté.`
        : `Trouvé : c'est ${et((q.g || [q.ordre[q.i]]).map((k) => PROTECTIONS[k]))}. Dernière vérification avec les lecteurs intégrés protégés.`) + ' Le site marche maintenant ?';
    }
    $('coupeNote').hidden = $('coupeFin').hidden = !coupe;
    if (coupe) $('coupeNote').textContent = `Coupé ici pour que le site marche : ${et(coupe.g.map((k) => PROTECTIONS[k]))}. Le reste est actif.`;
    $('bugueNote').hidden = $('bugueFin').hidden = !s.doux || s.off || yt0;
    const parent = s.off && (s.offPar || []).find((d) => d !== site); // coupé par le réglage du site principal
    $('label').textContent = parent ? `Coupé sur ${parent} et ses sous-domaines` : s.off ? 'Coupé sur ce site' : 'Actif sur ce site';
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
    const { memoire } = await chrome.storage.local.get('memoire'), vues = (memoire && memoire.revues || []).slice(0, 4);
    $('revues').textContent = vues.length ? `Décisions revues : ${vues.map((x) => `${x.h}, débloquée le ${jour(x.t)} (${DEFAITES[x.q]}${x.s ? `, dont ${x.s}` : ''})`).join(' ; ')}.` : '';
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
      // Fermée : le nom, où elle est bloquée, la confiance. Ouverte : pourquoi, et ce qui est prévu.
      const li = document.createElement('li'), h = document.createElement('details'), nom = document.createElement('summary'), dit = document.createElement('p');
      h.className = 'h';
      nom.textContent = e.h;
      nom.title = e.h;
      const pourquoi = e.r.filter((k) => PREUVES[k]).map((k) => PREUVES[k]);
      dit.textContent = [
        pourquoi.length ? `${majuscule(et(pourquoi))}.` : 'Apprise avant la version 1.30 : la raison n\'avait pas été gardée.',
        `Confiance ${niveauDe(e.c)} (${e.c} sur 100), prise sur ${mot(e.n, 'site', 'sites')}.`,
        e.vu ? `Vue pour la dernière fois le ${jour(e.vu)}.` : '',
        e.non.length ? `Débloquée sur ${et(e.non.slice(0, 5))}, qui en ${e.non.length > 1 ? 'ont' : 'a'} besoin.` : '',
        e.e ? 'Vérification en cours : ses réponses sont observées, ses scripts restent bloqués.' : e.p ? `Prochaine vérification vers le ${jour(e.p)}.` : '',
      ].filter(Boolean).join(' ');
      h.append(nom, dit);
      const tag = document.createElement('span');
      tag.className = 'tag' + (e.ici ? ' here' : '');
      tag.textContent = `${e.partout ? 'partout' : e.ici ? 'ce site' : e.n > 1 ? `${e.n} sites` : '1 site'} · ${e.c}`;
      tag.title = `Confiance ${niveauDe(e.c)}`;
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
    $('revues').hidden = !open || !$('revues').textContent;
    $('show').textContent = open ? 'Masquer' : 'Voir la liste';
  });

  // Bouclier anti-arnaque et règles avancées.
  const etatPlus = async () => {
    const { bouclier: b = {}, avancees: a = {}, vite: v = {}, av1 = {} } = await chrome.storage.local.get(['bouclier', 'avancees', 'vite', 'av1']);
    $('bouclier').checked = !b.coupe;
    $('bouclierNote').textContent = b.coupe ? 'Coupé : aucun avertissement avant un site dangereux.' : b.n ? `Arrête les faux noms de sites, les fausses alertes Windows et ${fmt(b.n)} sites d'arnaque connus. Rien n'est envoyé.` : 'Première réception en cours…';
    $('vite').checked = !v.coupe;
    $('viteNote').textContent = v.coupe ? 'Coupé : les pages se chargent comme d\'habitude.' : 'Prépare la page suivante quand la souris s\'arrête sur un lien, et arrête les animations hors de l\'écran. Jamais sur une banque ou une messagerie.';
    const evite = av1.on ?? !!av1.carte;
    $('av1').checked = evite;
    $('av1Note').textContent = evite ? 'Les vidéos arrivent dans un autre format, sauf la 8K. À couper quand AMD aura corrigé son pilote. Rechargez la page après un changement.'
      : 'À activer si l\'image des vidéos revient en arrière (cartes AMD). Rechargez la page après un changement.';
    $('avancees').checked = !!a.on;
    $('avanceesNote').textContent = a.on ? (a.n ? `${fmt(a.n)} règles pour ${fmt(a.sites)} sites, appliquées seulement chez eux.` : a.pause > Date.now() ? `En pause jusqu'au ${jour(a.pause)}, avec les listes d'avant.` : a.echec ? 'Réception impossible pour l\'instant. Nouvel essai dans une heure.' : 'Réception en cours…') : 'Pour les pubs et les murs qui passent encore sur certains sites.';
  };
  etatPlus();
  chrome.storage.onChanged.addListener((c, zone) => { if (zone === 'local' && (c.bouclier || c.avancees || c.vite || c.av1)) etatPlus(); });
  for (const k of ['bouclier', 'avancees', 'vite', 'av1']) $(k).addEventListener('change', async () => {
    $(k).disabled = true;
    await chrome.runtime.sendMessage({ [k]: $(k).checked }).catch(() => null);
    $(k).disabled = false;
    etatPlus();
  });
  // Lien de cette page sans pistage : montré avant d'être copié.
  if (site) {
    const r = await chrome.runtime.sendMessage({ lien: tab.url }).catch(() => null);
    $('lien').hidden = !r;
    if (r) {
      const l = (x) => x.slice(0, 6).join(', ') + (x.length > 6 ? '…' : '');
      $('lienNote').textContent = r.protege === 'jeton' ? 'Ce lien contient un code personnel ou une signature : il sera copié tel quel. Évitez de le partager.' : r.protege ? 'Page de connexion, de paiement ou de téléchargement : le lien sera copié tel quel.'
        : r.retires.length ? `Sera retiré : ${l(r.retires)}.${r.gardes.length ? ` Gardé : ${l(r.gardes)}.` : ''}` : 'Déjà propre. Le clic droit sur un lien permet aussi de le copier propre.';
      $('lienCopier').onclick = async () => { const ok = await navigator.clipboard.writeText(r.propre).then(() => true, () => false); $('lienCopier').textContent = ok ? 'Lien copié' : 'Copie refusée par le navigateur'; };
    }
  }

  // « Mes règles » : chacune se corrige ou se retire, et la dernière modification s'annule.
  const montrerRegles = (r) => {
    const l = r ? [...r.masques.map((x) => [x, 'masqué']), ...r.sources.map((x) => [x, 'source bloquée'])] : [];
    $('regles2').hidden = !l.length && !(r && r.derniere);
    $('regles2Titre').textContent = `Mes règles sur ce site (${l.length})`;
    $('regles2Annuler').hidden = !(r && r.derniere);
    $('mesRegles').textContent = '';
    for (const [x, genre] of l) {
      const li = document.createElement('li'), h = document.createElement('span'), tag = document.createElement('span'), b = document.createElement('button');
      h.className = 'h'; h.textContent = h.title = x;
      tag.className = 'tag'; tag.textContent = genre;
      b.className = 'x'; b.textContent = '×'; b.title = 'Retirer cette règle'; b.setAttribute('aria-label', 'Retirer ' + x);
      b.onclick = () => regle('retirer', x);
      li.append(h, tag);
      if (genre === 'masqué') {
        const c = document.createElement('button');
        c.className = 'x'; c.textContent = '✎'; c.title = 'Corriger cette règle'; c.setAttribute('aria-label', 'Corriger ' + x);
        c.onclick = () => {
          const i = document.createElement('input');
          i.value = x; i.spellcheck = false; i.setAttribute('aria-label', 'Élément à masquer (sélecteur CSS)');
          const fin = () => {
            const v = i.value.trim();
            if (!v || v === x) return regle('');
            try { document.createDocumentFragment().querySelector(v); } catch (_) { $('note').textContent = 'Cette règle n\'est pas valable. L\'ancienne est gardée.'; return regle(''); }
            regle('corriger', x, v);
          };
          i.onkeydown = (e) => { if (e.key === 'Enter') { e.preventDefault(); i.onblur = null; fin(); } else if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); i.onblur = null; regle(''); } };
          i.onblur = fin;
          li.textContent = '';
          li.append(i);
          i.focus();
        };
        li.append(c);
      }
      li.append(b);
      $('mesRegles').append(li);
    }
  };
  const regle = async (action, r, par) => {
    montrerRegles(await chrome.runtime.sendMessage({ mesRegles: site, action, regle: r, par }).catch(() => null));
    if (action) $('note').textContent = 'C\'est fait. Rechargez la page si une pub ou une image manque encore.';
  };
  if (site) { regle(''); $('regles2Annuler').onclick = () => regle('annuler'); }

  // Listes publiques (EasyList, uBlock Origin…) : reçues chaque jour par le service de fond.
  const listes = (e) => {
    $('listesPub').checked = !(e && e.coupe);
    // Retour en arrière : dernières listes qui ont tenu une journée sans casser de site.
    const gel = e && !e.coupe && e.gel > Date.now();
    $('listesRetour').hidden = !e || e.coupe || !(gel || (e.sure && e.sure !== e.actuelle));
    $('listesRetour').textContent = gel ? 'Reprendre les nouvelles listes' : e && e.sure ? `Revenir aux listes du ${jour(e.sure)}` : '';
    $('listesRetour').dataset.gel = gel ? '1' : '';
    if (gel) { $('listesNote').textContent = `Listes du ${jour(e.t)} remises${e.auto ? ' : les nouvelles cassaient plusieurs sites' : ''}. Nouvel essai le ${jour(e.gel)}.`; return; }
    $('listesNote').textContent = e && e.coupe ? 'Coupées : seules les règles d\'AstraBlocker sont utilisées.'
      : e && e.t ? `${fmt(e.domaines)} domaines de pub et de pistage · mises à jour le ${new Date(e.t).toLocaleDateString('fr-FR')}`
        : 'Première réception en cours…';
  };
  listes((await chrome.storage.local.get('listesPub')).listesPub);
  chrome.storage.onChanged.addListener((c, zone) => { if (zone === 'local' && c.listesPub) listes(c.listesPub.newValue); });
  $('listesRetour').addEventListener('click', async () => {
    $('listesRetour').disabled = true;
    const r = await chrome.runtime.sendMessage($('listesRetour').dataset.gel ? { listesPub: true } : { listesRetour: true }).catch(() => null);
    $('listesRetour').disabled = false;
    if (!r || ($('listesRetour').dataset.gel && r.gel > Date.now())) $('note').textContent = 'Impossible pour l\'instant : les listes actuelles restent en place.';
  });
  $('listesPub').addEventListener('change', async () => {
    $('listesPub').disabled = true;
    await chrome.runtime.sendMessage({ listesPub: $('listesPub').checked }).catch(() => null);
    $('listesPub').disabled = false;
  });

  if (!site) {
    $('row').classList.add('disabled');
    $('on').disabled = true;
    $('pick').disabled = true;
    $('note').textContent = 'AstraBlocker n\'agit pas sur les pages internes du navigateur.';
    return;
  }
  // Mode lecture : utile même là où AstraBlocker est coupé. Rien n'est chargé dans la page avant ce clic.
  $('lire').hidden = !site || /(^|\.)(youtube(-nocookie)?\.com|twitch\.tv)$/.test(site);
  $('lire').addEventListener('click', async () => {
    const [x] = await chrome.scripting.executeScript({ target: { tabId: tab.id }, files: ['lecture.js'] }).catch(() => []);
    if (x && x.result && (x.result.ok || x.result.ferme)) window.close();
    else $('note').textContent = x ? 'Aucun article trouvé sur cette page.' : 'Mode lecture impossible ici : le navigateur protège cette page.';
  });
  $('pick').disabled = state.off;
  $('pick').addEventListener('click', async () => {
    try {
      await chrome.scripting.executeScript({ target: { tabId: tab.id }, files: ['suffixes.js', 'picker.js'] });
      window.close();
    } catch (_) {
      $('note').textContent = 'Impossible sur cette page.';
    }
  });
  // Une étape de la recherche : la page est rechargée, puis la question attend la réponse, même panneau refermé.
  const FINS = {
    trouve: (r) => r.quoi === 'appris' && r.corrige ? `Trouvé et corrigé : ${et(r.corrige.slice(0, 4))} ${r.corrige.length > 1 ? 'étaient bloqués' : 'était bloqué'} à tort ici. Tout le reste est actif.` : `Trouvé : c'était ${PROTECTIONS[r.quoi]}. Il est coupé ici, tout le reste est actif.`,
    ensemble: (r) => `Trouvé : ce site est gêné par ${et(r.quoi.map((k) => PROTECTIONS[k]))}, ensemble. Tout le reste est actif.`,
    ailleurs: () => 'Le souci ne vient pas d\'AstraBlocker : tout est remis. Essayez de vider les données du site, ou une autre extension.',
    stop: () => 'Recherche arrêtée, tout est remis.',
    rien: () => 'Tout est déjà coupé ici. Si le site marche encore mal, coupez « Actif sur ce site » pour en être sûr.',
  };
  const BOUTONS = ['bugue', 'enqueteOui', 'enqueteNon', 'enqueteStop', 'coupeFin'].map($);
  const etape = async (action) => {
    for (const x of BOUTONS) x.disabled = true;
    $('note').textContent = '';
    const r = await chrome.runtime.sendMessage({ enquete: site, tab: tab.id, action }).catch(() => null);
    if (r) {
      Object.assign(state, { enquete: r.e, coupe: r.coupe || null, doux: false });
      const s = r.fin && await chrome.runtime.sendMessage({ etat: tab.id, site }).catch(() => null);
      if (s) state.doux = s.doux;
      show(state);
      $('enqueteFin').hidden = !r.fin;
      if (r.fin) { $('enqueteFin').textContent = FINS[r.fin](r); $('coupeNote').hidden = true; }
      if (r.fin !== 'rien') await chrome.tabs.reload(tab.id).catch(() => null);
    } else $('note').textContent = 'Impossible sur cette page.';
    setTimeout(() => { for (const x of BOUTONS) x.disabled = false; }, r?.e ? 1200 : 0); // le temps que la page se recharge
  };
  $('bugue').addEventListener('click', () => etape('debut'));
  $('enqueteOui').addEventListener('click', () => etape('oui'));
  $('enqueteNon').addEventListener('click', () => etape('non'));
  $('enqueteStop').addEventListener('click', () => etape('stop'));
  $('coupeFin').addEventListener('click', async () => {
    await chrome.runtime.sendMessage({ remettre: site }).catch(() => null);
    state.coupe = null;
    show(state);
    $('enqueteFin').hidden = true;
    $('note').textContent = 'Tout est remis : la page se recharge.';
    chrome.tabs.reload(tab.id);
  });
  $('bugueFin').addEventListener('click', async () => {
    await chrome.runtime.sendMessage({ bugue: site, on: false }).catch(() => null);
    state.doux = false;
    show(state);
    $('note').textContent = 'Blocage complet remis : la page se recharge.';
    chrome.tabs.reload(tab.id);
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
  $('libre').addEventListener('change', async () => {
    $('libre').disabled = true;
    const r = await chrome.runtime.sendMessage({ libreSite: site, on: $('libre').checked, tab: tab.id }).catch(() => null);
    if (r) { state.libre = r.libre; show(state); }
    $('libre').disabled = false;
  });
  $('on').addEventListener('change', async () => {
    $('on').disabled = true;
    const r = await chrome.runtime.sendMessage({ basculer: site });
    state.off = r.off;
    state.offPar = r.off ? [site] : [];
    show(state);
    $('pick').disabled = r.off;
    $('note').textContent = r.off ? 'Coupé : la page se recharge sans blocage.' : `Réactivé${r.par && r.par.some((d) => d !== site) ? ` sur ${r.par.find((d) => d !== site)} et tous ses sous-domaines` : ''} : la page se recharge.`;
    chrome.tabs.reload(tab.id);
    $('on').disabled = false;
  });
})();
