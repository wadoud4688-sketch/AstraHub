// AstraBlocker — réparations à distance (chargé par le service de fond).
// Quand un site change et qu'une méthode casse, attendre une nouvelle version d'AstraHub peut prendre des jours. AstraBlocker
// lit donc un petit fichier public d'AstraHub (GitHub), au plus toutes les six heures. Ce sont des réglages, jamais du code :
// chaque valeur est vérifiée ici, tout ce qui sort du format prévu est jeté, et rien n'est envoyé.
// Pouvoirs du fichier, et rien d'autre : couper un module qui casse un site, traiter un site en douceur, laisser passer ou
// bloquer un domaine, masquer ou remontrer un élément, donner à YouTube de nouvelles marques et de nouveaux noms de pub.
// Le fichier doit être signé : sans la clé privée, qui ne quitte pas l'ordinateur de l'auteur, personne ne peut en écrire un que
// l'extension accepte, même en ayant la main sur la page GitHub. Un ancien fichier, pourtant bien signé, est refusé aussi (« n »).
// Pour signer : tools/AstraBlockerYouTube/signer.cjs.
'use strict';
const REPARATIONS_URL = 'https://raw.githubusercontent.com/wadoud4688-sketch/AstraHub/main/astrablocker/reparations.json';
const MODULES = ['chasseur', 'masques', 'cookies', 'sponsors', 'twitch', 'bouclier', 'avancees', 'pannes', 'vitesse', 'av1'];
const REP_HOTE = /^(?=.{4,253}$)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{1,62}$/;
// Sélecteur simple : pas d'accolade, de virgule de règle, de commentaire ni d'adresse, qui permettraient d'écrire autre chose que « masquer ».
const REP_SEL = /^[^{}<>;@\\]{2,300}$/;
// Clés publiques acceptées (ECDSA P-256). Changer de clé : ajouter la nouvelle, puis retirer l'ancienne à la version suivante.
const CLES_REPARATIONS = [{ id: 'fc0a9c76', x: 'BMPeSwgPyEWnZ2jO07wVfWYADHcw3WXMr1aK_32wbfE', y: '7iz5AN1u-vWzDaFzkUjghUpLlu0W_x41YkuukgCC06A' }];
const REP_SIG = /^[A-Za-z0-9_-]{86}$/;
// Texte signé : le document sans sa signature, noms rangés par ordre. L'écriture (espaces, retours, ordre) ne compte pas, tout le reste si.
const canonique = (x) => (Array.isArray(x) ? `[${x.map(canonique).join(',')}]`
  : x && typeof x === 'object' ? `{${Object.keys(x).sort().map((k) => `${JSON.stringify(k)}:${canonique(x[k])}`).join(',')}}` : JSON.stringify(x));
const aSigner = ({ sig, ...reste }) => new TextEncoder().encode(`AstraBlocker/reparations/1\n${canonique(reste)}`);
// Nom de la clé qui a signé, ou ''.
const signataire = async (o) => {
  if (!o || typeof o !== 'object' || Array.isArray(o) || typeof o.sig !== 'string' || !REP_SIG.test(o.sig)) return '';
  const sig = Uint8Array.from(atob(o.sig.replace(/-/g, '+').replace(/_/g, '/')), (c) => c.charCodeAt(0)), texte = aSigner(o);
  for (const { id, x, y } of CLES_REPARATIONS) {
    const cle = await crypto.subtle.importKey('jwk', { kty: 'EC', crv: 'P-256', x, y }, { name: 'ECDSA', namedCurve: 'P-256' }, false, ['verify']);
    if (await crypto.subtle.verify({ name: 'ECDSA', hash: 'SHA-256' }, cle, sig, texte)) return id;
  }
  return '';
};
const versionAuMoins = (v, min) => {
  const a = String(v).split('.').map(Number), b = String(min).split('.').map(Number);
  for (let i = 0; i < Math.max(a.length, b.length); i++) if ((a[i] || 0) !== (b[i] || 0)) return (a[i] || 0) > (b[i] || 0);
  return true;
};
const validerReparations = (o, version, retirerExpirees = false) => {
  if (!o || typeof o !== 'object' || Array.isArray(o) || o.v !== 1) return null;
  const objet = x => x !== null && typeof x === 'object' && !Array.isArray(x);
  for (const k of ['coupe', 'doux', 'laisser', 'bloquer']) if (k in o && !Array.isArray(o[k])) return null;
  for (const k of ['masquer', 'montrer', 'youtube']) if (k in o && !objet(o[k])) return null;
  for (const k of ['marques', 'badges', 'cles']) if (o.youtube && k in o.youtube && !Array.isArray(o.youtube[k])) return null;
  for (const k of ['min', 'max']) if (k in o && (typeof o[k] !== 'string' || !/^\d+(\.\d+){0,3}$/.test(o[k]))) return null;
  if (o.min && (!versionAuMoins(version, o.min) || (o.max && !versionAuMoins(o.max, o.min)))) return null;
  // max est inclusif. Seul un document valide mais périmé peut demander ce retrait.
  if (o.max && !versionAuMoins(o.max, version)) return retirerExpirees ? validerReparations({ v: 1 }, version) : null;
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
    ...(o.max ? { max: o.max } : {}),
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
if (typeof module === 'object') module.exports = { validerReparations, versionAuMoins, signataire, aSigner, canonique, CLES_REPARATIONS };
