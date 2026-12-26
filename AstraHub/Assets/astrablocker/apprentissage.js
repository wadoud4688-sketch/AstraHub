// AstraBlocker — reconnaître un pisteur à ce qu'il fait (chargé par le service de fond).
// Aucune liste ne connaît tous les domaines : ici, un serveur est jugé sur sa conduite. Un pisteur reçoit de sites
// différents un identifiant (cookie ou paramètre) et ne rend jamais rien de visible : pixel d'un point, réponse vide.
// Vu ainsi sur trois sites sans rapport, il est bloqué partout. Un serveur qui livre une seule fois quelque chose d'utile
// (vraie image, police, style, vidéo, cadre, données) n'est jamais appris. Rien ne sort du navigateur.
'use strict';
const PISTE_SITES = 3, PISTE_MAX = 2000, PISTE_OUBLI = 60 * 86400000;
// Cookies techniques posés par les hébergeurs et les protections anti-robot : ils ne suivent personne d'un site à l'autre.
const COOKIE_TECH = /^(__cf|_cf|cf_|awsalb|awselb|arraffinity|incap_|visid_incap|nlbi_|datadome|ak_bmsc|bm_|_abck|akaalb|phpsessid|jsessionid|csrf|xsrf|laravel|session)/i;
const estIdentifiant = (v) => {
  v = String(v || '');
  return v.length >= 12 && v.length < 600 && /\d/.test(v) && !/^\d{1,13}(\.\d+)?$/.test(v) && !/^https?[:%]/i.test(v) && new Set(v).size >= 8;
};
const cookieSuit = (texte) => String(texte || '').split(/;\s*/).some((c) => {
  const i = c.indexOf('=');
  return i > 0 && !COOKIE_TECH.test(c.slice(0, i).trim()) && estIdentifiant(c.slice(i + 1));
});
const adresseSuit = (url) => {
  try { for (const [k, v] of new URL(url).searchParams) if (/id$|^id|uid|user|visitor|client|device|session|finger|^u$|^cid|^tid|^vid/i.test(k) && estIdentifiant(v)) return true; } catch (_) { /* adresse illisible */ }
  return false;
};
// d : réponse vue par le navigateur ; envoye : cookies partis avec la demande. 'utile', 'piste' ou '' (on ne sait pas).
const jugerReponse = (d, envoye) => {
  if (d.method === 'OPTIONS' || d.statusCode >= 300 || d.statusCode < 200) return '';
  let taille = -1, pose = '', genre = '';
  for (const h of d.responseHeaders || []) {
    const n = h.name.toLowerCase();
    if (n === 'content-length') taille = Number(h.value);
    else if (n === 'content-type') genre = String(h.value).toLowerCase();
    else if (n === 'set-cookie') pose += (pose ? '; ' : '') + String(h.value).split(';')[0];
  }
  const vide = d.statusCode === 204 || taille === 0;
  if (/^(stylesheet|font|media|sub_frame|object|websocket)$/.test(d.type)) return vide ? '' : 'utile';
  if (d.type === 'image' && !vide && (taille > 1500 || /svg/.test(genre))) return 'utile';
  if (d.type === 'xmlhttprequest' && taille > 1500) return 'utile';
  const muet = vide || d.type === 'ping' || (d.type === 'image' && taille > 0 && taille <= 200);
  return muet && (cookieSuit(envoye) || cookieSuit(pose) || adresseSuit(d.url)) ? 'piste' : '';
};
// Note une observation ; renvoie vrai quand le serveur vient d'être vu sur assez de sites.
const noterPiste = (pistes, hote, site, avis, t) => {
  const v = pistes[hote] || (pistes[hote] = { s: [], u: 0, t });
  v.t = t;
  if (avis === 'utile') { v.u = 1; v.s = []; return false; }
  if (v.u || v.s.includes(site)) return false;
  v.s.push(site);
  return v.s.length >= PISTE_SITES;
};
const elaguerPistes = (pistes, t) => {
  for (const [h, v] of Object.entries(pistes)) if (t - v.t > PISTE_OUBLI) delete pistes[h];
  const k = Object.keys(pistes);
  if (k.length > PISTE_MAX) k.sort((a, b) => pistes[a].t - pistes[b].t).slice(0, k.length - PISTE_MAX).forEach((h) => delete pistes[h]);
  return pistes;
};
if (typeof module === 'object') module.exports = { jugerReponse, noterPiste, elaguerPistes, estIdentifiant };
