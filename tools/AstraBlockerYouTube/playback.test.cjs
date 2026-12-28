const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const read = file => fs.readFileSync(path.join(__dirname, '../../AstraHub/Assets/astrablocker', file), 'utf8');
const web = 'https://a.googlevideo.com/videoplayback?id=one';
const mobile = 'https://b.googlevideo.com/videoplayback?id=two';
const request = { method: 'POST', body: new Uint8Array() };
function setup(fetch, regle) {
  const store = new Map();
  const c = {
    fetch, Response: class extends Response {}, URL, ReadableStream, AbortController,
    TextDecoder, TextEncoder, Uint8Array, ArrayBuffer, atob, btoa, structuredClone, setTimeout, clearTimeout,
    sessionStorage: { getItem: k => store.get(k), setItem: (k,v) => store.set(k,v), removeItem: k => store.delete(k) },
    location: { href: 'https://www.youtube.com/watch?v=A', reload: () => c.reloads++ },
    navigator: {}, listeners:{}, document: { addEventListener:(k,cb)=>c.listeners[k]=cb, querySelector: () => null }, reloads: 0,
    ytcfg: { get: () => ({client:{}}) }, now: 100, Date: {now: () => c.now}
  };
  c.window = c;
  vm.createContext(c);
  vm.runInContext(read('reglages-youtube.js'), c);
  regle?.(c);
  vm.runInContext(read('page.js').replace('setInterval(surveille, R.pollMs);',
    'Object.assign(window, {repareAffichage, counted, intervenu, sante, clean, signale, actif, classement, bilan, repriseLocale, nettoieFil, masqueSponsorises, surveille, note, sentinelle, recharge, recover, jouable, bloque, prepareRelay, state:()=>relay, limite});'), c);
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
// Lecteur qui dit « pub en cours » et ramène la vidéo où elle était à chaque saut, comme YouTube quand la pub est dans la vidéo.
const colle = (c, duration, lengthSeconds) => {
  let t = 7;
  const v = {tagName:'VIDEO',sauts:0,duration,currentSrc:'blob:1',videoWidth:640,readyState:4,get currentTime(){return t},set currentTime(x){this.sauts++;c.listeners.seeking({target:v});}};
  const mp = {classList:{contains:k=>k==='ad-showing'&&!v.fini},querySelector:s=>s==='video'?v:null,querySelectorAll:()=>[],getPlayerResponse:()=>({videoDetails:{videoId:'A',lengthSeconds}})};
  c.location.pathname = '/watch';
  c.document.querySelector = s => s.includes('#movie_player') ? mp : null;
  return {v, tour(n){ for(let i=0;i<n;i++){ c.now+=250; t+=.05; c.surveille(); } }};
};
test('pub refusant le saut : un seul essai, jamais de boucle', () => {
  const c = setup(), {v,tour} = colle(c, 15, '213');
  tour(40);
  assert.equal(v.sauts,1);
  assert.ok(v.muted);
  v.currentSrc = 'blob:2'; tour(10);
  assert.equal(v.sauts,2);
  v.fini = true; tour(1);
  assert.equal(v.muted,false);
});
test('pub collée dans la vidéo : la vidéo n’est jamais déplacée', () => {
  const c = setup(), {v,tour} = colle(c, 213.06, '213');
  tour(40);
  assert.equal(v.sauts,0);
});
test('vidéo ou Short qui bégaie : AstraBlocker se retire, sauf si l’utilisateur la déplace', () => {
  for (const pathname of ['/watch','/shorts/A']) {
    const c = setup(), v = {tagName:'VIDEO',currentTime:3};
    c.location.pathname = pathname;
    c.note('relais','A');
    for(let i=0;i<20;i++){ c.now+=1000; c.listeners.seeking({target:v}); }
    assert.equal(c.sante.stats.boucles,0);
    for(let i=0;i<20;i++){ c.now+=200; c.listeners.keydown(); c.listeners.seeking({target:v}); }
    assert.equal(c.sante.stats.boucles,0);
    c.now+=5000;
    for(let i=0;i<20;i++){ c.now+=200; c.listeners.seeking({target:v}); }
    assert.equal(c.sante.stats.boucles,1);
    assert.ok(!c.actif('relais','A'));
    assert.ok(c.actif('relais','B'));
  }
});
test('changement de résolution avec décodage temporairement suspendu', () => {
  const c = setup();
  const v = {currentTime:1,videoWidth:640,webkitDecodedFrameCount:10,readyState:4};
  let quality = 'medium';
  const mp = {classList:{contains:()=>false},getPlaybackQuality:()=>quality};
  c.note('relais','A');
  c.sentinelle(mp,v);
  quality = 'hd2160';
  for(let i=0;i<8;i++){
    c.now+=1000; v.currentTime++; c.sentinelle(mp,v);
  }
  assert.equal(c.reloads,0);
  assert.equal(c.sante.stats.incidents,0);
  v.videoWidth=3840; v.webkitDecodedFrameCount++;
  c.now+=1000; v.currentTime++; c.sentinelle(mp,v);
  assert.equal(c.sante.relais.ok,1);
});
test('oscillations de qualité sans images, délai borné', () => {
  const c = setup();
  const v = {currentTime:1,videoWidth:640,webkitDecodedFrameCount:10,readyState:2};
  let quality = 'medium';
  const mp = {classList:{contains:()=>false},getPlaybackQuality:()=>quality};
  c.note('relais','A');
  for(let i=0;i<17;i++){
    quality = i%2 ? 'hd2160' : 'medium';
    c.now+=1000; v.currentTime++; c.sentinelle(mp,v);
  }
  assert.equal(c.reloads,1);
});
test('aucun style forcé sur une vidéo normale ou sur une transition brève', () => {
  const c = setup();
  const writes = [];
  let opacity = '0';
  c.getComputedStyle = () => ({opacity,visibility:'visible'});
  const mp = {contains:()=>true,querySelector:()=>null,getBoundingClientRect:()=>({width:800})};
  const v = {videoWidth:800,readyState:4,currentTime:1,style:{setProperty:(...args)=>writes.push(args)}};
  const tick = () => { v.currentTime++; c.repareAffichage(mp,v); };
  tick(); tick();
  c.note('relais','A'); tick(); tick();
  c.note('recup','A'); tick(); opacity='1'; tick();
  opacity='0'; tick();
  assert.equal(writes.length,0);
  tick();
  assert.deepEqual(writes,[['opacity','1']]);
});
test('longue navigation, collections bornées et aucune préparation spéculative hors page', () => {
  const c = setup();
  for(let i=0;i<2000;i++){
    const id = 'video'+i;
    c.clean({...player(id),adSlots:[{}]});
    c.note('relais',id);
  }
  assert.equal(c.counted.size,96);
  assert.equal(c.intervenu.size,96);
  assert.equal(c.state().vid,undefined);
  assert.equal(c.sante.stats.filtres,2000);
});
test('reprise interrompue par un changement de page', () => {
  const c = setup();
  const jobs = [];
  c.setTimeout = cb => jobs.push(cb);
  c.document.querySelector = () => ({loadVideoById(){}});
  assert.ok(c.repriseLocale('A',{currentTime:12,duration:50}));
  c.location.href = 'https://www.youtube.com/watch?v=B';
  jobs.shift()();
  assert.equal(jobs.length,0);
  assert.equal(c.reloads,0);
});
test('no_ads et listes vides ne déclenchent ni compteur ni préparation', () => {
  const c = setup(() => assert.fail());
  const r = {...player('A'), no_ads:true, adSlots:[]};
  c.clean(r);
  assert.equal(c.sante.stats.filtres,0);
  assert.equal(c.state().vid,undefined);
  assert.equal(r.no_ads,true);
});
test('pause limitée et réactivation après une lecture avec images', () => {
  const c = setup();
  for(let i=0;i<3;i++) c.signale('relais',false);
  assert.equal(c.actif('relais','A'),false);
  c.now+=300001;
  assert.ok(c.actif('relais','A'));
  c.note('relais','A');
  const mp = {classList:{contains:()=>false}};
  const v = {videoWidth:100,currentTime:0,webkitDecodedFrameCount:0};
  c.sentinelle(mp,v);
  assert.equal(c.sante.relais.ok,0);
  v.currentTime++;v.webkitDecodedFrameCount++;
  c.sentinelle(mp,v);
  assert.equal(c.sante.relais.ok,1);
  assert.equal(c.sante.relais.suite,0);
});
test('la récupération classe les clients et suspend le moins fiable', async () => {
  const calls = [];
  const c = setup((url,o) => {
    const body = JSON.parse(o.body);
    const name = body.context.client.clientName;
    calls.push(name);
    return Response.json(name === 'IOS' ? {} : player(body.videoId));
  }, c => c.__astraYtReglages.clients.push({clientName:'ANDROID',clientVersion:'1'}));
  await c.recover('A'); await c.recover('B');
  assert.deepEqual(calls,['IOS','ANDROID','ANDROID']);
  c.bilan('IOS',false);
  assert.equal(c.classement().length,1);
  c.now+=300001;
  assert.equal(c.classement().length,2);
});
test('reprise locale à la même seconde et sans actualiser', () => {
  const c = setup();
  const v = {currentTime:42,duration:90,videoWidth:720,webkitDecodedFrameCount:1};
  const calls = [];
  const mp = {loadVideoById:(...args)=>calls.push(args), classList:{contains:()=>false}, querySelector:()=>v};
  c.document.querySelector = () => mp;
  const jobs = [];
  c.setTimeout = cb => jobs.push(cb);
  assert.ok(c.repriseLocale('A',v));
  jobs.shift()();
  v.currentTime++; v.webkitDecodedFrameCount++;
  jobs.shift()();
  assert.equal(c.sante.stats.reprises,1);
  assert.equal(c.reloads,0);
  assert.deepEqual(calls,[['A',42]]);
  assert.ok(!c.repriseLocale('A',v));
});
test('règles locales, refus de code et retour aux valeurs initiales', () => {
  const c = setup();
  const update = cles => c.listeners['astra-regles-yt']({detail:JSON.stringify({badges:[],cles})});
  const fil = () => c.nettoieFil([{nouveauPubRenderer:{}},{videoRenderer:{}}]);
  assert.equal(fil().length,2);
  update(['nouveauPubRenderer']);
  assert.equal(fil().length,1);
  update(['.*']);
  assert.equal(fil().length,1);
  update([]);
  assert.equal(fil().length,2);
});
test('case du fil réutilisée : rendue pour une vraie vidéo, gardée masquée pour la même pub', () => {
  const c = setup();
  let etiquette = 'Sponsorisé', href = '/pub', connecte = true;
  const style = new Map();
  const badge = { get textContent() { return etiquette; }, closest: sel => sel.includes('ytd-rich-item-renderer') ? item : null };
  const item = { dataset: {}, get isConnected() { return connecte; },
    style: { setProperty: (k, v) => style.set(k, v), removeProperty: k => style.delete(k) },
    querySelector: () => href ? { getAttribute: () => href } : null, querySelectorAll: () => etiquette ? [badge] : [] };
  c.document.querySelectorAll = () => etiquette ? [badge] : [];
  c.masqueSponsorises();
  assert.equal(style.get('display'), 'none');
  etiquette = ''; c.masqueSponsorises();
  assert.equal(style.get('display'), 'none', 'étiquette absente un instant : la pub ne réapparaît pas');
  href = ''; c.masqueSponsorises();
  assert.equal(style.get('display'), 'none', 'case vidée : on attend son nouveau contenu');
  href = '/watch?v=B'; etiquette = 'Sponsorisé'; c.masqueSponsorises();
  assert.equal(style.get('display'), 'none', 'autre pub dans la même case');
  etiquette = ''; c.masqueSponsorises();
  assert.ok(!style.has('display'));
  assert.ok(!('astraPub' in item.dataset));
  etiquette = 'Sponsored'; href = '/pub2'; c.masqueSponsorises();
  assert.equal(style.get('display'), 'none', 'la case peut être masquée de nouveau');
});
test('méthodes iPhone coupées par l’utilisateur : aucune demande, filtrage gardé', async () => {
  let demandes = 0;
  const c = setup(async () => { demandes++; throw Error('réseau'); });
  c.listeners['astra-iphone-yt']({ detail: 'non' });
  assert.ok(!c.actif('relais', 'A') && !c.actif('recup', 'A'));
  const r = c.clean({ ...player('A'), adSlots: [{}] });
  assert.ok(!('adSlots' in r));
  c.prepareRelay('A', web);
  assert.equal(await c.recover('A'), null);
  assert.equal(demandes, 0);
  c.listeners['astra-iphone-yt']({ detail: 'oui' });
  assert.ok(c.actif('relais', 'A') && c.actif('recup', 'A'));
});
test('coupure simulée en milieu de vidéo, le son déjà coupé le reste', () => {
  const c = setup();
  let ad = true;
  const v = {currentTime:5,duration:20,muted:true};
  const mp = {classList:{contains:()=>ad},querySelector:()=>v};
  c.document.querySelector = sel => sel.startsWith('#movie_player') ? mp : null;
  c.location.pathname = '/watch';
  c.surveille(); c.surveille();
  assert.equal(v.currentTime,20);
  assert.equal(c.sante.stats.pubs,1);
  ad=false; v.duration=3600; v.currentTime=530; c.surveille();
  assert.equal(v.currentTime,530);
  assert.equal(v.muted,true);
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
  const videos = () => calls.splice(0).filter(u => u.startsWith('https://'));
  Object.assign(c.state(),{webId:'one',webBase:web,url:mobile,vid:'A',until:999});
  assert.equal(await (await c.fetch(web,request)).text(),'original');
  assert.deepEqual(videos(),[mobile,web]);
  assert.ok(!c.state().broken, 'premier échec : une adresse neuve est demandée');
  await c.state().pending;
  c.state().url = mobile;
  assert.equal(await (await c.fetch(web,request)).text(),'original');
  assert.deepEqual(videos(),[mobile,web]);
  assert.ok(c.state().broken, 'second échec : relais écarté pour cette vidéo');
});
// ───────── Demande sans pub ─────────
const page = () => {
  const emis = [];
  const c = setup(undefined, c => {
    c.top = c;
    c.CustomEvent = class { constructor(type, o) { this.type = type; this.detail = o.detail; } };
    c.document.dispatchEvent = e => { if (e.type === 'astra-marque-etat') emis.push(JSON.parse(e.detail)); };
  });
  c.location.pathname = '/watch';
  const J = vm.runInContext('JSON', c);
  const demande = (videoId, plus = {}, client = 'WEB') => {
    const o = {context:{client:{clientName:client}}, playerRequest:{videoId, playbackContext:{contentPlaybackContext:{currentUrl:'/watch?v='+videoId}}, ...plus}};
    const avant = JSON.stringify(o);
    const params = JSON.parse(J.stringify(o)).playerRequest.params;
    assert.equal(JSON.stringify(o), avant, 'la demande de YouTube n’est pas modifiée');
    return params;
  };
  const reponse = (videoId, status = 'OK', plus = {}) => J.parse(JSON.stringify({...player(videoId), playabilityStatus:{status}, ...plus, pad:'x'.repeat(250)}));
  return {c, emis, demande, reponse, marque: () => c.sante.demande.marque};
};
test('demande sans pub : marque ajoutée, contenu existant gardé', () => {
  const {demande} = page();
  assert.equal(demande('A'),'eAFgAQ');
  const b = Buffer.from(demande('A',{params:'ugUEEgJmcg%3D%3D'}),'base64url');
  assert.deepEqual([...b],[186,5,4,18,2,102,114,120,1,96,1]);
  assert.equal(demande('A',{params:'eAFgAQ'}),'eAFgAQ', 'jamais deux fois');
});
test('demande sans pub : jamais sur un Short ni pour un autre client', () => {
  const {c, demande} = page();
  for (const autre of ['IOS','ANDROID','TVHTML5','WEB_CREATOR']) assert.equal(demande('A',{},autre),undefined,autre);
  assert.equal(demande('A',{params:'8AEB'}),'8AEB');
  assert.equal(demande('A',{playbackContext:{contentPlaybackContext:{currentUrl:'/shorts/A'}}}),undefined);
  c.location.pathname = '/shorts/A';
  assert.equal(demande('A'),undefined);
});
test('demande sans pub : aussi sur YouTube Music, le site mobile et les vidéos intégrées', () => {
  const {demande} = page();
  for (const client of ['WEB_REMIX','MWEB','WEB_EMBEDDED_PLAYER']) assert.equal(demande('A',{},client),'eAFgAQ',client);
});
test('autre méthode que « params » : posée le temps de la demande, jamais sur un Short', () => {
  const {c} = page();
  const J = vm.runInContext('JSON', c);
  c.listeners['astra-marques-yt']({detail:JSON.stringify({liste:['@pyv','@inconnue'],bonne:'@pyv'})});
  assert.equal(c.sante.demande.marque,'@pyv');
  const o = {context:{client:{clientName:'WEB_REMIX'}},videoId:'A',playbackContext:{contentPlaybackContext:{}}};
  const avant = JSON.stringify(o);
  assert.deepEqual(JSON.parse(J.stringify(o)).playbackContext.adPlaybackContext,{pyv:true});
  assert.equal(JSON.stringify(o),avant,'la demande de YouTube n’est pas modifiée');
  assert.equal(JSON.parse(J.stringify({...o,params:'8AEB'})).playbackContext.adPlaybackContext,undefined);
});
test('réponses groupées ou préchargées avec un lien : pubs retirées', () => {
  const c = vm.runInContext('JSON', page().c), pad = 'x'.repeat(250);
  const pub = () => ({...player('A'),adPlacements:[{}],adSlots:[{}],playerAds:[{}]});
  const groupe = c.parse(JSON.stringify([{playerResponse:pub()},{pad}]));
  const lien = c.parse(JSON.stringify({endpoint:{watchEndpoint:{videoId:'A',unserializedPrefetchData:{playerResponse:pub()}}},pad}));
  for (const q of [groupe[0].playerResponse, lien.endpoint.watchEndpoint.unserializedPrefetchData.playerResponse]) assert.ok(q.videoDetails && !q.adPlacements && !q.adSlots && !q.playerAds);
  for (const f of ['page.js','reglages-youtube.js']) assert.match(read(f), /player\|next\|reel\|get_watch/);
});
test('marque refusée : la suivante sert la même vidéo et devient la bonne', () => {
  const {emis, demande, reponse, marque} = page();
  demande('A'); reponse('A','UNPLAYABLE');
  assert.equal(demande('A'),'-AIB');
  reponse('A');
  assert.equal(marque(),'-AIB');
  assert.deepEqual(emis.at(-1),{bonne:'-AIB'});
});
test('premier code fermé par YouTube : les suivants, faits d’autres champs, prennent la place', () => {
  const {c, demande, reponse, marque} = page();
  const champs = m => Buffer.from(m, 'base64url').toString('hex');
  for (let i = 0; i < 2; i++) { demande('v'+i); reponse('v'+i,'OK',{adSlots:[{}]}); }
  assert.equal(marque(),'-AIB');
  assert.equal(champs(demande('w')),'f80201');
  for (let i = 0; i < 2; i++) { demande('x'+i); reponse('x'+i,'OK',{adSlots:[{}]}); }
  assert.equal(marque(),'2AUB');
  assert.equal(champs(demande('y')),'d80501');
  reponse('y');
  assert.ok(c.actif('demande','z'), 'la demande sans pub reste en service');
});
test('vidéo vraiment indisponible : la marque n’est pas mise en cause', () => {
  const {emis, demande, reponse, marque, c} = page();
  demande('A'); reponse('A','ERROR');
  demande('A'); reponse('A','ERROR');
  assert.equal(demande('A'),undefined);
  reponse('A','ERROR');
  assert.equal(marque(),'eAFgAQ');
  assert.equal(c.sante.demande.echec,0);
  assert.deepEqual(emis,[]);
});
test('plus aucune marque : relais disponible, nouvelles marques demandées puis utilisées', () => {
  const {c, emis, demande, reponse, marque} = page();
  const { marques, echecsMax } = c.__astraYtReglages.demande;
  for (let i = 0; i < marques.length * echecsMax; i++) { demande('v'+i); reponse('v'+i,'OK',{adSlots:[{}]}); }
  assert.deepEqual(emis,[{panne:true}]);
  assert.ok(!c.actif('demande','A') && c.actif('relais','A'));
  assert.equal(demande('A'),undefined);
  // « 8AEB » (Short), un protobuf tronqué et du texte quelconque sont refusés.
  c.listeners['astra-marques-yt']({detail:JSON.stringify({liste:['8AEB','ogUF','<script>','eAFgAQ','aAE'],bonne:null})});
  assert.equal(marque(),'aAE');
  assert.equal(demande('A'),'aAE');
});
test('liste publique : seules les marques de YouTube, hors commentaires', () => {
  const src = read('fond.js');
  const debut = src.indexOf('const MARQUE_RX'), fin = src.indexOf('let chercheEnCours');
  assert.ok(debut > 0 && fin > debut);
  const marques = vm.runInNewContext(src.slice(debut, fin) + ';marquesDans');
  assert.deepEqual([...marques([
    'www.youtube.com##+js(x, +={"params":"eAFgAQ"})',
    'www.youtube.com##+js(x, +={"params":"oAEBogYBLg%3D%3D"})',
    '! www.youtube.com##+js(x, +={"params":"commentaire"})',
    'autre.com##+js(x, +={"params":"ailleurs"})',
    'www.youtube.com##+js(x, .client[?.clientName=="WEB"]+={"clientScreen":"CHANNEL"})',
    'www.youtube.com##+js(x, .client+={"clientScreen":"AUTRE"})',
  ].join('\n'))],['eAFgAQ','oAEBogYBLg','@chaine']);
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
// ───────── Listes publiques ─────────
globalThis.scheduler ??= { postTask: async (f) => f() }; // présent dans le navigateur, pas dans Node
const { compilerListes, masquesPour } = require('../../AstraHub/Assets/astrablocker/listes.js');
const masques = m => ({ ...m, jetons: new Set(m.jetons), sansGen: new Set(m.sansGen), sansTout: new Set(m.sansTout) });
test('listes publiques : domaines, options, exceptions et règles non traduisibles', async () => {
  const texte = ['! commentaire', '||pub.example^', '||tiers.example^$third-party', '/bandeau/pub.js$script,domain=a.fr|~b.a.fr', '@@||pub.example/ok.js$script',
    '||x.example^$removeparam=y', '/ads[0-9]+/', '||youtube.com/api^', '||annule.example^', '||annule.example^$badfilter', '||pop.example^$popup', '*$script'].join('\n');
  const { regles, regies } = await compilerListes([{ texte, regies: true }], 100);
  const c = regles.map(r => [r.action.type, r.condition]);
  assert.deepEqual(c, [
    ['block', { requestDomains: ['pub.example'] }],
    ['block', { domainType: 'thirdParty', requestDomains: ['tiers.example'] }],
    ['allow', { resourceTypes: ['script'], urlFilter: '||pub.example/ok.js' }],
    ['block', { resourceTypes: ['script'], urlFilter: '/bandeau/pub.js', initiatorDomains: ['a.fr'], excludedInitiatorDomains: ['b.a.fr'] }],
  ]);
  assert.ok(regles[2].priority > regles[0].priority);
  assert.deepEqual(regies, ['pub.example', 'pop.example']);
});
test('listes publiques : masques par site, toutes extensions, exceptions et place limitée', async () => {
  const texte = ['##.pub-vide', '###bloc', 'site.*##.encart', 'site.fr#@#.pub-vide', 'autre.fr##div:has-text(pub)', '@@||calme.fr^$generichide', '||a.example^$image', '||b.example^$script'].join('\n');
  const r = await compilerListes([{ texte }], 1), m = masques(r.masques);
  assert.equal(r.regles.length, 1); assert.equal(r.laissees, 1);
  for (const h of ['www.site.com', 'site.co.uk']) assert.deepEqual(masquesPour(m, h).css, ['.encart']);
  assert.ok(masquesPour(m, 'site.fr').non.has('.pub-vide'));
  assert.deepEqual(masquesPour(m, 'autre.fr').css, []);
  assert.equal(masquesPour(m, 'calme.fr').generique, false);
});
test('grandes listes : site ouvrable, sous-domaine pisteur bloqué chez lui, hébergeurs et exceptions épargnés', async () => {
  const texte = ['||regie.example^', '||track.boutique.example^', '||duckdns.org^', '||moi.duckdns.org^', '||www.vitrine.example^', '||grace.example^', '@@||grace.example^|', '||deja.example^', '||a.deja.example^'].join('\n');
  const { regles, regies } = await compilerListes([{ texte: '||deja.example^' }, { texte, domaines: true }], 100);
  assert.deepEqual(regles.map(r => r.condition), [
    { requestDomains: ['deja.example'] },
    { domainType: 'thirdParty', requestDomains: ['regie.example', 'moi.duckdns.org', 'www.vitrine.example'] },
    { requestDomains: ['track.boutique.example'] },
  ]);
  assert.deepEqual(regies, []);
});

// ───────── Pisteurs reconnus à leur conduite ─────────
const { jugerReponse, noterPiste, estIdentifiant } = require('../../AstraHub/Assets/astrablocker/apprentissage.js');
const rep = (type, h = {}, o = {}) => ({ type, method: 'GET', statusCode: 200, url: 'https://t.example/p', responseHeaders: Object.entries(h).map(([name, value]) => ({ name, value })), ...o });
test('pisteur : identifiant et réponse vide, jamais une réponse utile ni un cookie technique', () => {
  const id = 'uid=k3J9xPq81LmZ0aQw';
  assert.equal(jugerReponse(rep('image', { 'Content-Length': '43' }), id), 'piste');
  assert.equal(jugerReponse(rep('ping', {}, { statusCode: 204, url: 'https://t.example/b?visitor_id=Zx81kPq20LmNs7' })), 'piste');
  assert.equal(jugerReponse(rep('image', { 'Content-Length': '43' })), '');
  assert.equal(jugerReponse(rep('image', { 'Content-Length': '43' }), '__cf_bm=k3J9xPq81LmZ0aQw'), '');
  assert.equal(jugerReponse(rep('xmlhttprequest', {}, { method: 'OPTIONS', statusCode: 204 }), id), '');
  assert.equal(jugerReponse(rep('image', { 'Content-Length': '9000' }), id), 'utile');
  assert.equal(jugerReponse(rep('font', { 'Content-Length': '90' }), id), 'utile');
  for (const v of ['true', '1798200662397', 'aaaaaaaaaaaaaaaa1', 'fr-FR']) assert.equal(estIdentifiant(v), false);
});
test('pisteur : trois sites différents, et un serveur utile une fois ne l\'est jamais', () => {
  const p = {};
  assert.deepEqual(['a.fr', 'a.fr', 'b.fr', 'c.fr'].map(s => noterPiste(p, 't.example', s, 'piste', 1)), [false, false, false, true]);
  assert.deepEqual(['a.fr', 'b.fr'].map(s => noterPiste(p, 'cdn.example', s, 'piste', 1)), [false, false]);
  noterPiste(p, 'cdn.example', 'b.fr', 'utile', 1);
  assert.equal(noterPiste(p, 'cdn.example', 'c.fr', 'piste', 1), false);
});
