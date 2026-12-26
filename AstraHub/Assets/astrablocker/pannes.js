// AstraBlocker — alerte de panne (chargé par le service de fond).
// YouTube, Twitch ou les régies changent leurs méthodes sans prévenir : un jour, des pubs repassent et rien ne le dit. Chaque module
// donne donc un témoignage simple, « vu sans pub » ou « une pub est passée ». Une pub isolée ne prouve rien : l'alerte attend qu'elles
// se répètent, et s'éteint seule quand tout remarche. Les témoignages ne disent ni la vidéo, ni la chaîne ; ils sont oubliés à la
// fermeture du navigateur, et rien n'est envoyé.
'use strict';
const HEURE_MS = 3600000;
// garde : derniers témoignages regardés ; seuil : pubs passées parmi eux pour alerter ; fin : succès de suite pour lever l'alerte.
const ZONES = {
  youtube: { garde: 6, seuil: 3, fin: 4, duree: 24 * HEURE_MS },
  shorts: { garde: 12, seuil: 4, fin: 10, duree: 24 * HEURE_MS },
  twitch: { garde: 4, seuil: 3, fin: 2, duree: 48 * HEURE_MS },
  sites: { garde: 10, seuil: 5, fin: 6, duree: 12 * HEURE_MS },
};
const LISTES_VIEILLES = 4 * 24 * HEURE_MS, SANS_NOUVELLE = 7 * 24 * HEURE_MS;
// Ajoute un témoignage. « cle » (sites seulement) : un même site ne compte qu'une fois. Rend 'panne', 'finie' ou ''.
const temoigner = (vus, alertes, zone, ok, t, cle = '') => {
  const z = ZONES[zone];
  if (!z) return '';
  let l = (vus[zone] || []).filter((x) => t - x.t < z.duree);
  if (cle) {
    const deja = l.find((x) => x.c === cle);
    if (deja && ok && !deja.ok && t - deja.t < HEURE_MS) return ''; // une pub y est passée il y a peu : ses autres pubs bloquées ne l'effacent pas
    l = l.filter((x) => x !== deja);
  }
  l.push({ ok: !!ok, t, ...(cle ? { c: cle } : {}) });
  vus[zone] = l = l.slice(-z.garde);
  const a = alertes[zone];
  if (a && a.depuis) {
    a.der = t;
    if (l.length < z.fin || !l.slice(-z.fin).every((x) => x.ok)) return '';
    alertes[zone] = { fin: t };
    return 'finie';
  }
  if (l.filter((x) => !x.ok).length < z.seuil) return '';
  alertes[zone] = { depuis: t, der: t };
  return 'panne';
};
// Listes publiques : jugées après un essai de réception raté, jamais avant (un ordinateur resté éteint une semaine n'est pas en
// panne), et confirmées par un second au moins une heure plus tard.
const temoinListes = (alertes, etat, t) => {
  const vieilles = !etat.coupe && etat.t > 0 && (etat.essai || 0) - etat.t > LISTES_VIEILLES, a = alertes.listes || {};
  if (vieilles) {
    if (a.depuis) { a.der = t; return 'suite'; }
    if (!a.doute) { alertes.listes = { doute: etat.essai }; return 'suite'; }
    if (etat.essai - a.doute < HEURE_MS * 0.9) return '';
    alertes.listes = { depuis: t, der: t };
    return 'panne';
  }
  if (!a.depuis && !a.doute) return '';
  alertes.listes = a.depuis && !etat.coupe ? { fin: t } : {};
  return 'finie';
};
// Alertes à montrer. Sans nouvelle depuis une semaine (site plus visité, AstraBlocker coupé dessus), une alerte ne veut plus rien dire.
const alertesEnCours = (alertes, t) => Object.entries(alertes || {}).filter(([, a]) => a && a.depuis && t - (a.der || a.depuis) < SANS_NOUVELLE).map(([zone, a]) => ({ zone, ...a }));
const alertesFinies = (alertes, t) => Object.entries(alertes || {}).filter(([, a]) => a && a.fin && t - a.fin < 24 * HEURE_MS).map(([zone]) => zone);
// Appels de pub eux-mêmes (pas les bibliothèques, que des exceptions des listes laissent parfois passer) : s'ils aboutissent, la pub arrive.
const APPELS_PUB = ['*://*.doubleclick.net/gampad/ads*', '*://*.doubleclick.net/pagead/ads*', '*://*.googlesyndication.com/pagead/ads*',
  '*://*.amazon-adsystem.com/e/dtb/bid*', '*://*.adnxs.com/ut/v3/prebid*', '*://*.criteo.com/openrtb*', '*://*.rubiconproject.com/a/api/fastlane.json*',
  '*://trc.taboola.com/*', '*://*.outbrain.com/utils/get*'];
if (typeof module === 'object') module.exports = { temoigner, temoinListes, alertesEnCours, alertesFinies, ZONES, APPELS_PUB };
