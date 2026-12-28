// AstraBlocker — accélérateur (chargé par le service de fond).
// 1. avance.js : la page suivante est demandée dès que la souris s'arrête sur un lien du même site.
// 2. calme.js : les animations que personne ne voit s'arrêtent.
// Ici : les sites à laisser tranquilles. Une page demandée est une page vue par le site ; on n'insiste pas chez qui n'en veut pas.
'use strict';
// Un site qui refuse ces demandes, ou chez qui elles ne servent jamais, n'en reçoit plus pendant une semaine.
const VITE_OUBLI = 7 * 86400000, VITE_VAIN = 25, VITE_REFUS = new Set([401, 403, 405, 429, 503]);
const evites = (evite, t) => Object.entries(evite || {}).filter(([, d]) => t - d < VITE_OUBLI).sort((a, b) => b[1] - a[1]).slice(0, 200);
const suiviVite = () => {
  const sites = new Map(), demandes = new Map();
  const borner = (m, n) => { if (m.size > n) m.delete(m.keys().next().value); };
  return {
    // Rend vrai quand le site doit être laissé tranquille.
    envoi(id, site, url, prepare) {
      const s = sites.get(site);
      if (!prepare) { if (s && s.urls.includes(url)) sites.delete(site); return false; } // page préparée, puis ouverte : utile
      demandes.set(id, site); borner(demandes, 100);
      const v = s || { n: 0, urls: [] };
      v.n++; v.urls = [...v.urls, url].slice(-6);
      sites.set(site, v); borner(sites, 100);
      return v.n >= VITE_VAIN;
    },
    reponse(id, statut) { const oui = demandes.has(id) && VITE_REFUS.has(statut); demandes.delete(id); return oui; },
  };
};
if (typeof module === 'object') module.exports = { evites, suiviVite, VITE_VAIN, VITE_OUBLI };
