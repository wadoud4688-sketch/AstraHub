// Modules de la 1.19 : réparations publiées, règles avancées, bouclier, numérotation des directs Twitch.
const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const { generateKeyPairSync, sign } = require('node:crypto');
const read = (f) => fs.readFileSync(path.join(__dirname, '../../AstraHub/Assets/astrablocker', f), 'utf8');
const ici = (f, noms, plus = {}) => {
  const c = vm.createContext({ URL, TextEncoder, TextDecoder, performance, scheduler: { postTask: async (f) => f() }, souffler: async () => {}, ...plus });
  if (f !== 'suffixes.js') vm.runInContext(read('suffixes.js'), c);
  vm.runInContext(read(f) + `;globalThis.X={${noms}}`, c);
  return c.X;
};
const nu = (x) => JSON.parse(JSON.stringify(x));

test('réparations : seules des données attendues passent', () => {
  const { validerReparations: v } = ici('reparations.js', 'validerReparations');
  for (const faux of [null, [], 'x', 3, {}, { v: 2 }, { v: 1, min: '9.0' }, { v: 1, max: '1.18.0' }, { v: 1, min: 'abc' }]) assert.equal(v(faux, '1.19.0'), null);
  const r = nu(v({ v: 1, n: 7, coupe: ['masques', 'fond', 3], doux: ['a.fr', 'A B', '*.fr', 'https://b.fr'], bloquer: ['pub.test', '<script>'],
    masquer: { 'a.fr': ['.pub', 'a{color:red}', 'b;c', 'x[style*="url(http://e)"]'], 'pas un site': ['.z'] }, script: 'alert(1)' }, '1.19.0'));
  assert.deepEqual(r.coupe, ['masques']);
  assert.deepEqual(r.doux, ['a.fr']);
  assert.deepEqual(r.bloquer, ['pub.test']);
  assert.deepEqual(r.masquer, { 'a.fr': ['.pub'] });
  assert.equal('script' in r, false);
});

test('règles avancées : rien qui vienne d’une liste n’est exécuté comme du code', async () => {
  const { compilerAvancees, reunirAvancees } = ici('avancees.js', 'compilerAvancees, reunirAvancees');
  const { m } = await compilerAvancees([['a.test##+js(set, pub, false)', 'a.test##+js(trusted-set-cookie, a, 1)', 'a.test##+js(rpnt, script, x, y)', 'a.test##^script:has-text(x)',
    'b.a.test#@#+js(set, pub, false)', '##+js(set, partout, 1)'].join('\n')]);
  const noms = JSON.stringify([...m]);
  assert.ok(m.has('a.test'));
  assert.ok(!/trusted|rpnt|\^script/.test(noms));
  assert.equal(reunirAvancees([m.get('a.test')]).s.length, 1);
  assert.equal(reunirAvancees([m.get('b.a.test'), m.get('a.test')]).s.length, 0, 'exception du sous-domaine');
  assert.equal(reunirAvancees([undefined]), null);
});

const twitch = () => {
  const src = read('twitch.js');
  const a = src.indexOf('const numeroter ='), b = src.indexOf('    const etat = (d, e) =>');
  assert.ok(a > 0 && b > a);
  const c = vm.createContext({});
  vm.runInContext(src.slice(a, b) + ';globalThis.n=numeroter', c);
  return c.n;
};
const T0 = Date.parse('2026-12-25T20:00:00Z');
const liste = (seq, debut, nb, nom) => ['#EXTM3U', '#EXT-X-TARGETDURATION:5', '#EXT-X-MEDIA-SEQUENCE:' + seq, ...Array.from({ length: nb }, (_, i) =>
  ['#EXT-X-PROGRAM-DATE-TIME:' + new Date(T0 + (debut + i * 2) * 1000).toISOString(), '#EXTINF:2.000,live', nom + (debut + i * 2)]).flat()].join('\n');
const segs = (t) => { const s = Number(/SEQUENCE:(\d+)/.exec(t)[1]); return t.split('\n').filter((x) => /^[a-z]/.test(x)).map((x, i) => [s + i, x]); };

test('Twitch : passer d’une version du direct à l’autre ne recule jamais et ne répète rien', () => {
  const n = twitch(), d = { source: '', dernier: null, decalage: 0, coupure: -1 }, vus = new Map();
  let max = -1;
  const donne = (source, texte) => {
    const t = n(d, source, texte) || texte;
    for (const [q, u] of segs(t)) {
      if (vus.has(q)) assert.equal(vus.get(q).slice(1), u.slice(1), `le numéro ${q} change de moment`);
      if (q > max) { if (max >= 0) assert.equal(q, max + 1, 'trou dans les numéros'); vus.set(q, u); max = q; }
    }
  };
  donne('normale', liste(500, 0, 10, 'n'));
  donne('normale', liste(501, 2, 10, 'n'));
  donne('net', liste(9000, 4, 10, 'p')); // pub : autre version, autres numéros
  donne('net', liste(9002, 8, 10, 'p'));
  donne('normale', liste(505, 10, 10, 'n')); // retour
  donne('normale', liste(507, 14, 10, 'n'));
  const heures = [...vus.entries()].sort((a, b) => a[0] - b[0]).map(([, u]) => Number(u.slice(1)));
  assert.deepEqual(heures, heures.slice().sort((a, b) => a - b), 'la vidéo recule');
  assert.equal(new Set(heures).size, heures.length, 'un passage est répété');
  assert.ok([...vus.values()].some((u) => u[0] === 'p'));
});

test('Twitch : sans pub, la liste n’est pas touchée', () => {
  const n = twitch(), d = { source: '', dernier: null, decalage: 0, coupure: -1 };
  assert.equal(n(d, 'normale', liste(500, 0, 10, 'n')), null);
  assert.equal(n(d, 'normale', '#EXTM3U\n#EXT-X-ENDLIST'), null);
});

const outils = () => {
  const src = read('twitch.js');
  const a = src.indexOf('const MARQUE ='), b = src.indexOf('    const surface = (r) =>');
  assert.ok(a > 0 && b > a);
  const c = vm.createContext({});
  vm.runInContext(src.slice(a, b) + ';globalThis.p=propre;globalThis.c=compter;globalThis.e=enPub', c);
  return c;
};
const avecPub = (seq, pubs, directs, adresse = 'a') => ['#EXTM3U', '#EXT-X-MEDIA-SEQUENCE:' + seq, '#EXT-X-DATERANGE:ID="stitched-ad-1",CLASS="twitch-stitched-ad"',
  ...Array.from({ length: pubs }, (_, i) => ['#EXTINF:2.000,Amazon|1', adresse + i]).flat(), '#EXT-X-DISCONTINUITY',
  ...Array.from({ length: directs }, (_, i) => ['#EXT-X-PROGRAM-DATE-TIME:' + new Date(T0 + i * 2000).toISOString(), '#EXTINF:2.000,live', 'd' + i]).flat()].join('\n');

test('Twitch : une pub finie mais encore marquée est retirée, une pub en cours ne l’est pas', () => {
  const { p } = outils();
  assert.equal(p(avecPub(10, 4, 0)), '', 'pub en cours');
  assert.equal(p(avecPub(10, 4, 2)), '', 'pas encore assez de direct derrière');
  const t = p(avecPub(10, 4, 5));
  assert.ok(!t.includes('stitched') && !t.includes('Amazon'));
  assert.deepEqual(segs(t), [[14, 'd0'], [15, 'd1'], [16, 'd2'], [17, 'd3'], [18, 'd4']], 'les numéros restent ceux de Twitch');
  const net = liste(500, 0, 5, 'n');
  assert.equal(p(net), net, 'sans pub, rien ne change');
});

test('Twitch : une pub est reconnue même si Twitch renomme sa marque', () => {
  const { p, e } = outils();
  assert.equal(e(avecPub(1, 2, 3)), true);
  assert.equal(e(avecPub(1, 2, 3).replace(/.*DATERANGE.*\n/, '')), true, 'sans la marque, les titres des morceaux suffisent');
  assert.equal(e(liste(5, 0, 4, 'n')), false);
  assert.equal(e('#EXTM3U\n#EXT-X-DATERANGE:ID="x",CLASS="twitch-stream-source",X-TV="live"\n#EXTINF:2.000,live\na'), false);
  assert.equal(e('#EXTM3U\n#EXTINF:2.000,\na\n#EXTINF:2.000,\nb'), false, 'titres vides : rien à en dire');
  assert.ok(p(avecPub(10, 4, 1), 1).includes('d0'), 'pub à l’écran : le premier morceau de direct suffit');
});

test('Twitch : les morceaux longs de la rediffusion s’enchaînent sans trou ni retour des numéros', () => {
  const src = read('twitch.js'), a = src.indexOf('const numeroter ='), b = src.indexOf('    const etat = (d, e) =>');
  const c = vm.createContext({});
  vm.runInContext(src.slice(a, b) + ';globalThis.n=numeroter', c);
  const longue = (seq, debut, n) => ['#EXTM3U', '#EXT-X-MEDIA-SEQUENCE:' + seq, ...Array.from({ length: n }, (_, i) => ['#EXT-X-PROGRAM-DATE-TIME:' + new Date(T0 + (debut + i * 10) * 1000).toISOString(), '#EXTINF:10.000,live', 'r' + (seq + i)]).flat()].join('\n');
  const num = (t) => { const s = Number(/SEQUENCE:(-?\d+)/.exec(t)[1]); return [...t.matchAll(/^r(\d+)$/gm)].map((m, i) => [s + i, Number(m[1])]); };
  const d = { source: '', dernier: null, decalage: 0, coupure: -1 };
  c.n(d, 'normale', ['#EXTM3U', '#EXT-X-MEDIA-SEQUENCE:700', ...Array.from({ length: 4 }, (_, i) => ['#EXT-X-PROGRAM-DATE-TIME:' + new Date(T0 + i * 2000).toISOString(), '#EXTINF:2.000,live', 'd' + i]).flat()].join('\n'));
  assert.equal(d.dernier.seq, 703); // direct donné jusqu'à +8 s
  const r1 = c.n(d, 'rediff', longue(40, -15, 3)); // morceaux de -15 à +15 s : celui de +5 s dépasse le direct déjà vu
  assert.deepEqual(num(r1).find((x) => x[1] === 42), [704, 42]);
  assert.ok(r1.indexOf('#EXT-X-DISCONTINUITY\n') < r1.indexOf('r42') && r1.indexOf('#EXT-X-DISCONTINUITY\n') > r1.indexOf('r41'));
  const r2 = c.n(d, 'rediff', longue(41, -5, 3));
  assert.deepEqual(num(r2).slice(-2), [[704, 42], [705, 43]], 'les numéros ne bougent plus');
});

test('Twitch : les deux premiers morceaux d’une pub, annoncés d’avance, ne sont pas donnés', () => {
  const { p } = outils(), direct = liste(5, 0, 4, 'n').trimEnd();
  const avance = '#EXT-X-TWITCH-PREFETCH:https://v/1\n#EXT-X-TWITCH-PREFETCH:https://v/2\n';
  assert.ok(p(direct + '\n' + avance).includes('https://v/2'), 'direct ordinaire : rien ne change');
  const r = p(direct + '\n#EXT-X-DISCONTINUITY\n#EXT-X-MAP:URI="pub"\n' + avance);
  assert.ok(r.includes('n6') && !/PREFETCH|DISCONTINUITY|pub/.test(r));
});

test('Twitch : plusieurs changements de version de suite gardent toutes leurs coupures et leur rang', () => {
  const src = read('twitch.js'), a = src.indexOf('const numeroter ='), b = src.indexOf('    const etat = (d, e) =>');
  const c = vm.createContext({});
  vm.runInContext(src.slice(a, b) + ';globalThis.n=numeroter', c);
  const direct = (seq, debut, n, nom) => ['#EXTM3U', '#EXT-X-MEDIA-SEQUENCE:' + seq, ...Array.from({ length: n }, (_, i) => ['#EXT-X-PROGRAM-DATE-TIME:' + new Date(T0 + (debut + i * 2) * 1000).toISOString(), '#EXTINF:2.000,live', nom + (debut + i * 2)]).flat()].join('\n');
  const d = { source: '', dernier: null, decalage: 0, coupure: -1 };
  const lu = (t) => t.split('\n').filter((x) => !x.startsWith('#EXT-X-PROGRAM') && !x.startsWith('#EXTINF')).map((x) => (x === '#EXT-X-DISCONTINUITY' ? '|' : x)).slice(1).join(' ').replace(/#EXT-X-/g, '');
  assert.equal(c.n(d, 'a', direct(100, 0, 6, 'a')), null);
  assert.equal(lu(c.n(d, 'b', direct(7, 4, 6, 'b'))), 'MEDIA-SEQUENCE:102 DISCONTINUITY-SEQUENCE:0 b4 b6 b8 b10 | b12 b14');
  assert.equal(lu(c.n(d, 'c', direct(900, 8, 6, 'c'))), 'MEDIA-SEQUENCE:104 DISCONTINUITY-SEQUENCE:0 c8 c10 | c12 c14 | c16 c18');
  assert.equal(lu(c.n(d, 'c', direct(903, 14, 6, 'c'))), 'MEDIA-SEQUENCE:107 DISCONTINUITY-SEQUENCE:1 c14 | c16 c18 c20 c22 c24');
});

test('Twitch : après une mise à jour, la prochaine chaîne ouverte est rechargée, jamais le direct en cours', () => {
  const src = read('fond.js'), a = src.indexOf('const rafraichirTwitch ='), b = src.indexOf('chrome.runtime.onInstalled.addListener(async');
  assert.ok(a > 0 && b > a);
  let n = 0;
  const location = { pathname: '/zacknani', reload: () => n++ }, window = {};
  const c = vm.createContext({ window, location, document: { hidden: false }, navigator: { userActivation: { hasBeenActive: true } }, history: { pushState: (e, t, u) => { location.pathname = u; } } });
  vm.runInContext(src.slice(a, b) + ';rafraichirTwitch();rafraichirTwitch()', c);
  const va = (u) => { c.history.pushState({}, '', u); return n; };
  assert.equal(va('/directory'), 0, 'le mini-lecteur garde le direct');
  assert.equal(va('/zacknani'), 0, 'retour sur la même chaîne');
  assert.equal(va('/zacknani/videos'), 0);
  assert.equal(va('/ironmouse'), 1);
});

test('Twitch : la durée de pub ne compte pas deux fois un morceau quand la qualité change', () => {
  const { c } = outils(), d = { etat: '', vus: new Set(), duree: 0 };
  c(d, avecPub(0, 4, 0, 'basse')); assert.equal(d.duree, 8);
  d.etat = 'muette';
  c(d, avecPub(0, 5, 0, 'haute')); assert.equal(d.duree, 10);
  c(d, avecPub(1, 5, 1, 'haute')); assert.equal(d.duree, 12);
  d.etat = '';
  c(d, avecPub(40, 3, 0)); assert.equal(d.duree, 6, 'nouvelle pub, nouveau compte');
});

test('alerte de panne : une pub isolée ne dit rien, des pubs répétées alertent, et l’alerte s’éteint seule', () => {
  const { temoigner, temoinListes, alertesEnCours, alertesFinies } = ici('pannes.js', 'temoigner, temoinListes, alertesEnCours, alertesFinies');
  const H = 3600000, t0 = 1e12;
  const suite = (zone, l, pas = 60000) => { const vus = {}, a = {}; return [l.split('').map((x, i) => temoigner(vus, a, zone, x === 'o', t0 + i * pas)), a, vus]; };
  assert.ok(suite('youtube', 'oooopoooopooooo')[0].every((x) => !x), 'une pub de temps en temps');
  assert.deepEqual(nu(suite('youtube', 'oopopp')[0]), ['', '', '', '', '', 'panne']);
  assert.deepEqual(nu(suite('youtube', 'pppoooo')[0]).filter(Boolean), ['panne', 'finie']);
  assert.ok(suite('youtube', 'ppp', 20 * H)[0].every((x) => !x), 'trois pubs en trois jours');
  assert.equal(suite('twitch', 'pp')[0].join(''), '');
  assert.equal(suite('twitch', 'pppoo')[0].filter(Boolean).join(), 'panne,finie');
  // Sites : dix pubs sur un seul site cassé ne sont pas une panne, cinq sites différents oui.
  const vus = {}, a = {};
  for (let i = 0; i < 10; i++) assert.equal(temoigner(vus, a, 'sites', false, t0 + i, 'x'), '');
  assert.equal(vus.sites.length, 1);
  assert.equal(temoigner(vus, a, 'sites', true, t0 + 50, 'x'), '');
  assert.equal(vus.sites[0].ok, false, 'une autre pub bloquée sur la même page n’efface pas celle qui est passée');
  assert.equal(['a', 'b', 'c', 'd'].map((c, i) => temoigner(vus, a, 'sites', false, t0 + 100 + i, c)).at(-1), 'panne');
  assert.equal(alertesEnCours(a, t0 + 200).length, 1);
  assert.equal(alertesEnCours(a, t0 + 8 * 24 * H).length, 0, 'sans nouvelle depuis une semaine');
  assert.equal(temoigner({}, {}, 'inconnue', false, t0), '');
  // Listes : ordinateur éteint dix jours, premier essai raté, puis second.
  const l = {}, J = 24 * H;
  assert.equal(temoinListes(l, { t: t0, essai: t0 }, t0 + 10 * J), '', 'pas encore essayé');
  assert.equal(temoinListes(l, { t: t0, essai: t0 + 10 * J }, t0 + 10 * J), 'suite');
  assert.equal(temoinListes(l, { t: t0, essai: t0 + 10 * J }, t0 + 10 * J + 1000), '');
  assert.equal(temoinListes(l, { t: t0, essai: t0 + 10 * J + H }, t0 + 10 * J + H), 'panne');
  assert.equal(temoinListes(l, { t: t0 + 11 * J, essai: t0 + 11 * J }, t0 + 11 * J), 'finie');
  assert.deepEqual(nu(alertesFinies(l, t0 + 11 * J + H)), ['listes']);
  const c = { listes: { depuis: 5, der: 5 } };
  temoinListes(c, { coupe: true }, 9);
  assert.equal(alertesEnCours(c, 10).length, 0, 'listes coupées par l’utilisateur');
});

test('service de fond : tous ses fichiers se chargent ensemble, sans nom en double', () => {
  const rien = new Proxy(function () {}, { get: (t, k) => (k === Symbol.toPrimitive ? () => 0 : k === 'then' ? () => rien : rien), apply: () => rien });
  const c = vm.createContext({ URL, TextEncoder, TextDecoder, AbortSignal, navigator: {}, setTimeout: () => 0, clearTimeout() {}, console: { warn() {}, error() {} }, chrome: rien, indexedDB: rien });
  c.importScripts = (...l) => l.forEach((f) => vm.runInContext(read(f), c, { filename: f }));
  vm.runInContext(read('fond.js'), c, { filename: 'fond.js' });
  assert.equal(vm.runInContext('typeof temoigner + typeof majListes', c), 'functionfunction');
});

// Exécute les vrais écouteurs du service, avec stockage et réseau simulés.
// Clé d'essai, à la place de la vraie dans l'extension : la vraie clé privée ne sert à aucun test.
const cleEssai = () => {
  const { privateKey, publicKey } = generateKeyPairSync('ec', { namedCurve: 'P-256' });
  const { x, y } = publicKey.export({ format: 'jwk' });
  return { privateKey, pub: { id: 'essai', x, y } };
};
const CLE = cleEssai();
const avecCles = (...l) => read('reparations.js').replace(/const CLES_REPARATIONS = \[.*?\];/, () => `const CLES_REPARATIONS = ${JSON.stringify(l)};`);
const signer = (X, o, cle = CLE) => ({ ...o, sig: sign('sha256', X.aSigner(o), { key: cle.privateKey, dsaEncoding: 'ieee-p1363' }).toString('base64url') });
function bancFond(off = [], pistes = {}) {
  const etat = { off, pistes }, changements = [], navigation = [];
  let reponse, entetes, prochain = 0;
  const local = {
    get: async () => structuredClone(etat),
    set: async x => { Object.assign(etat, structuredClone(x)); },
  };
  const c = vm.createContext({
    URL, AbortSignal, TextEncoder, atob, crypto: globalThis.crypto, console, setTimeout: () => 1, clearTimeout() {}, apply() {}, applySoon() {},
    chrome: {
      runtime: { getManifest: () => ({ version: '1.23.1' }) },
      storage: { local, onChanged: { addListener: f => changements.push(f) } },
      webNavigation: { onCommitted: { addListener: f => navigation.push(f) } },
      tabs: { onRemoved: { addListener() {} } },
      webRequest: { onBeforeSendHeaders: { addListener: f => entetes = f }, onHeadersReceived: { addListener: f => reponse = f } },
    },
  });
  const src = read('fond.js');
  const section = (a, b) => { const i = src.indexOf(a), j = src.indexOf(b, i); assert.ok(i >= 0 && j > i); return src.slice(i, j); };
  const ev = s => vm.runInContext(s, c);
  ev(read('suffixes.js'));
  ev([read('apprentissage.js'), read('memoire.js'), avecCles(CLE.pub), section('const SITE_RX', '// Liens de pub'),
    section('let chain =', 'let learnedEverywhere'), section('let apprisNoms', '\n'), section('const hostOf =', '\n'),
    section('const offHere =', '// Accélérateur : un site'), section('let repEnCours', '// ───────── Bouclier')].join('\n'));
  const finir = () => new Promise(r => setImmediate(r));
  return { etat, finir, ev,
    couper(l) { etat.off = l; for (const f of changements) f({ off: { newValue: l } }, 'local'); },
    ouvrir(h) { for (const f of navigation) f({ tabId: 1, frameId: 0, url: 'https://' + h }); },
    voir(site, frameId = 0) {
      const d = { tabId: 1, frameId, requestId: String(++prochain), initiator: 'https://' + site,
        url: 'https://trace.test/pixel', type: 'image', method: 'GET', statusCode: 204,
        requestHeaders: [{ name: 'Cookie', value: 'uid=Abc123Def45678xy' }] };
      entetes(d); reponse(d); return finir();
    },
    // Le texte est signé avec la clé d'essai, sauf demande contraire.
    async lire(texte, status = 200, brut = false) {
      if (!brut) try { texte = JSON.stringify(signer({ aSigner: ev('aSigner') }, JSON.parse(texte))); } catch (_) { /* illisible : envoyé tel quel */ }
      c.fetch = async () => ({ ok: status === 200, status, text: async () => texte });
      await ev('lireReparations(true)');
    }
  };
}
test('pistes : deux sites désactivés ne complètent pas le seuil du troisième', async () => {
  const b = bancFond(['un.test', 'deux.test']);
  await b.finir();
  for (const h of ['www.un.test', 'deux.test', 'trois.test']) await b.voir(h);
  assert.equal(b.etat.appris, undefined);
  assert.deepEqual(nu(b.ev('pistes["trace.test"].s')), ['trois.test']);
  await b.voir('quatre.test'); await b.voir('cinq.test');
  assert.equal(b.etat.appris['trace.test'].f, 1);
});
test('pistes : cache précédent, changement en direct et cadre tiers', async () => {
  const b = bancFond();
  await b.finir();
  await b.voir('un.test');
  b.couper(['un.test']); b.ouvrir('un.test');
  await b.voir('cadre.test', 4);
  b.ouvrir('deux.test'); await b.voir('deux.test'); await b.voir('trois.test');
  assert.equal(b.etat.appris, undefined);
  b.couper([]); await b.voir('un.test');
  assert.equal(b.etat.appris['trace.test'].f, 1);
});
test('pistes : purger les exclusions du stockage au démarrage sans perdre les sites actifs', async () => {
  const b = bancFond(['un.test'], { 'trace.test': { s: ['un.test', 'deux.test'], u: 0, t: Date.now() } });
  await b.finir();
  assert.deepEqual(b.etat.pistes['trace.test'].s, ['deux.test']);
  await b.voir('cadre.test', 5); // aucune page principale connue après réveil
  await b.voir('trois.test');
  assert.equal(b.etat.appris, undefined);
  b.ouvrir('quatre.test');
  await b.voir('cadre.test', 5);
  assert.equal(b.etat.appris['trace.test'].f, 1);
});
test('réparations : conserver le dernier état valide sauf retrait explicite', async () => {
  const b = bancFond();
  await b.lire('{"v":1,"doux":["a.test"]}');
  for (const [s, status] of [['',404],['',503],[''],['{'],[' '.repeat(200001)],['{"v":2}'],
    ['{"v":1,"min":"4.0"}'],['{"v":2,"max":"1.0"}'],['{"v":1,"max":"x"}'],['{"v":1,"doux":"a.test"}']]) {
    await b.lire(s, status);
    assert.deepEqual(b.etat.reparations.doux, ['a.test'], String(status || s.slice(0,40)));
  }
  await b.lire('{"v":1,"doux":[]}');
  assert.deepEqual(b.etat.reparations.doux, []);
});
test('réparations : sans la bonne signature, rien ne passe', async () => {
  const b = bancFond(), X = { aSigner: b.ev('aSigner') };
  const lire = (o) => b.lire(typeof o === 'string' ? o : JSON.stringify(o), 200, true);
  const bon = signer(X, { v: 1, n: 5, doux: ['a.test'], masquer: { 'a.test': ['.pub'] } });
  await lire(bon);
  assert.deepEqual(b.etat.reparations.doux, ['a.test']);
  assert.equal(b.etat.reparations.cle, 'essai');
  assert.equal(b.etat.repN, 5);
  const pirate = { v: 1, n: 6, laisser: ['pub.test'], coupe: ['bouclier'] }, { sig, ...nu1 } = bon;
  const faux = {
    'aucune signature': pirate, 'signature d’un autre fichier': { ...pirate, sig }, 'autre clé': signer(X, pirate, cleEssai()),
    'une valeur changée': { ...bon, n: 6, doux: ['b.test'] }, 'une valeur ajoutée': { ...bon, laisser: ['pub.test'] }, 'une valeur retirée': { v: 1, n: 5, doux: ['a.test'], sig },
    'numéro changé': { ...bon, n: 99 }, 'signature vide': { ...pirate, sig: '' }, 'signature en liste': { ...pirate, sig: [sig] }, 'signature nulle': { ...pirate, sig: 'A'.repeat(86) },
    'signature tronquée': { ...nu1, sig: sig.slice(0, 85) }, 'objet piégé': `{"v":1,"n":6,"__proto__":{"sig":"${sig}"},"laisser":["pub.test"]}`,
  };
  for (const [nom, o] of Object.entries(faux)) {
    await lire(o);
    assert.deepEqual([b.etat.reparations.doux, b.etat.reparations.laisser, b.etat.reparations.coupe, b.etat.repN], [['a.test'], [], [], 5], nom);
  }
  // L'écriture ne compte pas : ordre et espaces.
  await lire(JSON.stringify(Object.fromEntries(Object.entries(signer(X, { v: 1, n: 7, doux: ['c.test'], bloquer: ['p.test'] })).reverse()), null, 4));
  assert.deepEqual([b.etat.reparations.doux, b.etat.repN], [['c.test'], 7]);
  // Ancien fichier bien signé, remis en ligne par quelqu'un d'autre.
  await lire(bon);
  assert.deepEqual([b.etat.reparations.doux, b.etat.repN], [['c.test'], 7]);
  // Retrait : un fichier vide, signé, au numéro suivant.
  await lire(signer(X, { v: 1, n: 8 }));
  assert.deepEqual(b.etat.reparations.doux, []);
});
test('réparations : reçues sans signature par une ancienne version, ou d’une clé retirée, elles sont oubliées', async () => {
  for (const cle of [undefined, 'retiree']) {
    const b = bancFond();
    b.etat.reparations = { v: 1, laisser: ['pub.test'], coupe: ['bouclier'], ...(cle ? { cle } : {}) };
    await b.lire('', 503);
    assert.deepEqual([b.etat.reparations.laisser, b.etat.reparations.coupe], [[], []]);
  }
});
test('réparations : le fichier du dépôt n’a d’effet que s’il est signé par la vraie clé', async () => {
  const c = vm.createContext({ TextEncoder, atob, crypto: globalThis.crypto });
  vm.runInContext(read('reparations.js') + ';globalThis.X={validerReparations,signataire,CLES_REPARATIONS}', c);
  const { sig, n, ...doc } = JSON.parse(fs.readFileSync(path.join(__dirname, '../../astrablocker/reparations.json'), 'utf8'));
  assert.ok(c.X.CLES_REPARATIONS.length);
  const feuilles = (x) => (x && typeof x === 'object' ? Object.values(x).flatMap(feuilles) : [x]), vide = feuilles({ ...doc, v: [] }).length === 0;
  if (sig || !vide) assert.ok(await c.X.signataire({ ...doc, n, ...(sig ? { sig } : {}) }), 'à signer : node tools/AstraBlockerYouTube/signer.cjs signer astrablocker/reparations.json');
});
test('réparations : max inclusif puis retrait réel, y compris les marques ajoutées', async () => {
  const b = bancFond();
  b.etat.marquesYT = { liste: ['locale'] };
  await b.lire('{"v":1,"max":"1.23.1","doux":["a.test"],"youtube":{"marques":["aAE"]}}');
  assert.deepEqual(b.etat.reparations.doux, ['a.test']);
  assert.deepEqual(b.etat.marquesYT.liste, ['aAE', 'locale']);
  await b.lire('{"v":1,"max":"1.23.0","doux":["a.test"]}');
  assert.deepEqual(b.etat.reparations.doux, []);
  assert.deepEqual(b.etat.marquesYT.liste, ['locale']);
});
test('réparations : même hors ligne, purger une limite dépassée après mise à jour', async () => {
  const b = bancFond();
  b.etat.reparations = { pour: '1.23.0', max: '1.23.0', coupe: ['cookies'] };
  await b.lire('', 503);
  assert.deepEqual(b.etat.reparations.coupe, []);
});
test('bouclier : liste lue au fil de l’arrivée, coupures oubliées, rangement sans doublon', async () => {
  const X = ici('bouclier.js', 'recueil,rangerTiroirs,dansTiroir,code53,TIROIRS');
  const octets = (t) => new TextEncoder().encode(t);
  const flux = (...l) => new ReadableStream({ start(c) { for (const x of l) c.enqueue(octets(x)); c.close(); } });
  const r = X.recueil();
  assert.equal(await r.lire(flux('# entête\r\nmau', 'vais.test\r\nPiege', '.test\ngithub.io\n\nfin.test')), 3); // nom coupé entre deux morceaux, dernier sans retour
  await assert.rejects(r.lire(new ReadableStream({ start(c) { c.enqueue(octets('perdu.test\n')); }, pull(c) { c.error(new Error('coupé')); } })));
  await assert.rejects(r.lire(flux(' <html>\npage.test\n')));
  assert.equal(r.n, 3);
  await r.lire(flux('mauvais.test\n'));
  const t = await X.rangerTiroirs(r.codes()), dedans = (h) => X.dansTiroir(t[X.code53(h) % X.TIROIRS], X.code53(h));
  assert.equal(t.length, X.TIROIRS);
  assert.equal(t.reduce((n, x) => n + x.length, 0), 3);
  assert.deepEqual(['mauvais.test', 'piege.test', 'fin.test', 'perdu.test', 'page.test', 'github.io'].map(dedans), [true, true, true, false, false, false]);
});

// Rejoue une recherche : « marche » dit si le site fonctionne avec ce qui est coupé, « cadres » ce que la page contient.
const chercher = (marche, { avant, cadres = [], site = 'site.test' } = {}) => {
  const X = ici('enquete.js', 'ouvrirEnquete,avancerEnquete');
  let r = X.ouvrirEnquete(site, avant, cadres, 1), n = 0;
  while (r && r.e) { assert.ok(++n < 18, 'la recherche se termine toujours'); r = X.avancerEnquete(r.e, marche(nu(r.coupe)), cadres, 1 + n); }
  return r && { ...nu(r), n };
};
test('site qui marche mal : la protection en cause est trouvée, et elle seule reste coupée', () => {
  for (const quoi of ['listes', 'page', 'cookies', 'popups', 'vitesse', 'av1']) {
    const r = chercher((c) => c.g.includes(quoi));
    assert.deepEqual([r.fin, r.quoi, r.coupe], ['trouve', quoi, { g: [quoi], c: [] }]);
  }
  const tw = chercher((c) => c.g.includes('twitch'), { site: 'twitch.tv' });
  assert.deepEqual([tw.quoi, tw.n], ['twitch', 2]);
});
test('site qui marche mal : pas la faute d’AstraBlocker, plusieurs causes, coupure déjà en place', () => {
  assert.deepEqual([chercher(() => false).fin, chercher(() => false).coupe], ['ailleurs', null]);
  const avant = { g: ['cookies'], c: [], t: 5 };
  assert.deepEqual(chercher(() => false, { avant }).coupe, avant);
  const deux = chercher((c) => c.g.includes('listes') && c.g.includes('popups'));
  assert.deepEqual([deux.fin, deux.quoi, deux.coupe.g], ['ensemble', ['listes', 'popups'], ['listes', 'popups']]);
  assert.deepEqual(chercher((c) => c.g.includes('cookies') && c.g.includes('page'), { avant }).coupe.g, ['cookies', 'page']);
  assert.equal(chercher(() => false, { avant: { g: ['listes', 'page', 'cookies', 'popups', 'vitesse', 'av1'] } }), null);
});
test('site qui marche mal : un lecteur intégré n’est laissé sans protection que s’il est en cause', () => {
  const cadres = ['lecteur.test', 'autre.test'];
  assert.deepEqual(chercher((c) => c.g.includes('popups'), { cadres }).coupe, { g: ['popups'], c: [] });
  assert.deepEqual(chercher((c) => c.g.includes('popups') && c.c.includes('lecteur.test'), { cadres }).coupe, { g: ['popups'], c: cadres });
  assert.deepEqual(chercher((c) => c.g.includes('listes'), { cadres }).coupe, { g: ['listes'], c: [] });
  const { coupesPour, cadresPour, coupeIci } = ici('enquete.js', 'coupesPour, cadresPour, coupeIci');
  const coupes = { 'a.test': { g: ['popups', 'listes'], c: ['lecteur.test'] }, 'b.test': { g: ['page'] } };
  assert.deepEqual(['popups', 'listes', 'page', 'cookies'].map((k) => nu(coupesPour(coupes, k))), [['a.test'], ['a.test'], ['b.test'], []]);
  assert.deepEqual(['popups', 'listes', 'page'].map((k) => nu(cadresPour(coupes, k))), [['lecteur.test'], [], []]);
  // L'exception d'un lecteur reste chez le site qui en a besoin.
  assert.deepEqual([['www.a.test', 'www.a.test'], ['v.lecteur.test', 'www.a.test'], ['v.lecteur.test', 'c.test'], ['lecteur.test', 'lecteur.test'], ['pub.test', 'a.test'], ['fauxa.test', 'fauxa.test']].map(([h, haut]) => coupeIci(coupes, 'popups', h, haut)), [true, true, false, false, false, false]);
  assert.equal(coupeIci(coupes, 'listes', 'lecteur.test', 'a.test'), false);
});
test('site qui marche mal : plusieurs causes, seules les vraies coupables restent coupées', () => {
  const tous = ['listes', 'page', 'cookies', 'popups', 'vitesse', 'av1'], cadres = ['lecteur.test'];
  for (let m = 1; m < 1 << tous.length; m++) { // toutes les combinaisons possibles
    const g = tous.filter((_, i) => m >> i & 1), r = chercher((c) => g.every((k) => c.g.includes(k)));
    assert.deepEqual([r.fin, r.coupe], [g.length > 1 ? 'ensemble' : 'trouve', { g, c: [] }]);
  }
  const l = chercher((c) => c.g.includes('popups') && c.g.includes('av1') && c.c.length, { cadres });
  assert.deepEqual(l.coupe, { g: ['popups', 'av1'], c: cadres });
  assert.deepEqual(chercher((c) => c.g.includes('popups') && c.g.includes('av1'), { cadres }).coupe, { g: ['popups', 'av1'], c: [] });
  // Les listes ne sont accusées que si elles suffisent à casser le site : sinon trois sites feraient revenir les anciennes pour rien.
  assert.match(read('fond.js'), /if \(r\.fin === 'trouve' && r\.quoi === 'listes'\) noterCasse\(site\)/);
});
test('listes : le tri laisse passer ce qui attend, sans rien changer au résultat', async () => {
  // Chaque lecture de l'heure avance de 13 ms : toute pause prévue a lieu.
  const texte = Array.from({ length: 6000 }, (_, i) => `||pub${i}.test^${i % 3 ? '' : '$script,domain=a.test'}`).join('\n');
  let pauses = 0, t = 0, attente = 0, servi = 0;
  const lent = ici('listes.js', 'compilerListes', { performance: { now: () => (t += 13) }, scheduler: { postTask: async (f) => { pauses++; await new Promise(setImmediate); return f(); } } });
  const vite = ici('listes.js', 'compilerListes', { performance: { now: () => 0 } });
  const minuterie = setInterval(() => { attente++; }, 0);
  const l = [{ texte, regies: true }, { texte: texte.replaceAll('pub', 'autre').replace(/\$.*/gm, ''), domaines: true }];
  const a = lent.compilerListes(l, 5000).then((r) => { servi = attente; return r; });
  assert.deepEqual(nu(await a), nu(await vite.compilerListes(l, 5000)));
  clearInterval(minuterie);
  assert.ok(pauses > 40 && servi > 0, `${pauses} pauses, ${servi} passages`);
});
test('listes : un service essentiel n’est jamais coupé partout par erreur, une règle précise reste', async () => {
  const { compilerListes } = ici('listes.js', 'compilerListes');
  const r = nu(await compilerListes([{ texte: '||googleapis.com^\n||paypal.com^$third-party\n||regie.test^\n||twitch.tv^$xhr,domain=copie.test\n' }, { texte: '||gstatic.com^\n||pub.test^\n', domaines: true }], 100));
  const d = r.regles.flatMap((x) => x.condition.requestDomains || []);
  assert.deepEqual(d.sort(), ['pub.test', 'regie.test', 'twitch.tv']);
});

test('faux noms : les imitations sont vues, les vrais sites jamais', () => {
  const { imitation, lireXn } = ici('imitations.js', 'imitation,lireXn');
  const hote = (h) => new URL('http://' + h).hostname;
  assert.equal(lireXn('xn--mnchen-3ya'), 'münchen');
  const FAUX = { sosie: 'paypa1.com rnicrosoft.com arnazon.com pаypal.com nettflix.com leboncoln.fr steamcomnunity.com paypall.com', gouv: 'amendes-gouv.info impots-gouv-fr.com',
    mots: 'ameli-remboursement.info ameli.fr-dossier.info paypal.com-login.net mondial-relay-colis.com dhl-suivi-colis.com paypalsecurelogin.com paypal-login.web.app vinted-pl-gkk219.pligg.xyz netflix.xyz' };
  for (const [genre, l] of Object.entries(FAUX)) for (const h of l.split(' ')) assert.equal(imitation(hote(h))?.genre, genre, h);
  for (const h of ('paypal.com paypal.me login.microsoftonline.com assure.ameli.fr impots.gouv.fr demarches.gouv.ci laposte.net orange-business.com itsme-id.com appie.nl lci.fr minted.com '
    + 'paypay.ne.jp goggle.com revolution.com discordbotlist.com netflix-clone.vercel.app whats-on-netflix.com free-invoice.com apple-reparation.fr crédit-agricole.fr caf.fr amelie-boutique.com '
    + 'google-tts.monserveur.xyz discord.monbot.xyz microsoft.github.io netflix.fandom.com github.com').split(' ')) assert.equal(imitation(hote(h)), null, h);
});

// Page minimale : ce que dit alertes.js au service de fond.
const page = (titre, texte, { liens = 0, hote = 'page.test' } = {}) => {
  const dit = [], rien = () => {};
  const c = vm.createContext({ location: { hostname: hote, href: `https://${hote}/` }, innerWidth: 1400, innerHeight: 900, setTimeout: rien, requestIdleCallback: (f) => f(), requestAnimationFrame: (f) => f(), scheduler: { postTask: async (f) => f() },
    chrome: { runtime: { sendMessage: (m) => { dit.push(m.fausseAlerte); return Promise.resolve(''); } } },
    document: { readyState: 'complete', hidden: false, title: titre, referrer: '', body: { innerText: texte, textContent: texte }, querySelector: () => null, addEventListener: rien, dispatchEvent: rien,
      getElementsByTagName: () => ({ length: 30 }), links: Array.from({ length: liens }, (_, i) => ({ href: `https://${hote}/${i}`, getAttribute: () => `/${i}` })) } });
  vm.runInContext('globalThis.window = globalThis; globalThis.top = globalThis;' + read('alertes.js'), c);
  return dit[0] || '';
};
test('fausses alertes : reconnues, sans confondre un dépanneur, un article ou un mode d’emploi', () => {
  const FAUX = 'Windows Defender. L’accès à cet ordinateur a été bloqué. Cheval de Troie détecté. N’éteignez pas votre ordinateur. Contactez le support Windows : +33 1 86 00 00 00';
  assert.equal(page('Sécurité', FAUX), 'appel');
  assert.equal(page('Alert', 'Windows. Access to this PC has been blocked. Trojan. Do not close this window. Call Microsoft now +1-888-555-0100'), 'appel');
  assert.equal(page('McAfee', 'Votre PC est infecté. McAfee : 5 virus détectés. Renouveler maintenant'), 'virus');
  assert.equal(page('Un instant…', 'Je ne suis pas un robot. Appuyez sur la touche Windows + R, puis sur Ctrl + V et Entrée.'), 'commande');
  assert.equal(page('Dépannage', 'Votre ordinateur est infecté par un virus ? Windows est bloqué ? Appelez notre technicien au 04 222 00 00 00.'), '');
  assert.equal(page('Article', `${FAUX} Ce message est une arnaque.`), '');
  assert.equal(page('Journal', FAUX, { liens: 30 }), '');
  assert.equal(page('Aide', FAUX, { hote: 'support.microsoft.com' }), '');
  assert.equal(page('Ouvrir regedit', 'Appuyez sur Windows + R, collez regedit avec Ctrl + V et validez.'), '');
});

// ───────── Poids sur les pages ─────────
test('cookies : la longueur d’un texte est comptée sans le recopier, et arrêtée dès que c’est sûr', () => {
  const code = /const depasse = \(el, max\) => \{[\s\S]*?\n  \};/.exec(read('cookies.js').replace(/\r\n/g, '\n'))[0];
  let lus = 0;
  const document = { createTreeWalker: (el) => { let i = 0; return { nextNode: () => (i < el.length ? (lus++, { length: el[i++] }) : null) }; } };
  const depasse = vm.runInNewContext(code + '\ndepasse;', { document, NodeFilter: { SHOW_TEXT: 4 } });
  for (const [textes, max] of [[[], 0], [[10, 20], 30], [[10, 21], 30], [[1, 1, 1], 2], [[0, 0], 0]]) assert.equal(depasse(textes, max), textes.reduce((a, b) => a + b, 0) > max, textes + ' / ' + max);
  lus = 0;
  assert.equal(depasse([5, 2000000, ...Array(9000).fill(1)], 60000), true);
  assert.equal(lus, 2); // deux morceaux ont suffi
});

// ───────── Accélérateur ─────────
const avance = () => { const c = vm.createContext({ URL, module: {} }); vm.runInContext(read('avance.js'), c, { filename: 'avance.js' }); return c.module.exports; };
const lienA = (href, o = {}) => ({ href: new URL(href, 'https://www.exemple.fr/ici?p=1').href, target: '', matches: () => false, ...o });
const ICI = new URL('https://www.exemple.fr/ici?p=1');

test('accélérateur : prépare une page ordinaire du même site, et elle seule', () => {
  const { lien } = avance();
  assert.equal(lien(lienA('/articles/un-titre.html#avis'), ICI), 'https://www.exemple.fr/articles/un-titre.html');
  assert.equal(lien(lienA('/forum/viewtopic.php?t=12'), ICI), 'https://www.exemple.fr/forum/viewtopic.php?t=12');
  for (const u of ['/article/fichearticle_gen_carticle=1000236292.html', '/pays/france', '/author/jean', '/reportages/mer', '/activites/', '/validite-du-passeport', '/authentique-recette', '/borders-and-walls', '/app/730/CounterStrike_2/', '/news/2026/likely-winner'])
    assert.equal(lien(lienA(u), ICI), 'https://www.exemple.fr' + u, u);
  for (const u of ['https://autre.fr/x', 'http://www.exemple.fr/x', 'https://cdn.exemple.fr/x', 'mailto:a@b.fr', 'javascript:void(0)', '#bas', '/ici?p=1#bas']) assert.equal(lien(lienA(u), ICI), '', u);
  assert.equal(lien(lienA('/x', { target: '_blank' }), ICI), '');
  assert.equal(lien(lienA('/x', { matches: () => true }), ICI), ''); // download, onclick, nofollow…
});

test('accélérateur : jamais un lien qui agit', () => {
  const { lien } = avance();
  for (const u of ['/logout', '/log-out', '/Deconnexion', '/d%C3%A9connexion', '/user/signout', '/post/3/delete', '/article/3/supprimer', '/?action=vider', '/x.php?do=quit', '/panier/ajouter/3',
    '/cart', '/checkout', '/commande/3', '/unsubscribe?id=1', '/desabonnement', '/confirmer/ab12', '/verify?c=1', '/wp-admin/post.php', '/go/abc', '/redirect?u=1', '/vote/up/3',
    '/fichier.zip', '/doc.PDF', '/invite/abc', '/x?csrf=1', '/telecharger/3', '/annuler/3', '/addToCart?id=3', '/add_to_wishlist/3', '/u/3/follow', '/post-like/9', '/oauth/authorize', '/activate?k=1', '/poll.php?vote=2', '/index.php?option=x&task=user.logout',
    '/x.php?mode=delete', '/favoris/ajouter/3', '/set-lang/fr', '/notifications/mark-read', '/abonnement/', '/3/remove', '/Login?next=/', '/reboot', '/toggle?theme=dark', '/hide?id=3', '/x/flag/3']) assert.equal(lien(lienA(u), ICI), '', u);
});

test('accélérateur : ni banque, ni messagerie, ni box, ni application', () => {
  const { site } = avance();
  for (const h of ['www.mabanque.bnpparibas', 'www.creditmutuel.fr', 'www.paypal.com', 'www.impots.gouv.fr', 'www.irs.gov', 'www.ameli.fr', 'www.caf.fr', 'www.doctolib.fr', 'mail.proton.me', 'login.exemple.fr',
    'secure.exemple.fr', 'accounts.google.com', 'www.google.fr', 'www.google.co.uk', '192.168.1.1', '[fe80::1]', 'localhost', 'nas.local', 'ma.box', 'www.youtube.com', 'm.youtube.com', 'www.twitch.tv', 'x.com', 'www.reddit.com', 'github.com'])
    assert.equal(site(h), false, h);
  for (const h of ['store.steampowered.com', 'www.ldlc.com', 'fr.wikipedia.org', 'www.allocine.fr', 'www.lemonde.fr', 'www.netflixtudum.org', 'linux.org', 'www.badminton.fr', 'www.associations.fr', 'ressources.fr', 'www.paysdelaloire.fr', 'www.dailymail.co.uk', 'bancs-publics.fr']) assert.equal(site(h), true, h);
});

test('accélérateur : un site qui refuse, ou chez qui préparer ne sert jamais, est laissé tranquille une semaine', () => {
  const { suiviVite, evites, VITE_VAIN, VITE_OUBLI } = ici('acceleration.js', 'suiviVite, evites, VITE_VAIN, VITE_OUBLI');
  const s = suiviVite();
  assert.equal(s.envoi('1', 'a.fr', 'https://a.fr/1', true), false);
  assert.equal(s.reponse('1', 200), false);
  s.envoi('2', 'a.fr', 'https://a.fr/2', true);
  assert.equal(s.reponse('2', 429), true);
  assert.equal(s.reponse('9', 429), false); // une vraie visite refusée ne compte pas
  // Une page préparée puis ouverte remet le compte à zéro.
  for (let i = 0; i < VITE_VAIN - 1; i++) assert.equal(s.envoi('b' + i, 'b.fr', 'https://b.fr/' + i, true), false);
  s.envoi('b', 'b.fr', 'https://b.fr/' + (VITE_VAIN - 2), false);
  assert.equal(s.envoi('c', 'b.fr', 'https://b.fr/x', true), false);
  let trop = false;
  for (let i = 0; i < VITE_VAIN; i++) trop = s.envoi('d' + i, 'c.fr', 'https://c.fr/' + i, true);
  assert.equal(trop, true);
  assert.equal(JSON.stringify(evites({ 'vieux.fr': 1, 'neuf.fr': 5 }, VITE_OUBLI + 2)), '[["neuf.fr",5]]');
});

// La vraie page suivie par avance.js, avec une souris simulée.
test('accélérateur : vingt pages au plus, et l\'arrêt compte aussi dans une page déjà ouverte', async () => {
  const ecoutes = {}, poses = []; let garde = {}, casse = false;
  const c = vm.createContext({ isSecureContext: true, URL, setTimeout: (f, _, a) => { f(a); return 1; }, clearTimeout() {}, addEventListener: (n, f) => { ecoutes[n] = f; },
    location: new URL('https://www.exemple.fr/ici'), chrome: { storage: { local: { get: async () => { if (casse) throw new Error('Extension context invalidated.'); return { vite: garde }; } } } },
    document: { head: { appendChild: (s) => poses.push(s) }, createElement: () => ({ remove() {} }) } });
  vm.runInContext('globalThis.window = globalThis; window.top = window;' + read('avance.js'), c);
  let i = 0;
  const survoler = async (n) => { for (const fin = i + n; i < fin; i++) { const a = lienA('/titre/' + i); ecoutes.mouseover({ isTrusted: true, target: { closest: () => a } }); await new Promise(setImmediate); } return poses.length; };
  assert.equal(await survoler(5), 5);
  garde = { coupe: true };
  assert.equal(await survoler(5), 5, 'interrupteur coupé');
  garde = { evite: { 'exemple.fr': Date.now() } };
  assert.equal(await survoler(5), 5, 'site mis au repos');
  garde = {}; casse = true;
  assert.equal(await survoler(3), 5, 'extension rechargée');
  casse = false;
  assert.equal(await survoler(40), 20, 'limite');
});

test('accélérateur : l\'interrupteur et « Ce site marche mal » le coupent', () => {
  const fond = read('fond.js');
  const c = vm.createContext({});
  vm.runInContext(read('enquete.js').replace(/if \(typeof module.*$/m, '') + fond.slice(fond.indexOf('const VERIF ='), fond.indexOf('let viteActif')).replace('scriptsFor =', 'YT = [], ALL = [], scriptsFor ='), c);
  const id = (...a) => vm.runInContext(`JSON.stringify(scriptsFor(${a.map((x) => JSON.stringify(x)).join(',')}).filter((x) => x.id === 'vitesse'))`, c);
  assert.match(id([]), /avance\.js.*calme\.js/);
  assert.equal(id([], [], ['vitesse']), '[]');
  assert.match(id([], [], [], { 'gene.fr': { g: ['vitesse'], c: [] } }), /\*\.gene\.fr/);
  assert.match(id([], ['doux.fr']), /\*\.doux\.fr/);
});

// Une animation simulée comme dans le navigateur : une vitesse demandée n'est lisible qu'à l'image suivante.
test('animations : arrêtée loin, relancée près, même quand les deux se suivent sans attendre', () => {
  let demarrer, image, voir;
  const e = { nodeType: 1, childElementCount: 0, isConnected: true, parentElement: null };
  const a = { animationName: 'tourne', playState: 'running', playbackRate: 1.5, pending: false, voulu: null,
    effect: { target: e, pseudoElement: null, getTiming: () => ({ iterations: Infinity }), getKeyframes: () => [{ opacity: '0' }] },
    updatePlaybackRate(v) { this.voulu = v; this.pending = true; }, poser() { if (this.pending) { this.playbackRate = this.voulu; this.pending = false; } } };
  const c = vm.createContext({ document: { getAnimations: () => [a] }, requestAnimationFrame: (f) => { image = f; }, addEventListener: (n, f) => { demarrer = f; },
    IntersectionObserver: class { constructor(f) { voir = (pres) => f([{ target: e, isIntersecting: pres, boundingClientRect: { width: 9, height: 9 } }]); } observe() {} } });
  vm.runInContext(read('calme.js'), c);
  demarrer({ target: e, animationName: 'tourne', pseudoElement: '' }); image();
  assert.equal(a.pending, false, 'position inconnue : rien');
  for (const suite of [[false], [true], [false, true, false], [true, false, true], [false], [true, false], [false, false], [true], [false, true]]) {
    suite.forEach(voir); a.poser();
    assert.equal(a.playbackRate, suite.at(-1) ? 1.5 : 0, JSON.stringify(suite));
  }
  a.playState = 'paused'; voir(false); a.poser();
  assert.equal(a.playbackRate, 1.5, 'mise en pause par le site : pas touchée');
});

// ───────── Éviter l'AV1 ─────────
test('éviter l\'AV1 : non pour l\'AV1 seulement, le reste répond comme le navigateur', async () => {
  class MediaSource { static isTypeSupported(t) { return 'vrai ' + t; } }
  class HTMLMediaElement { canPlayType(t) { return this.nom + ' ' + t; } }
  class MediaCapabilities { async decodingInfo(o) { return { supported: true, configuration: o }; } }
  class VideoDecoder { static async isConfigSupported() { return { supported: true }; } }
  const c = vm.createContext({ MediaSource, HTMLMediaElement, MediaCapabilities, VideoDecoder });
  vm.runInContext('globalThis.window = globalThis;' + read('sansav1.js'), c);
  const v = Object.assign(new HTMLMediaElement(), { nom: 'v' }), m = new MediaCapabilities();
  for (const t of ['video/mp4; codecs="av01.0.05M.08"', 'video/mp4; codecs="av01.0.08M.08, mp4a.40.2"', 'video/webm; codecs=av1', 'VIDEO/MP4; CODECS="AV01.0.00M.08"']) {
    assert.equal(MediaSource.isTypeSupported(t), false, t);
    assert.equal(v.canPlayType(t), '', t);
    assert.equal((await m.decodingInfo({ type: 'file', video: { contentType: t } })).supported, false, t);
  }
  assert.equal((await VideoDecoder.isConfigSupported({ codec: 'av01.0.05M.08' })).supported, false);
  for (const t of ['video/webm; codecs="vp09.00.40.08"', 'video/mp4; codecs="avc1.640028"', 'audio/mp4; codecs="mp4a.40.2"', 'image/avif', '', undefined]) {
    assert.equal(MediaSource.isTypeSupported(t), 'vrai ' + t);
    assert.equal(v.canPlayType(t), 'v ' + t);
    assert.equal((await m.decodingInfo({ video: { contentType: t } })).supported, true);
  }
  assert.equal((await m.decodingInfo({ audio: { contentType: 'audio/webm; codecs=opus' } })).supported, true);
  assert.equal(MediaSource.isTypeSupported.name, 'isTypeSupported');
  vm.runInContext('globalThis.window = globalThis;' + read('sansav1.js'), vm.createContext({})); // vieux navigateur : rien à changer, aucune erreur
});

test('éviter l\'AV1 : le choix de l\'utilisateur passe avant la carte, et « Ce site marche mal » ne teste pas un réglage éteint', () => {
  const fond = read('fond.js'), i = fond.indexOf('const av1Evite'), c = vm.createContext({});
  vm.runInContext(fond.slice(i, fond.indexOf('\n', i)), c);
  const f = (o) => vm.runInContext(`av1Evite(${JSON.stringify(o)})`, c);
  assert.deepEqual([{}, { carte: true }, { carte: false }, { carte: true, on: false }, { on: true }].map(f), [false, true, false, false, true]);
  const { aEssayer } = ici('enquete.js', 'aEssayer');
  assert.ok(nu(aEssayer('a.fr')).includes('av1'));
  assert.deepEqual(nu(aEssayer('a.fr', null, ['vitesse', 'av1'])), ['appris', 'listes', 'page', 'cookies', 'popups']);
  assert.deepEqual(nu(aEssayer('a.fr', null, ['vitesse', 'av1', 'appris'])), ['listes', 'page', 'cookies', 'popups']);
});

test('sites : la liste officielle sépare les sites, réunit les adresses d’un même site', () => {
  const { siteOf, domaineOf, estSuffixe } = (() => { const c = vm.createContext({}); vm.runInContext(read('suffixes.js'), c); return c.astraSites; })();
  for (const [h, site, nom] of [['www.tf1.fr', 'tf1.fr', 'tf1.fr'], ['a.b.example.co.uk', 'example.co.uk', 'example.co.uk'], ['moi.github.io', 'moi.github.io', 'github.io'], ['x.moi.blogspot.com', 'moi.blogspot.com', 'blogspot.com'],
    ['d111.cloudfront.net', 'd111.cloudfront.net', 'cloudfront.net'], ['www.abc.be', 'abc.be', 'abc.be'], ['localhost', 'localhost', 'localhost'], ['192.168.1.1', '192.168.1.1', '192.168.1.1']]) {
    assert.equal(siteOf(h), site, h);
    assert.equal(domaineOf(h), nom, h);
  }
  for (const h of ['co.uk', 'github.io', 'gouv.fr']) assert.ok(estSuffixe(h), h);
  for (const h of ['tf1.fr', 'moi.github.io', 'github.com']) assert.ok(!estSuffixe(h), h);
});

test('sites : la version courte des pages est la même partout et dit comme la longue', () => {
  const blocs = ['garde.js', 'chasseur.js'].map((f) => /\/\/ <suffixes Site>[^\n]*\n([\s\S]*?)\/\/ <\/suffixes>/.exec(read(f)));
  assert.ok(blocs.every(Boolean));
  assert.equal(blocs[0][1].replace(/\s+/g, ' '), blocs[1][1].replace(/\s+/g, ' '));
  assert.match(read('relais.js'), /\/\/ <suffixes Propriétaire>/);
});

test('masquage : une règle fine est rangée sous un indice que la page doit contenir', async () => {
  const { compilerListes } = ici('listes.js', 'compilerListes');
  const { masques: m } = nu(await compilerListes([{ texte: ['##.pub-boite > .contenu', '##a[href^="https://regie.test/clic"]', '##div[data-ad-slot-name]', '##[class][data-x] > div[id^="z"]', '##.a:not(.pub-x) .b', '#@#.pub-boite > .contenu-2'].join('\n'), regies: true }], 100));
  assert.deepEqual(Object.entries(m.complexes).find(([, l]) => l.includes('.pub-boite > .contenu'))[0], '.pub-boite');
  assert.ok(m.complexes['//regie.test'].includes('a[href^="https://regie.test/clic"]'));
  assert.deepEqual(m.libres, ['div[data-ad-slot-name]']); // « [class]… > » ferait recalculer toute la page : refusée
});

test('comptes : pub ou traceur, d’après les listes', async () => {
  const { compilerListes } = ici('listes.js', 'compilerListes');
  const { genres: g } = nu(await compilerListes([{ texte: '||regie.test^$third-party\n||reseau.test/banniere/\n', regies: true, annonces: true },
    { texte: '||mesure.test^\n||reseau.test^\n||www.mesure.test^\n', regies: true }, { texte: '||mesure.test^$third-party\n||reseau.test^$third-party\n||stats.regie.test^\n||seul.test^\n', pistage: true }], 100));
  assert.deepEqual(g.pubs.sort(), ['regie.test', 'reseau.test']);
  assert.deepEqual(g.traceurs, ['stats.regie.test']);
});

test('lien propre : retire le pistage, garde le reste, ne touche pas aux liens signés', () => {
  const { lienPropre } = ici('propre.js', 'lienPropre');
  const P = new Set(JSON.parse(read('liens.json')).find((x) => x.action.redirect).action.redirect.transform.queryTransform.removeParams);
  for (const [u, v] of [
    ['https://site.fr/a?utm_source=x&id=5&fbclid=z&q=caf%C3%A9+noir#bas', 'https://site.fr/a?id=5&q=caf%C3%A9+noir#bas'],
    ['https://www.youtube.com/watch?v=abc&si=XYZ&t=42', 'https://www.youtube.com/watch?v=abc&t=42'],
    ['https://x.com/a/status/1?s=20&t=ab', 'https://x.com/a/status/1'],
    ['https://autre.fr/?s=20&t=ab', 'https://autre.fr/?s=20&t=ab'], // « s » et « t » ne sont du pistage que chez X
    ['https://www.google.com/url?q=https%3A%2F%2Fsite.fr%2F%3Futm_source%3Da%26p%3D2&sa=D', 'https://site.fr/?p=2'],
    ['https://www.google.com/url?q=javascript:alert(1)', 'https://www.google.com/url?q=javascript:alert(1)'],
    ['https://site.fr/?foo&bar=&gclid=1', 'https://site.fr/?foo&bar=']]) assert.equal(lienPropre(u, P).propre, v);
  for (const u of ['https://b.s3.amazonaws.com/f.zip?X-Amz-Signature=ab&utm_source=m', 'https://site.fr/login?next=/a&utm_source=m', 'https://site.fr/p?code=AB12&utm_medium=mail', 'https://site.fr/checkout/3?gclid=2',
    'https://site.fr/f?token=a&utm_source=x', 'https://site.fr/x?utm_source=a#access_token=zz']) { const r = lienPropre(u, P); assert.equal(r.propre, u); assert.ok(r.protege); assert.equal(r.retires.length, 0); }
  for (const u of ['javascript:alert(1)', 'data:text/html,x', 'pas un lien']) assert.equal(lienPropre(u, P), null);
});

test('liens nettoyés en route : un lien signé passe avant le nettoyage', () => {
  const l = JSON.parse(read('liens.json')), garde = l.find((x) => x.action.type === 'allow'), rx = new RegExp(garde.condition.regexFilter, 'i');
  assert.ok(garde.priority > Math.max(...l.filter((x) => x !== garde).map((x) => x.priority || 1)));
  for (const u of ['https://a.fr/?utm_source=x&signature=1', 'https://a.fr/?token=1&utm_source=x', 'https://a.fr/?X-Amz-Signature=1']) assert.ok(rx.test(u), u);
  for (const u of ['https://a.fr/?utm_source=x&id=1', 'https://a.fr/?zipcode=1', 'https://a.fr/signature/?utm_source=x']) assert.ok(!rx.test(u), u);
});

test('comptes : l’extension ne demande que les droits dont elle se sert', () => {
  const m = JSON.parse(read('manifest.json'));
  assert.ok(!m.permissions.includes('declarativeNetRequestFeedback') && !m.permissions.includes('clipboardWrite'));
  assert.ok(!/onRuleMatchedDebug/.test(read('fond.js')));
  const cs = fs.readFileSync(path.join(__dirname, '../../AstraHub/Services/AstraBlocker.cs'), 'utf8');
  for (const f of fs.readdirSync(path.join(__dirname, '../../AstraHub/Assets/astrablocker'))) if (f !== 'listes.json') assert.ok(cs.includes(`"${f}"`), f + ' n’est pas livré par AstraHub');
});

test('mémoire : la confiance monte avec les preuves, baisse avec le temps et ce qui la contredit', () => {
  const { confianceDe: c, niveauDe } = ici('memoire.js', 'confianceDe,niveauDe'), t = 1e12, J = 86400000, v = (n, f = 0) => ({ s: Array.from({ length: n }, (_, i) => `s${i}.fr`), f, t });
  assert.ok(c(v(1), { r: { page: 1 } }, t) < c(v(3), { r: { page: 3 } }, t));
  assert.ok(c(v(2), { r: { page: 1 } }, t) < c(v(2), { r: { page: 1, popup: 1 } }, t));
  assert.ok(c(v(3, 1), { r: { piste: 3 }, k: 2 }, t) > c(v(3, 1), { r: { piste: 3 } }, t));
  assert.equal(c(v(3), {}, t + 20 * J), c(v(3), {}, t), 'rien ne change le premier mois');
  assert.ok(c(v(3), {}, t + 100 * J) < c(v(3), {}, t));
  assert.ok(c(v(3), { vu: t + 100 * J }, t + 100 * J) === c(v(3), {}, t), 'encore demandée : pas de vieillissement');
  assert.ok(c(v(3), { x: ['a.fr'] }, t) < c(v(3), { c: ['a.fr'] }, t));
  assert.equal(niveauDe(c(v(8, 1), { r: { piste: 9, page: 2 } }, t)), 'élevée');
  assert.equal(niveauDe(c(v(1), { r: { page: 1 } }, t)), 'faible');
});
test('mémoire : trois vérifications à la fois, seulement pour les pisteurs, jamais pour une raison inconnue', () => {
  const { reviserAppris: rev } = ici('memoire.js', 'reviserAppris'), J = 86400000, t = 1e12, a = {}, h = {};
  for (let i = 0; i < 9; i++) { a[`p${i}.fr`] = { s: ['a.fr', 'b.fr', 'c.fr'], f: 1, t: t - 170 * J }; h[`p${i}.fr`] = { d: 1, r: { piste: 1 }, vu: t }; }
  a['avant.fr'] = { s: ['a.fr'], f: 1, t: t - 170 * J }; h['avant.fr'] = { d: 1, r: { avant: 1 }, vu: t };
  a['popup.fr'] = { s: ['a.fr'], f: 1, t: t - 170 * J }; h['popup.fr'] = { d: 1, r: { piste: 1, popup: 1 }, vu: t };
  let r = nu(rev(a, h, t, 1));
  assert.equal(r.essayer.length, 3);
  assert.ok(r.essayer.every((x) => /^p\d/.test(x)));
  assert.deepEqual(r.oublier, []);
  for (const x of r.essayer) a[x].e = t;
  assert.deepEqual(nu(rev(a, h, t + J, 1)), { oublier: [], essayer: [], arreter: [] });
  assert.equal(nu(rev(a, h, t + 15 * J, 1)).arreter.length, 3, 'rien vu en deux semaines : la vérification s’arrête, le blocage reste');
  h['popup.fr'].x = ['a.fr', 'b.fr'];
  h['avant.fr'].vu = 0; a['avant.fr'].t = t - 200 * J;
  assert.deepEqual(nu(rev(a, h, t, 1)).oublier, [['avant.fr', 'absente'], ['popup.fr', 'site']]);
  assert.deepEqual(nu(rev(a, h, t, t - 5 * J)).oublier, [['popup.fr', 'site']], 'mémoire commencée il y a cinq jours : aucune absence prouvée');
});
test('« Ce site marche mal » : ce qui a été appris est essayé avant les listes, et seulement s’il y en a sur la page', () => {
  const { ouvrirEnquete: o, avancerEnquete: a, aEssayer } = ici('enquete.js', 'ouvrirEnquete,avancerEnquete,aEssayer');
  assert.equal(nu(aEssayer('a.fr')).includes('appris'), false);
  let r = o('a.fr', null, ['lecteur.fr'], 1, []);
  assert.deepEqual(nu(r.e.ordre).slice(0, 2), ['appris', 'listes']);
  r = a(r.e, true, [], 2);
  assert.deepEqual(nu(r.coupe.g), ['appris']);
  r = a(r.e, true, [], 3);
  assert.equal(r.fin, 'trouve');
  assert.equal(r.quoi, 'appris');
});

// Le vrai code des listes, avec un navigateur et des listes de remplacement. « pause » arrête la sauvegarde au milieu.
function bancListes(etat) {
  const src = read('fond.js'), entre = (a, b) => { const i = src.indexOf(a), j = src.indexOf(b, i); assert.ok(i >= 0 && j > i, a); return src.slice(i, j); };
  const S = { listesPub: etat }, x = { regles: 0, domaines: 1000, recues: 0, pause: null };
  const c = vm.createContext({ AbortController, console, navigator: { onLine: true }, JOUR: 86400000, LISTES_PUB: [{ nom: 'EasyList' }, { nom: 'uBlock filters' }], AVANCEES_LISTES: /^uBlock/,
    listesMem: null, regiesMem: null, codesRegies: null, codesDe: () => 1, surPannes() {}, temoinListes() {}, x,
    recevoir: async () => { x.recues++; return 'x'.repeat(9000); }, compilerListes: async () => ({ regles: [1], domaines: x.domaines, regies: [], masques: {} }),
    poserRegles: async (l) => (x.regles = l.length), garderVersion: async (t) => { if (x.pause) await x.pause; return { actuelle: t, sure: 0 }; }, rangerAvancees: async () => {},
    chrome: { declarativeNetRequest: {}, runtime: { getManifest: () => ({ version: '1.30.0' }) }, storage: { local: { get: async () => structuredClone(S), set: async (y) => { Object.assign(S, structuredClone(y)); }, remove: async (l) => { for (const k of l) delete S[k]; } } } } });
  vm.runInContext(entre('const choix =', 'const VIDE') + entre('let majEnCours = null, listesJugees', '// Listes déjà en place') + entre('const basculerListes =', '\n};') + '\n};globalThis.X={majListes,basculerListes}', c);
  return { ...c.X, S, x };
}
test('listes : coupées pendant leur sauvegarde, elles le restent', async () => {
  const b = bancListes({});
  let ouvre; b.x.pause = new Promise((r) => { ouvre = r; });
  const maj = b.majListes('choix');
  for (let i = 0; i < 50 && !b.x.regles; i++) await new Promise((r) => setImmediate(r));
  assert.equal(b.x.regles, 1);
  const coupe = b.basculerListes(false);
  await new Promise((r) => setImmediate(r));
  ouvre();
  await Promise.all([maj, coupe]);
  assert.deepEqual(nu(b.S.listesPub), { coupe: true });
  assert.equal(b.x.regles, 0);
  assert.equal(b.S.listesMasques, undefined);
});
test('listes : une alerte respecte l’attente de deux jours et refuse des listes réduites, l’utilisateur garde la main', async () => {
  const t = Date.now(), etat = { version: '1.30.0', t: t - 3600000, essai: 0, domaines: 1000, gel: t + 86400000 };
  let b = bancListes({ ...etat });
  await b.majListes('panne');
  assert.equal(b.x.recues, 0, 'attente en cours');
  await b.majListes('choix');
  assert.equal(b.S.listesPub.gel, undefined, 'demandées par l’utilisateur');
  for (const mode of ['panne', 'choix', undefined]) {
    b = bancListes({ ...etat, gel: 0, t: t - 2 * 86400000 });
    b.x.domaines = 3;
    await b.majListes(mode);
    assert.equal(b.S.listesPub.domaines, 1000, `mode ${mode}`);
    assert.equal(b.x.regles, 0);
  }
});
