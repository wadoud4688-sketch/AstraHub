// AstraBlocker — réparations à distance (chargé par le service de fond).
// Quand un site change et qu'une méthode casse, attendre une nouvelle version d'AstraHub peut prendre des jours. AstraBlocker
// lit donc un petit fichier public d'AstraHub (GitHub), au plus toutes les six heures. Ce sont des réglages, jamais du code :
// chaque valeur est vérifiée ici, tout ce qui sort du format prévu est jeté, et rien n'est envoyé.
// Pouvoirs du fichier, et rien d'autre : couper un module qui casse un site, traiter un site en douceur, laisser passer ou
// bloquer un domaine, masquer ou remontrer un élément, donner à YouTube de nouvelles marques et de nouveaux noms de pub.
'use strict';
const REPARATIONS_URL = 'https://raw.githubusercontent.com/wadoud4688-sketch/AstraHub/main/astrablocker/reparations.json';
const MODULES = ['chasseur', 'masques', 'cookies', 'sponsors', 'twitch', 'bouclier', 'avancees', 'pannes'];
const REP_HOTE = /^(?=.{4,253}$)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{1,62}$/;
// Sélecteur simple : pas d'accolade, de virgule de règle, de commentaire ni d'adresse, qui permettraient d'écrire autre chose que « masquer ».
const REP_SEL = /^[^{}<>;@\\]{2,300}$/;
const versionAuMoins = (v, min) => {
  const a = String(v).split('.').map(Number), b = String(min).split('.').map(Number);
  for (let i = 0; i < Math.max(a.length, b.length); i++) if ((a[i] || 0) !== (b[i] || 0)) return (a[i] || 0) > (b[i] || 0);
  return true;
};
const validerReparations = (o, version) => {
  if (!o || typeof o !== 'object' || Array.isArray(o) || o.v !== 1) return null;
  if (o.min && !(/^\d+(\.\d+){0,3}$/.test(o.min) && versionAuMoins(version, o.min))) return null; // écrit pour une version plus récente
  if (o.max && !(/^\d+(\.\d+){0,3}$/.test(o.max) && versionAuMoins(o.max, version))) return null; // déjà réparé dans cette version
  const liste = (l, bon, max) => (Array.isArray(l) ? [...new Set(l.filter((x) => typeof x === 'string' && bon(x)))].slice(0, max) : []);
  const hotes = (l, max) => liste(l, (x) => REP_HOTE.test(x), max);
  const parSite = (m) => {
    const r = {};
    if (m && typeof m === 'object' && !Array.isArray(m)) for (const [h, l] of Object.entries(m).slice(0, 200)) {
      const s = REP_HOTE.test(h) ? liste(l, (x) => REP_SEL.test(x) && !/\/\*|url\s*\(/i.test(x), 50) : [];
      if (s.length) r[h] = s;
    }
    return r;
  };
  const yt = o.youtube && typeof o.youtube === 'object' ? o.youtube : {};
  return {
    n: Number.isSafeInteger(o.n) ? o.n : 0,
    coupe: liste(o.coupe, (x) => MODULES.includes(x), MODULES.length),
    doux: hotes(o.doux, 200), laisser: hotes(o.laisser, 500), bloquer: hotes(o.bloquer, 500),
    masquer: parSite(o.masquer), montrer: parSite(o.montrer),
    youtube: {
      marques: liste(yt.marques, (x) => /^(?:[A-Za-z0-9_-]{2,64}|@[a-z]{2,16})$/.test(x), 12),
      badges: liste(yt.badges, (x) => x.trim() && x.length <= 24, 24),
      cles: liste(yt.cles, (x) => /^[a-zA-Z][a-zA-Z0-9]{1,60}Renderer$/.test(x), 24),
    },
  };
};
if (typeof module === 'object') module.exports = { validerReparations, versionAuMoins };
