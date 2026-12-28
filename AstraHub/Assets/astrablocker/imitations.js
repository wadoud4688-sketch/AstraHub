// AstraBlocker — faux noms de sites (chargé par le service de fond).
// Une liste d'arnaques a toujours un temps de retard : un faux site vit quelques jours. Le nom lui-même est donc regardé, avant
// d'ouvrir la page : « paypa1.com », « rnicrosoft.com », une lettre d'un autre alphabet, ou une marque collée à des mots d'arnaque
// (« ameli-remboursement.info »). C'est un calcul sur l'adresse, sans attente et sans rien envoyer.
// Dans le doute, rien n'est dit : un mot courant (orange, free, apple…) n'est jamais jugé seul.
'use strict';
// Nom affiché, vrai site, écritures reconnues, prudence. SIGLE : reconnu seulement entier et à côté d'un mot d'arnaque fort.
// COURANT : aussi un mot anglais, il lui faut un mot d'arnaque français. RESERVE : aucun vrai site n'accole ce nom à autre chose,
// un seul mot suspect suffit. Sinon (marques à sites de fans : Netflix, Discord…), un mot fort ou deux faibles.
const SIGLE = 1, COURANT = 2, RESERVE = 3;
const MARQUES = [
  ['PayPal', 'paypal.com', 'paypal', RESERVE], ['Amazon', 'amazon.com', 'amazon'], ['Microsoft', 'microsoft.com', 'microsoft microsoft365 office365'], ['Netflix', 'netflix.com', 'netflix'],
  ['Google', 'google.com', 'google'], ['Facebook', 'facebook.com', 'facebook'], ['Instagram', 'instagram.com', 'instagram'], ['WhatsApp', 'whatsapp.com', 'whatsapp', RESERVE],
  ['iCloud', 'icloud.com', 'icloud', RESERVE], ['Steam', 'steampowered.com', 'steamcommunity steampowered'], ['Discord', 'discord.com', 'discord'],
  ['Epic Games', 'epicgames.com', 'epicgames epic-games'], ['Roblox', 'roblox.com', 'roblox'], ['Binance', 'binance.com', 'binance', RESERVE], ['Coinbase', 'coinbase.com', 'coinbase', RESERVE],
  ['MetaMask', 'metamask.io', 'metamask', RESERVE], ['Revolut', 'revolut.com', 'revolut'], ['Ameli', 'ameli.fr', 'ameli'], ['Antai', 'antai.gouv.fr', 'antai', RESERVE],
  ['La Poste', 'laposte.fr', 'laposte la-poste', RESERVE], ['Colissimo', 'laposte.fr', 'colissimo', RESERVE], ['Chronopost', 'chronopost.fr', 'chronopost', RESERVE],
  ['Mondial Relay', 'mondialrelay.fr', 'mondialrelay mondial-relay', RESERVE], ['Leboncoin', 'leboncoin.fr', 'leboncoin', RESERVE], ['Vinted', 'vinted.fr', 'vinted', RESERVE],
  ['Bouygues Telecom', 'bouyguestelecom.fr', 'bouyguestelecom bouygues-telecom'], ['Crédit Agricole', 'credit-agricole.fr', 'creditagricole credit-agricole'],
  ['Crédit Mutuel', 'creditmutuel.fr', 'creditmutuel credit-mutuel'], ['La Banque Postale', 'labanquepostale.fr', 'labanquepostale banquepostale banque-postale'],
  ['BoursoBank', 'boursobank.com', 'boursobank boursorama'], ['Société Générale', 'societegenerale.fr', 'societegenerale societe-generale'],
  ['BNP Paribas', 'bnpparibas.fr', 'bnpparibas bnp-paribas bnpparibasfortis'], ['Caisse d\'Épargne', 'caisse-epargne.fr', 'caisseepargne caisse-epargne'],
  ['Banque Populaire', 'banquepopulaire.fr', 'banquepopulaire banque-populaire'], ['bpost', 'bpost.be', 'bpost', RESERVE], ['itsme', 'itsme-id.com', 'itsme', RESERVE],
  ['Belfius', 'belfius.be', 'belfius'], ['Proximus', 'proximus.be', 'proximus'],
  ['Apple', 'apple.com', 'appleid apple-id', RESERVE], ['Apple', 'apple.com', 'apple', COURANT], ['Orange', 'orange.fr', 'orange', COURANT], ['SFR', 'sfr.fr', 'sfr', SIGLE], ['Free', 'free.fr', 'free', COURANT], ['EDF', 'edf.fr', 'edf', SIGLE],
  ['DHL', 'dhl.com', 'dhl', SIGLE], ['DPD', 'dpd.com', 'dpd', SIGLE], ['UPS', 'ups.com', 'ups', COURANT], ['LCL', 'lcl.fr', 'lcl', SIGLE], ['Steam', 'steampowered.com', 'steam', SIGLE],
  ['KBC', 'kbc.be', 'kbc', SIGLE], ['la CAF', 'caf.fr', 'caf', SIGLE], ['Impôts', 'impots.gouv.fr', 'impots', SIGLE],
].map(([nom, vrai, mots, niveau = 0]) => ({ nom, vrai, mots: mots.split(' '), niveau, court: niveau === SIGLE || niveau === COURANT }));
// Vrais sites dont le nom contient une marque et un mot surveillé.
const OFFICIELS = new Set(['itsme-id.com', 'microsoftonline.com', 'paypal-communication.com', 'laposte.net', 'laposte.fr', 'lapostemobile.fr', 'orange-business.com', 'bnpparibas.com',
  'bnpparibasfortis.be', 'service-public.fr', 'steampowered.com', 'steamcommunity.com', 'steamgames.com', 'discordapp.com', 'discordstatus.com', 'apple.com', 'icloud.com', 'amazonaws.com',
  'paypal.com', 'paypalobjects.com', 'google.com', 'facebook.com', 'instagram.com', 'binance.com', 'coinbase.com']);
// Mots d'arnaque. Forts : on y demande un compte, un paiement ou un colis. Faibles : ne comptent qu'à deux, ou avec un fort.
const FORTS = new Set(('login signin logon verify verification verif verified secure securite security securise auth authentication authentification connexion connecter identification '
  + 'unlock unlocked suspended suspension limited locked billing payment payments paiement refund refunds remboursement remboursements rembourser reglement regularisation regulariser '
  + 'impaye impayes facture factures invoice abonnement renouvellement renouveler reactivation reactiver renew colis livraison livraisons delivery parcel package douane customs redelivery '
  + 'relivraison amende amendes contravention infraction vitale cartevitale airdrop giveaway nitro claim recovery recover restore confirm confirmation confirmer validation valider validate '
  + 'update updates kyc wallet walletconnect password motdepasse resolution dispute litige accounts account comptes compte helpdesk betaling verzending pakket levering aanmelden inloggen rekening bevestig verificatie').split(' '));
const FAIBLES = new Set(('support service services client clients clientele customer customers help helpcenter center centre assistance aide suivi track tracking '
  + 'alert alerts alerte alertes info infos information notification notifications notice id ids user users espace portail portal online web app my mon ma mes votre your mobile gift gifts cadeau bonus '
  + 'reward rewards promo official officiel sav contact case ticket team access acces manage page pages pay new nouveau dossier demande action required document documents assurance maladie cpam sante pago').split(' '));
const FRANCAIS = new Set(('securite authentification connexion paiement remboursement remboursements rembourser reglement regularisation regulariser impaye impayes facture factures '
  + 'abonnement renouvellement renouveler reactivation reactiver colis livraison livraisons relivraison validation valider litige compte comptes').split(' '));
const NEUTRES = new Set('carte www fr be com net org eu uk us de nl es it ca ch lu en le la les the de du des et and of on in for to your'.split(' '));
// Extensions presque gratuites, où une marque connue n'a jamais son site.
const LOUCHES = new Set(['xyz', 'top', 'cyou', 'icu', 'sbs', 'cfd', 'click', 'buzz', 'rest', 'lat', 'bond', 'quest', 'monster', 'hair', 'beauty', 'autos', 'boats', 'mom', 'lol', 'pics', 'cam', 'support', 'help', 'tk', 'ml', 'ga', 'cf', 'gq', 'live', 'vip', 'win', 'run']);
// Hébergeurs gratuits : c'est ce qui précède qui est le nom du site.
const GRATUITS = /\.(?:github\.io|gitlab\.io|pages\.dev|workers\.dev|web\.app|firebaseapp\.com|netlify\.app|vercel\.app|herokuapp\.com|onrender\.com|weebly\.com|wixsite\.com|webflow\.io|framer\.app|blogspot\.com|wordpress\.com|azurewebsites\.net|glitch\.me|duckdns\.org|r2\.dev)$/;

// ───────── Lettres qui se ressemblent ─────────
const SOSIES = new Map(Object.entries({ а: 'a', ɑ: 'a', α: 'a', ь: 'b', ƅ: 'b', с: 'c', ϲ: 'c', ԁ: 'd', ɗ: 'd', е: 'e', ҽ: 'e', є: 'e', ε: 'e', ɡ: 'g', ց: 'g', һ: 'h', հ: 'h', і: 'i', ı: 'i', ι: 'i', ɩ: 'i', ј: 'j', κ: 'k', к: 'k', ӏ: 'l', ł: 'l', ⅼ: 'l',
  ո: 'n', п: 'n', η: 'n', м: 'm', о: 'o', ο: 'o', օ: 'o', ø: 'o', σ: 'o', р: 'p', ρ: 'p', ԛ: 'q', г: 'r', ѕ: 's', т: 't', τ: 't', ц: 'u', υ: 'u', ս: 'u', ν: 'v', ѵ: 'v', ѡ: 'w', ω: 'w', ԝ: 'w', х: 'x', χ: 'x', у: 'y', γ: 'y', ᴢ: 'z' }));
// Nom international (« xn--… ») rendu à ses vraies lettres (RFC 3492) ; '' s'il est mal formé.
const lireXn = (e) => {
  if (!e.startsWith('xn--')) return e;
  const s = e.slice(4), k = s.lastIndexOf('-'), r = k > 0 ? [...s.slice(0, k)] : [];
  let n = 128, i = 0, biais = 72, p = k > 0 ? k + 1 : 0;
  while (p < s.length) {
    const avant = i;
    for (let w = 1, b = 36; ; b += 36) {
      const c = p < s.length ? s.charCodeAt(p++) : 0, d = c >= 97 && c <= 122 ? c - 97 : c >= 48 && c <= 57 ? c - 22 : -1;
      if (d < 0) return '';
      i += d * w;
      const t = Math.min(26, Math.max(1, b - biais));
      if (d < t) break;
      w *= 36 - t;
      if (w > 2 ** 31) return '';
    }
    const l = r.length + 1;
    let delta = Math.floor((i - avant) / (avant ? 2 : 700));
    delta += Math.floor(delta / l);
    let q = 0;
    for (; delta > 455; q += 36) delta = Math.floor(delta / 35);
    biais = q + Math.floor(36 * delta / (delta + 38));
    n += Math.floor(i / l); i %= l;
    if (n > 0x10ffff) return '';
    r.splice(i++, 0, String.fromCodePoint(n));
  }
  return r.join('');
};
const sansSosies = (x) => [...x.normalize('NFKD').replace(/[\u0300-\u036f]/g, '')].map((c) => SOSIES.get(c) || c).join('');
// Forme commune à tout ce qui se lit pareil : les chiffres et « i » valent la lettre qu'ils imitent.
const forme = (x) => x.replace(/rn/g, 'm').replace(/vv/g, 'w').replace(/0/g, 'o').replace(/[1i|]/g, 'l').replace(/3/g, 'e').replace(/4/g, 'a').replace(/5/g, 's').replace(/8/g, 'b');
for (const m of MARQUES) m.formes = m.mots.map(forme);

const VOISINS = new Set(['instagrab']); // vrais outils au nom proche
// À une faute de frappe près. Nom long : une lettre changée, ajoutée, oubliée ou deux voisines échangées ; nom plus court, où d'autres
// vrais mots sont proches : seulement une lettre doublée ou deux voisines échangées.
const proche = (a, b) => {
  if (Math.abs(a.length - b.length) > 1 || b.length < 6) return false;
  let i = 0;
  while (i < b.length && a[i] === b[i]) i++;
  if (a.length === b.length) return (a[i] === b[i + 1] && a[i + 1] === b[i] && a.slice(i + 2) === b.slice(i + 2)) || (b.length > 8 && a.slice(i + 1) === b.slice(i + 1));
  if (a.length > b.length) return a.slice(i + 1) === b.slice(i) && (b.length > 8 || a[i] === b[i - 1]);
  return b.length > 8 && a.slice(i) === b.slice(i + 1);
};
// Partie du nom choisie par celui qui a créé le site, et ce qui suit.
const nomPropre = (hote) => {
  const g = GRATUITS.exec(hote);
  if (g) return { nom: hote.slice(0, g.index).split('.').pop(), fin: g[0].slice(1), site: hote.slice(0, g.index).split('.').pop() + g[0], gratuit: true };
  const p = hote.split('.'), double = p.length > 2 && p[p.length - 1].length === 2 && /^(?:co|com|org|net|gov|gouv|gob|edu|ac|asso|nom|ne|or|go|gen|info)$/.test(p[p.length - 2]);
  const i = Math.max(0, p.length - (double ? 3 : 2));
  return { nom: p[i], fin: p.slice(i + 1).join('.'), site: p.slice(i).join('.'), gratuit: false };
};
const estMot = (t) => FORTS.has(t) || FAIBLES.has(t) || NEUTRES.has(t) || /\d/.test(t) || t.length < 2;
// Reste d'un mot collé (« paypalsecurelogin ») entièrement fait de mots connus : liste de ces mots, ou null.
const decouper = (x) => {
  if (!x) return [];
  for (let n = Math.min(16, x.length); n > 2; n--) {
    const t = x.slice(0, n);
    if (!FORTS.has(t) && !FAIBLES.has(t)) continue;
    const r = decouper(x.slice(n));
    if (r) return [t, ...r];
  }
  return /^\d+$/.test(x) ? [x] : null;
};
// null, ou { genre, marque, vrai }. « sosie » : le nom se lit comme celui de la marque sans l'être ; « mots » : marque et mots d'arnaque.
const imitation = (hote) => {
  hote = String(hote || '').replace(/^www\d?\./, '');
  const { nom: brut, fin, site, gratuit } = nomPropre(hote);
  if (!brut || !fin || brut.length > 63 || OFFICIELS.has(site)) return null;
  const lu = lireXn(brut);
  if (!lu) return null;
  const etranger = lu !== brut, nom = etranger ? sansSosies(lu) : lu;
  if (!/^[a-z0-9-]+$/.test(nom)) return null;
  const ext = fin.split('.').pop();
  const dit = (genre, m) => ({ genre, marque: m.nom, vrai: m.vrai });
  // Vraie adresse recopiée puis continuée par un tiret (« ameli.fr-dossier.info ») : le vrai nom n'est jamais suivi d'un tiret.
  const recopiee = /(?:^|\.)([a-z-]{3,20})\.(?:gouv\.)?(?:fr|com|be|net)-/.exec(hote);
  if (recopiee) { const m = MARQUES.find((x) => x.mots.includes(recopiee[1])); if (m) return dit('mots', m); }
  // Administration : seul « .gouv.fr » (ou « .gouv.xx ») est à l'État.
  const bouts = nom.split('-').filter(Boolean);
  if (bouts.length > 1 && bouts.includes('gouv')) {
    const m = MARQUES.find((x) => x.vrai.endsWith('.gouv.fr') && x.mots.some((w) => bouts.includes(w)));
    return { genre: 'gouv', marque: m ? m.nom : 'l\'administration', vrai: m ? m.vrai : 'service-public.gouv.fr' };
  }
  const f = forme(nom), fb = bouts.map(forme);
  for (const m of MARQUES) {
    for (let k = 0; k < m.mots.length; k++) {
      const mot = m.mots[k], fm = m.formes[k];
      if (nom === mot) {
        if (etranger && !(/^[a-zé-]+$/.test(lu) && /credit|societe|epargne/.test(mot))) return dit('sosie', m);
        if (!m.court && LOUCHES.has(ext)) return dit('mots', m);
        return null; // la marque sous une autre extension : souvent la sienne
      }
      // Se lit pareil : un chiffre à la place d'une lettre toujours ; une lettre pour une autre, seulement sur un nom assez long.
      if (mot.length > 4 && f === fm && (/\d/.test(nom) || mot.length > 5)) return dit('sosie', m);
      if (!m.court && bouts.length === 1 && !/[-\d]/.test(mot) && !VOISINS.has(nom) && proche(nom, mot)) return dit('sosie', m);
      // Marque entière dans un nom à tirets.
      const suite = mot.split('-'), fs = suite.map(forme);
      let i = -1, exact = true;
      for (let a = 0; a + suite.length <= bouts.length && i < 0; a++) {
        if (suite.every((s, j) => bouts[a + j] === s)) i = a;
        else if (mot.length > 5 && fs.every((s, j) => fb[a + j] === s)) { i = a; exact = false; }
      }
      let reste = i < 0 ? null : bouts.filter((_, j) => j < i || j >= i + suite.length);
      if (reste && reste.length && !reste.every(estMot)) reste = null;
      // Marque collée à des mots connus, sans tiret.
      if (!reste && !m.court && mot.length > 5 && !mot.includes('-')) {
        const colle = nom.replace(/-/g, ''), a = colle.indexOf(mot);
        if (a >= 0) { const g = decouper(colle.slice(0, a)), d = g && decouper(colle.slice(a + mot.length)); if (d) reste = g.concat(d); }
      }
      if (!reste || !reste.length) continue;
      if (!exact) return dit('sosie', m);
      const forts = reste.filter((t) => (m.niveau === COURANT ? FRANCAIS : FORTS).has(t)).length, faibles = reste.filter((t) => FAIBLES.has(t)).length;
      // « paypal-com.xyz » : l'adresse de la marque recopiée avec des tirets.
      const recopie = !m.court && reste.length === 1 && m.vrai.split('.').slice(1).join('-') === reste[0];
      if (forts || recopie || (!m.court && faibles > (m.niveau === RESERVE && !gratuit ? 0 : 1)) || (!m.court && !gratuit && faibles && LOUCHES.has(ext))) return dit('mots', m);
    }
  }
  // Marque placée devant un nom sans rapport : « vinted-colis-48213.truc.top », « antai-gouv-infractions.truc.com ».
  for (const e of gratuit ? [] : hote.slice(0, -site.length - 1).split('.')) {
    const b = e.split('-').filter(Boolean);
    if (b.length < 2) continue;
    const m = MARQUES.find((x) => !x.court && x.mots.some((w) => b.includes(w)));
    if (m && (b.includes('gouv') || (LOUCHES.has(ext) && b.every((t) => m.mots.includes(t) || estMot(t) || t.length < 4) && b.some((t) => FORTS.has(t) || /\d/.test(t))))) return dit('mots', m);
  }
  return null;
};
if (typeof module === 'object') module.exports = { imitation, lireXn, nomPropre, MARQUES };
