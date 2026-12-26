// Modules de la 1.19 : réparations publiées, règles avancées, bouclier, numérotation des directs Twitch.
const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const read = (f) => fs.readFileSync(path.join(__dirname, '../../AstraHub/Assets/astrablocker', f), 'utf8');
const ici = (f, noms, plus = {}) => {
  const c = vm.createContext({ URL, TextEncoder, TextDecoder, ...plus });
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

test('règles avancées : rien qui vienne d’une liste n’est exécuté comme du code', () => {
  const { compilerAvancees, reunirAvancees } = ici('avancees.js', 'compilerAvancees, reunirAvancees');
  const { m } = compilerAvancees([['a.test##+js(set, pub, false)', 'a.test##+js(trusted-set-cookie, a, 1)', 'a.test##+js(rpnt, script, x, y)', 'a.test##^script:has-text(x)',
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
