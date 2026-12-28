// AstraBlocker — mémoire de l'apprentissage (chargé par le service de fond et par le panneau).
// Une régie apprise un jour peut changer de propriétaire, ou devenir utile à un site. Pour chacune sont gardés les raisons, le nombre de
// preuves, la dernière observation, et ce qui la contredit. De là viennent un niveau de confiance et la date de la prochaine vérification.
// Aucun code de pub n'est jamais relancé pour vérifier : un serveur qui pistait est rejugé sur ses réponses, scripts toujours bloqués ;
// les autres sont jugés sur ce que les pages continuent de leur demander, et sur les réponses de l'utilisateur. Rien ne sort du navigateur.
'use strict';
const JOURNEE = 86400000;
const PREUVES = { popup: 'a voulu ouvrir une fenêtre de pub', page: 'a placé une pub dans une page', piste: 'suit d\'un site à l\'autre sans rien afficher' };
const DEFAITES = {
  utile: 'livre maintenant un contenu utile', style: 'plusieurs sites lui demandent leur mise en page', partenaire: 'sert la mise en page d\'un site',
  site: 'des sites en ont besoin, d\'après vos réponses', absente: 'plus demandée par aucune page depuis six mois',
};
const ABSENCE = 180 * JOURNEE, ESSAI = 14 * JOURNEE, PARDON = 180 * JOURNEE, ESSAIS_MAX = 3;
// Décision (« appris ») : v = { s : sites, f : valable partout, t : dernière preuve, non : sites où elle n'est plus bloquée, e : début de vérification }.
// Souvenirs : m = { d : apprise le, vu : dernière demande arrêtée, r : preuves par raison, k : confirmations, p : dernière vérification,
// c : sites qui lui demandent leur mise en page, x : sites cassés par elle, d'après l'utilisateur }.
const derniereFois = (v, m, depuis) => Math.max(v.t || 0, m.vu || 0, depuis || 0);
const confianceDe = (v, m = {}, t = Date.now(), depuis = 0) => {
  const r = Object.values(m.r || {}), n = Math.max(1, v.s.length);
  let c = 30 + Math.min(40, 20 * Math.log2(n)) + (v.f ? 20 : 0) + 8 * Math.max(0, r.length - 1) + Math.min(10, 2 * r.reduce((a, b) => a + b, 0)) + Math.min(15, 5 * (m.k || 0));
  c -= Math.min(30, Math.max(0, (t - derniereFois(v, m, depuis)) / JOURNEE - 30) / 5); // un point tous les cinq jours après un mois sans la voir
  c -= 10 * (m.c || []).length + 25 * (m.x || []).length;
  return Math.round(Math.max(5, Math.min(99, c)));
};
const niveauDe = (c) => (c >= 70 ? 'élevée' : c >= 40 ? 'moyenne' : 'faible');
// Serveur appris seulement pour son pistage : le seul qui peut être rejugé en regardant ses réponses.
const jugeable = (m) => Object.keys(m.r || {}).join() === 'piste';
// Plus la confiance est grande, plus on attend ; chaque vérification réussie double l'attente, un an au plus.
const attenteDe = (v, m, t, depuis) => { const c = confianceDe(v, m, t, depuis); return Math.min(365, (c >= 70 ? 120 : c >= 40 ? 60 : 30) * 2 ** (m.k || 0)) * JOURNEE; };
const prochaineDe = (v, m, t, depuis) => (jugeable(m) ? Math.max(v.t || 0, m.p || 0, m.d || 0) + attenteDe(v, m, t, depuis) : 0);
// Ce qui contredit la décision : une raison de l'abandonner, ou ''.
const defaiteDe = (v, m, t, depuis) => {
  if ((m.x || []).length >= 2 || ((m.x || []).length && v.s.filter((s) => !m.x.includes(s)).length === 0)) return 'site';
  if ((m.c || []).length >= Math.max(3, v.s.length / 2)) return 'style';
  return t - derniereFois(v, m, depuis) > ABSENCE ? 'absente' : '';
};
// Tour du jour. Rend ce qui change : { oublier: [[hôte, raison]], essayer: [hôtes], arreter: [hôtes dont la vérification n'a rien montré] }.
const reviserAppris = (appris, h, t, depuis) => {
  const r = { oublier: [], essayer: [], arreter: [] };
  let encours = 0;
  const dus = [];
  for (const [nom, v] of Object.entries(appris)) {
    const m = h[nom] || {}, quoi = defaiteDe(v, m, t, depuis);
    if (quoi) r.oublier.push([nom, quoi]);
    else if (v.e) { if (t - v.e > ESSAI) r.arreter.push(nom); else encours++; } else { const p = prochaineDe(v, m, t, depuis); if (p && p <= t) dus.push([nom, confianceDe(v, m, t, depuis)]); }
  }
  dus.sort((a, b) => a[1] - b[1]); // les moins sûres d'abord
  r.essayer = dus.slice(0, Math.max(0, ESSAIS_MAX - encours)).map(([nom]) => nom);
  return r;
};
if (typeof module === 'object') module.exports = { PREUVES, DEFAITES, confianceDe, niveauDe, jugeable, prochaineDe, defaiteDe, reviserAppris };
