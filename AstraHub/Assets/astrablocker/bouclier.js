// AstraBlocker — bouclier anti-arnaque (chargé par le service de fond).
// Avant d'ouvrir une page, son nom est comparé à celui des marques connues (imitations.js), puis cherché dans une liste publique d'arnaques, de faux sites et de virus (HaGeZi, plus de
// 800 000 noms, lue chaque jour). La recherche se fait ici, dans l'ordinateur : aucune adresse visitée ne sort du navigateur.
// Seule l'adresse de la page est regardée, jamais ce qu'elle charge : aucune page n'est ralentie. La liste est rangée en petits
// tiroirs ; un seul est ouvert par recherche et rien ne reste en mémoire.
'use strict';
const ARNAQUES = [
  { url: 'https://raw.githubusercontent.com/hagezi/dns-blocklists/main/wildcard/tif-onlydomains.txt', secours: 'https://gitlab.com/hagezi/mirror/-/raw/main/dns-blocklists/wildcard/tif-onlydomains.txt', min: 300000 },
  { url: 'https://raw.githubusercontent.com/hagezi/dns-blocklists/main/wildcard/fake-onlydomains.txt', secours: 'https://gitlab.com/hagezi/mirror/-/raw/main/dns-blocklists/wildcard/fake-onlydomains.txt', min: 3000 },
];
const TIROIRS = 1024;
// Code de 53 bits d'un nom : deux noms différents ne tombent jamais sur le même en pratique.
const code53 = (s) => {
  let a = 0xdeadbeef, b = 0x41c6ce57;
  for (let i = 0; i < s.length; i++) { const c = s.charCodeAt(i); a = Math.imul(a ^ c, 2654435761); b = Math.imul(b ^ c, 1597334677); }
  a = Math.imul(a ^ (a >>> 16), 2246822507) ^ Math.imul(b ^ (b >>> 13), 3266489909);
  b = Math.imul(b ^ (b >>> 16), 2246822507) ^ Math.imul(a ^ (a >>> 13), 3266489909);
  return 4294967296 * (2097151 & b) + (a >>> 0);
};
// Hébergeurs et services où chacun a sa page : le nom entier n'est jamais condamné, seulement une page précise.
const COMMUNS = new Set(['github.io', 'gitlab.io', 'pages.dev', 'workers.dev', 'web.app', 'firebaseapp.com', 'netlify.app', 'vercel.app', 'herokuapp.com',
  'blogspot.com', 'wordpress.com', 'cloudfront.net', 'amazonaws.com', 'azurewebsites.net', 'windows.net', 'weebly.com', 'wixsite.com', 'webflow.io',
  'framer.app', 'myshopify.com', 'google.com', 'github.com', 'githubusercontent.com', 'youtube.com', 'microsoft.com', 'live.com', 'apple.com', 'icloud.com',
  'facebook.com', 'instagram.com', 'twitter.com', 'x.com', 'discord.com', 'discord.gg', 'telegram.org', 't.me', 'dropbox.com', 'wikipedia.org', 'archive.org',
  'sourceforge.net', 'mediafire.com', 'mega.nz', 'bit.ly', 'tinyurl.com', 't.co', 'cutt.ly', 'is.gd', 'rebrand.ly', 'cloudflare.com', 'steampowered.com',
  'steamcommunity.com', 'amazon.com', 'amazon.fr', 'paypal.com', 'gouv.fr', 'orange.fr', 'free.fr', 'sfr.fr', 'laposte.net',
  'mybluehost.me', 'temporary.site', 'plesk.page', 'cpanel.site', 'website3.me', 'eu.cc', 'us.cc', 'ccwu.cc', 'cc.cd', 'sa.com', 'duckdns.org', 'no-ip.org', 'ddns.net',
  'dynssl.com', 'otzo.com', 'ourhobby.com', 'lflinkup.com', 'mrbasic.com', 'onedumb.com', 'fartit.com', 'meusitehostgator.com.br', 'r2.dev', 'b-cdn.net']);
// Vrai nom d'une marque placé au début d'un autre nom de site (« www.paypal.com.compte-client.xyz ») : personne ne le fait de bonne foi.
const MARQUES_COPIEES = ['paypal.com', 'amazon.fr', 'amazon.com', 'apple.com', 'icloud.com', 'microsoft.com', 'google.com', 'facebook.com', 'instagram.com', 'netflix.com',
  'steampowered.com', 'steamcommunity.com', 'epicgames.com', 'discord.com', 'roblox.com', 'impots.gouv.fr', 'ameli.fr', 'antai.gouv.fr', 'service-public.fr', 'ants.gouv.fr',
  'caf.fr', 'laposte.fr', 'colissimo.fr', 'chronopost.fr', 'mondialrelay.fr', 'leboncoin.fr', 'vinted.fr', 'orange.fr', 'free.fr', 'sfr.fr', 'bouyguestelecom.fr', 'edf.fr',
  'credit-agricole.fr', 'creditmutuel.fr', 'labanquepostale.fr', 'boursorama.com', 'boursobank.com', 'societegenerale.fr', 'bnpparibas', 'caisse-epargne.fr', 'banquepopulaire.fr', 'lcl.fr',
  'binance.com', 'coinbase.com'];
const marqueCopiee = (hote, site) => {
  const devant = hote === site || !hote.endsWith('.' + site) ? '' : '.' + hote.slice(0, -site.length - 1) + '.';
  return (devant && MARQUES_COPIEES.find((m) => m.includes('.') && devant.includes('.' + m + '.'))) || '';
};
const nomDe = (x) => {
  x = x.trim().toLowerCase();
  return x && x[0] !== '#' && x.length < 254 && x.includes('.') && /^[a-z0-9._-]+$/.test(x) && !COMMUNS.has(x) ? x : '';
};
// Les listes sont lues au fil de leur arrivée et chaque nom devient aussitôt son code : ni le texte ni les noms ne restent en
// mémoire. Un essai raté (coupure, page d'erreur) est oublié et la copie de secours reprend au même endroit.
const recueil = () => {
  let codes = new Float64Array(1 << 20), n = 0;
  const ajouter = (ligne) => {
    const x = nomDe(ligne);
    if (!x) return;
    if (n === codes.length) { const plus = new Float64Array(n * 2); plus.set(codes); codes = plus; }
    codes[n++] = code53(x);
  };
  return {
    get n() { return n; },
    codes: () => codes.subarray(0, n),
    async lire(flux) {
      const debut = n, lecteur = flux.getReader(), texte = new TextDecoder();
      let reste = '', taille = 0;
      try {
        for (;;) {
          const { done, value } = await lecteur.read();
          await souffler();
          reste += done ? texte.decode() : texte.decode(value, { stream: true });
          if (!taille && /^\s*</.test(reste)) throw new Error('page au lieu d’une liste');
          taille += done ? 0 : value.length;
          if (taille > 6e7) throw new Error('liste trop grande');
          let i = 0;
          for (let j; (j = reste.indexOf('\n', i)) >= 0; i = j + 1) ajouter(reste.slice(i, j));
          reste = reste.slice(i);
          if (done) { ajouter(reste); return n - debut; }
        }
      } catch (e) { n = debut; lecteur.cancel().catch(() => {}); throw e; }
    },
  };
};
// Chaque code va d'abord dans son tiroir, et chaque tiroir est trié à part : jamais 800 000 codes triés d'un seul coup.
const rangerTiroirs = async (codes) => {
  const combien = new Uint32Array(TIROIRS), place = new Uint32Array(TIROIRS);
  for (let i = 0; i < codes.length; i++) { combien[codes[i] % TIROIRS]++; if (!(i % 20000)) await souffler(); }
  const t = Array.from(combien, (k) => new Float64Array(k));
  for (let i = 0; i < codes.length; i++) { const q = codes[i] % TIROIRS; t[q][place[q]++] = codes[i]; if (!(i % 20000)) await souffler(); }
  for (let q = 0; q < TIROIRS; q++) {
    const l = t[q].sort();
    let n = 0;
    for (let i = 0; i < l.length; i++) if (!n || l[i] !== l[n - 1]) l[n++] = l[i]; // un nom présent deux fois n'est gardé qu'une
    if (n < l.length) t[q] = l.slice(0, n);
    if (!(q % 16)) await souffler();
  }
  return t;
};
const dansTiroir = (t, c) => {
  let a = 0, b = t.length - 1;
  while (a <= b) { const m = (a + b) >> 1; if (t[m] === c) return true; if (t[m] < c) a = m + 1; else b = m - 1; }
  return false;
};
// Noms à chercher : l'hôte puis ses parents, sans jamais remonter à un hébergeur commun ni à l'extension (.fr, .co.uk).
const parentsDe = (hote) => {
  const p = hote.replace(/^www\./, '').split('.'), r = [];
  for (let i = 0; i < p.length - 1 && r.length < 6; i++) {
    const n = p.slice(i).join('.');
    if (COMMUNS.has(n) || astraSites.niveaux(p.slice(i)) >= p.length - i) break;
    r.push(n);
  }
  return r;
};

// ───────── Rangement (base du navigateur) ─────────
let baseOuverte = null;
const base = () => (baseOuverte || (baseOuverte = new Promise((ok, non) => {
  const d = indexedDB.open('astra', 1);
  d.onupgradeneeded = () => { for (const n of ['arnaques', 'avancees']) if (!d.result.objectStoreNames.contains(n)) d.result.createObjectStore(n); };
  d.onsuccess = () => { d.result.onclose = () => { baseOuverte = null; }; ok(d.result); };
  d.onerror = () => { baseOuverte = null; non(d.error); };
})));
const lireBase = async (magasin, cles) => {
  const b = await base();
  return new Promise((ok, non) => {
    const s = b.transaction(magasin).objectStore(magasin), r = [];
    let n = cles.length;
    if (!n) ok(r);
    cles.forEach((k, i) => { const d = s.get(k); d.onsuccess = () => { r[i] = d.result; if (!--n) ok(r); }; d.onerror = () => non(d.error); });
  });
};
// Tout est remplacé d'un coup : une coupure au milieu garde l'ancienne version.
const ecrireBase = async (magasin, paires) => {
  const b = await base();
  return new Promise((ok, non) => {
    const t = b.transaction(magasin, 'readwrite'), s = t.objectStore(magasin);
    s.clear();
    for (const [k, v] of paires) s.put(v, k);
    t.oncomplete = () => ok();
    t.onerror = t.onabort = () => non(t.error);
  });
};
// null, ou { genre, marque, vrai } : « liste » (connu), « copie » (vraie adresse placée devant un autre nom), sinon le genre d'imitation (imitations.js).
const estArnaque = async (hote, site) => {
  if (!hote || !hote.includes('.') || /^[\d.]+$/.test(hote)) return null;
  const copie = marqueCopiee(hote, site);
  if (copie) return { genre: 'copie', vrai: copie };
  const faux = imitation(hote);
  if (faux) return faux;
  const codes = parentsDe(hote).map(code53);
  const t = await lireBase('arnaques', codes.map((c) => c % TIROIRS));
  return codes.some((c, i) => t[i] && dansTiroir(t[i], c)) ? { genre: 'liste' } : null;
};
if (typeof module === 'object') module.exports = { code53, rangerTiroirs, dansTiroir, parentsDe, marqueCopiee, nomDe, recueil, COMMUNS, TIROIRS };
