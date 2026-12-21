const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const read = file => fs.readFileSync(path.join(__dirname, '../../AstraHub/Assets/astrablocker', file), 'utf8');
const web = 'https://a.googlevideo.com/videoplayback?id=one';
const mobile = 'https://b.googlevideo.com/videoplayback?id=two';
const request = { method: 'POST', body: new Uint8Array() };
function setup(fetch) {
  const store = new Map();
  const c = {
    fetch, Response: class extends Response {}, URL, ReadableStream, AbortController,
    TextDecoder, TextEncoder, Uint8Array, ArrayBuffer, atob, setTimeout, clearTimeout,
    sessionStorage: { getItem: k => store.get(k), setItem: (k,v) => store.set(k,v), removeItem: k => store.delete(k) },
    location: { href: 'https://www.youtube.com/watch?v=A', reload: () => c.reloads++ },
    navigator: {}, document: { querySelector: () => null }, reloads: 0,
    ytcfg: { get: () => ({client:{}}) }, now: 100, Date: {now: () => c.now}
  };
  c.window = c;
  vm.createContext(c);
  vm.runInContext(read('reglages-youtube.js'), c);
  vm.runInContext(read('page.js').replace('setInterval(surveille, R.pollMs);',
    'Object.assign(window, {note, sentinelle, recharge, recover, jouable, bloque, prepareRelay, state:()=>relay, limite});'), c);
  return c;
}
const player = id => ({playabilityStatus:{status:'OK'}, videoDetails:{videoId:id},
  streamingData:{serverAbrStreamingUrl:mobile, expiresInSeconds:1, formats:[{width:1280,url:mobile}]},
  playerConfig:{mediaCommonConfig:{mediaUstreamerRequestConfig:{videoPlaybackUstreamerConfig:'YQ=='}}}});
test('statut OK sans vidéo exploitable ou pour un autre titre', () => {
  const c = setup();
  assert.ok(c.jouable(player('A'),'A'));
  assert.ok(!c.jouable(player('B'),'A'));
  const r = player('A');
  r.streamingData.formats = [{mimeType:'audio/mp4',url:mobile}];
  assert.ok(!c.jouable(r,'A'));
  c.document.querySelector = () => ({getPlayerResponse(){throw Error()}});
  assert.ok(c.bloque());
});
test('requêtes simultanées partagées puis expiration réelle', async () => {
  let n = 0;
  const c = setup(() => {n++; return Response.json(player('A'));});
  const p = c.recover('A');
  assert.equal(p,c.recover('A'));
  assert.ok(await p);
  await c.recover('A');
  assert.equal(n,1);
  c.now += 1000;
  await c.recover('A');
  assert.equal(n,2);
});
test('pas de rechargement sur une autre page, sans stockage ou en boucle', () => {
  const c = setup();
  c.recharge('B');
  c.sessionStorage.setItem = () => {throw Error()};
  c.recharge('A');
  assert.equal(c.reloads,0);
  const d = setup();
  d.recharge('A'); d.recharge('A');
  assert.equal(d.reloads,1);
});
test('image figée malgré le son, pause et arrière-plan exclus', () => {
  const c = setup();
  const v = {currentTime:0, videoWidth:1280, webkitDecodedFrameCount:1};
  const tick = () => {c.now += 6000; v.currentTime++; c.sentinelle({classList:{contains:()=>false}},v);};
  c.note('relais','A');
  tick(); v.webkitDecodedFrameCount++; tick(); tick();
  c.document.hidden=true; tick(); tick();
  c.document.hidden=false; v.paused=true; tick(); tick();
  v.paused=false; tick(); tick();
  assert.equal(c.reloads,0);
  tick(); assert.equal(c.reloads,1);
});
test('nouvelle lecture du même titre, réponse précédente tardive ignorée', async () => {
  const pending = [];
  const c = setup(() => new Promise(resolve => pending.push(resolve)));
  c.prepareRelay('A',web);
  const old = c.state();
  c.prepareRelay('A',web+'2');
  pending[0](Response.json(player('A')));
  await old.pending;
  assert.equal(c.state().url,undefined);
  pending[1](Response.json(player('A')));
  await c.state().pending;
  assert.equal(c.state().url,mobile);
});
for (const bytes of [[],[20,5,1],[57,2,8,5]]) test('retour web sur relais invalide ' + bytes, async () => {
  const calls = [];
  const c = setup(url => {calls.push(url);return new Response(url === web ? 'original' : Uint8Array.from(bytes));});
  Object.assign(c.state(),{webId:'one',webBase:web,url:mobile,vid:'A',until:999});
  assert.equal(await (await c.fetch(web,request)).text(),'original');
  assert.deepEqual(calls,[mobile,web]);
  assert.ok(c.state().broken);
});
test('annulation du lecteur respectée, sans relance', async () => {
  const c = setup(() => assert.fail());
  Object.assign(c.state(),{webId:'one',webBase:web,url:mobile,vid:'A',until:999});
  await assert.rejects(c.fetch(web,{...request,signal:AbortSignal.abort()}),{name:'AbortError'});
  assert.ok(!c.state().broken);
});
test('délai dépassé, requête interrompue', async () => {
  const c = setup();
  await assert.rejects(c.limite(10,null,s=>new Promise((_,reject)=>s.onabort=()=>reject(s.reason))),{name:'AbortError'});
});
