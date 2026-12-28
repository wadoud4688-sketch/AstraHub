// Fabrique suffixes.js (liste complète, service de fond) et le bloc court des scripts de page (garde.js, relais.js, chasseur.js) à partir de la liste officielle des suffixes de noms de domaine.
// Usage : node suffixes.cjs <public_suffix_list.dat> <dossier de l'extension>
// Source : https://publicsuffix.org/list/public_suffix_list.dat (Mozilla Public License 2.0).
const fs = require('fs'), path = require('path'), { domainToASCII } = require('url');
const lire = (texte) => {
  const r = { icann: [], prive: [] };
  let ou = '';
  for (let l of texte.split('\n')) {
    const m = /===(BEGIN|END) (ICANN|PRIVATE)/.exec(l);
    if (m) { ou = m[1] === 'END' ? '' : m[2] === 'ICANN' ? 'icann' : 'prive'; continue; }
    l = l.trim().split(/\s/)[0];
    if (!ou || !l || l.startsWith('//')) continue;
    const exc = l[0] === '!', joker = l.startsWith('*.');
    const nom = domainToASCII(l.replace(/^(!|\*\.)/, ''));
    if (!nom) throw new Error('nom illisible : ' + l);
    r[ou].push((exc ? '!' : joker ? '*.' : '') + nom);
  }
  return r;
};
// « parent:enfant enfant… », une ligne par parent. « x+ » : suffixe qui en contient d'autres ; « x- » : seulement un passage vers d'autres.
const compacter = (regles) => {
  const arbre = { e: new Map() };
  for (const regle of regles) {
    const exc = regle[0] === '!', p = regle.replace(/^!/, '').split('.');
    let n = arbre;
    for (let i = p.length - 1; i >= 0; i--) { if (!n.e.has(p[i])) n.e.set(p[i], { e: new Map() }); n = n.e.get(p[i]); }
    n[exc ? 'exc' : 'fin'] = true;
  }
  const lignes = [];
  const suivre = (n, cle) => {
    if (cle && n.e.size) lignes.push(cle + ':' + [...n.e].sort(([a], [b]) => (a < b ? -1 : 1)).map(([k, v]) => (v.exc ? '!' + k : k + (v.e.size ? (v.fin ? '+' : '-') : ''))).join(' '));
    for (const [k, v] of n.e) if (v.e.size) suivre(v, cle ? k + '.' + cle : k);
  };
  suivre(arbre, '');
  // Les extensions les plus courantes d'abord : trouvées tout de suite.
  const TETE = ['com', 'fr', 'net', 'org', 'io', 'tv', 'uk', 'de', 'be', 'eu', 'co', 'app', 'dev'], rang = (l) => { const i = TETE.indexOf(l.slice(0, l.indexOf(':'))); return i < 0 ? 99 : i; };
  return '\n' + lignes.sort((a, b) => rang(a) - rang(b)).join('\n') + '\n';
};
const chaine = (s) => "'" + s.replace(/\n/g, '\\n') + "'";
const FONCTION = `const niveaux = (S) => {
    const lus = new Map();
    const enfants = (cle) => {
      let m = lus.get(cle);
      if (m === undefined) {
        const i = S.indexOf('\\n' + cle + ':');
        m = i < 0 ? null : new Map(S.slice(i + cle.length + 2, S.indexOf('\\n', i + 1)).split(' ').map((x) => (x[0] === '!' ? [x.slice(1), '!'] : /[+-]$/.test(x) ? [x.slice(0, -1), x.at(-1)] : [x, '.'])));
        lus.set(cle, m);
      }
      return m;
    };
    return (p) => { // nombre de niveaux du suffixe public qui termine ce nom
      let n = 1, cle = p[p.length - 1];
      for (let d = 2; d <= p.length; d++) {
        const s = enfants(cle), x = p[p.length - d], v = s && s.get(x); // « ! » exception, « . » suffixe, « + » suffixe et passage, « - » passage
        if (!s) break;
        if (v === '!') return d - 1;
        if (v === '+' || v === '.' || s.has('*')) n = d;
        if (v !== '+' && v !== '-') break;
        cle = x + '.' + cle;
      }
      return n;
    };
  };
  const icann = niveaux(ICANN), prive = niveaux(PRIVE);
  const garde = new Map();
  const juger = (host) => {
    host = String(host || '').toLowerCase().replace(/\\.$/, '');
    let r = garde.get(host);
    if (r) return r;
    const p = host.split('.');
    if (p.length < 2 || /^[\\d.]+$/.test(host) || host.includes(':')) r = { site: host, domaine: host, suffixe: false };
    else {
      const i = icann(p), n = Math.max(i, prive(p));
      r = { site: p.slice(-n - 1).join('.'), domaine: p.slice(-i - 1).join('.'), suffixe: n >= p.length };
    }
    if (garde.size > 5000) garde.clear();
    garde.set(host, r);
    return r;
  };`;
const faire = (texte) => {
  const { icann, prive } = lire(texte), version = (/VERSION: (\S+)/.exec(texte) || [])[1] || '?';
  const donnees = `const ICANN = ${chaine(compacter(icann))};\n  const PRIVE = ${chaine(compacter(prive))};`;
  const entete = `// Fabriqué par tools/AstraBlockerYouTube/suffixes.cjs, ne pas modifier à la main. Liste officielle du ${version.slice(0, 10)} (https://publicsuffix.org/list/, MPL 2.0).`;
  return {
    module: `// AstraBlocker — à quel site appartient un nom ? « www.tf1.fr » et « info.tf1.fr » : le même. « a.pages.dev » et « b.pages.dev » : deux sites.
// Consulté entièrement sur l'ordinateur, par le service de fond et « Bloquer un élément ». Les scripts de page, présents dans chaque
// cadre, n'ont qu'une version courte : la liste complète y prendrait un demi-mégaoctet par cadre.
${entete}
globalThis.astraSites ||= (() => {
  'use strict';
  ${donnees}
  ${FONCTION}
  return {
    siteOf: (h) => juger(h).site, // site indépendant, même chez un hébergeur commun
    domaineOf: (h) => juger(h).domaine, // propriétaire du nom acheté : tous les « cloudfront.net » ensemble
    estSuffixe: (h) => juger(h).suffixe, // « co.uk », « pages.dev » : appartient à tout le monde
    niveaux: (p) => Math.max(icann(p), prive(p)), // pour les listes : des centaines de milliers de noms, aucun n'est retenu
  };
})();
if (typeof module === 'object') module.exports = globalThis.astraSites;
`,
    court: { site: bloc(entete, court(icann, HEBERGEURS.filter((x) => prive.includes(x))), 'Site'), domaine: bloc(entete, court(icann, []), 'Propriétaire') },
  };
};
// Version courte : suffixes à deux niveaux qui servent vraiment. Les noms de villes (« roma.it », « oslo.no »), les suffixes à trois
// niveaux et les hébergeurs rares y manquent : deux de leurs sites y passent pour un seul, jamais l'inverse.
const HEBERGEURS = ['github.io', 'gitlab.io', 'pages.dev', 'workers.dev', 'web.app', 'firebaseapp.com', 'netlify.app', 'vercel.app', 'herokuapp.com', 'blogspot.com',
  'wordpress.com', 'onrender.com', 'fly.dev', 'surge.sh', 'glitch.me', 'webflow.io', 'wixsite.com', 'weeblysite.com', 'appspot.com', 'myshopify.com', 'duckdns.org', 'ddns.net', 'eu.org', 'r2.dev', 'repl.co', 'replit.app', 'deno.dev', 'azurewebsites.net', 'translate.goog'];
const court = (icann, hebergeurs) => {
  const deux = icann.filter((x) => /^[a-z0-9-]+\.[a-z0-9-]+$/.test(x)).map((x) => x.split('.')), parTete = new Map(), parFin = new Map();
  for (const [a, b] of deux) { parTete.set(a, (parTete.get(a) || 0) + 1); parFin.set(b, (parFin.get(b) || 0) + 1); }
  const m = new Map();
  for (const [a, b] of [...deux.filter(([a, b]) => parTete.get(a) > 2 || (parFin.get(b) < 25 && b.length === 2)), ...hebergeurs.map((x) => x.split('.'))]) m.set(b, [...(m.get(b) || []), a]);
  for (const x of icann) if (/^\*\.[a-z]+$/.test(x)) m.set(x.slice(2), ['*']);
  return ' ' + [...m].sort().map(([b, l]) => b + ':' + [...new Set(l)].sort().join(',') + ',').join(' ') + ' ';
};
const bloc = (entete, donnees, quoi) => `// <suffixes ${quoi}>
  ${entete}
  const siteOf = (() => {
    const S = '${donnees}';
    const garde = new Map();
    return (host) => {
      host = String(host || '').toLowerCase().replace(/\\.$/, '');
      let r = garde.get(host);
      if (r !== undefined) return r;
      const p = host.split('.'), n = p.length;
      if (n <= 2 || /^[\\d.]+$/.test(host) || host.includes(':')) r = host;
      else {
        const i = S.indexOf(' ' + p[n - 1] + ':'), l = i < 0 ? '' : ',' + S.slice(i + p[n - 1].length + 2, S.indexOf(' ', i + 1));
        r = p.slice(l.includes(',' + p[n - 2] + ',') || l === ',*,' ? -3 : -2).join('.');
      }
      if (garde.size > 2000) garde.clear();
      garde.set(host, r);
      return r;
    };
  })();
  // </suffixes>`;
if (require.main === module) {
  const [, , liste, dossier] = process.argv, r = faire(fs.readFileSync(liste, 'utf8'));
  fs.writeFileSync(path.join(dossier, 'suffixes.js'), r.module);
  for (const f of ['garde.js', 'relais.js', 'chasseur.js']) {
    const g = path.join(dossier, f), t = fs.readFileSync(g, 'utf8'), rx = /\/\/ <suffixes (Site|Propriétaire)>[\s\S]*?\/\/ <\/suffixes>/;
    if (!rx.test(t)) throw new Error(f + ' : bloc introuvable');
    fs.writeFileSync(g, t.replace(rx, (_, q) => (q === 'Site' ? r.court.site : r.court.domaine)));
  }
}
module.exports = { lire, compacter, faire };
