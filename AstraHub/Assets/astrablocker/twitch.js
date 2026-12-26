// AstraBlocker — pubs des directs Twitch (monde de la page, avant ses scripts).
// Twitch colle ses pubs dans le direct lui-même : rien à bloquer sur le réseau. La liste des morceaux à lire dit pourtant quand une
// pub est collée (« stitched »). Trois secours, dans l'ordre :
//   1. le même direct, demandé comme le ferait une autre application de Twitch : celle des téléphones n'a pas les coupures pub ;
//   2. la rediffusion publique du direct en cours, que Twitch enregistre sans pub avec quelques secondes de retard. Réservée aux
//      abonnés de la chaîne, elle est refusée par Twitch et n'est pas utilisée ;
//   3. à défaut, la pub passe sans le son ni l'image, et ce qu'il en reste en mémoire est sauté dès qu'une version sans pub arrive.
// Ces demandes sont faites sans compte : l'identité de l'utilisateur n'est jamais lue ni envoyée.
(() => {
  'use strict';
  if (window.__astraTwitch || typeof Worker !== 'function') return;
  Object.defineProperty(window, '__astraTwitch', { value: true });
  const dire = (k) => { try { document.dispatchEvent(new CustomEvent('astrablocker', { detail: k })); } catch (_) { /* rien */ } };

  // Exécuté dans le lecteur de Twitch (un « worker ») : n'utilise rien d'extérieur.
  const dansLecteur = () => {
    const vrai = self.fetch, CLIENT = 'kimne78kx3ncx6brgo4mv6wki5h1ko';
    const appareil = Array.from(crypto.getRandomValues(new Uint8Array(16)), (x) => x.toString(16).padStart(2, '0')).join('');
    // Mesuré le 26/12/2026 sur de vraies coupures : 17 formes sur 19 avaient la pub, « mobile_player » jamais. « embed » en a presque
    // toujours une. « autoplay » est limité à 360p : seulement si rien d'autre ne va.
    const SURS = [['mobile_player', 'ios'], ['mobile_player', 'android']];
    const AUTRES = [['site', 'web'], ['popout', 'web'], ['tv_player', 'tizen'], ['playstation', 'playstation'], ['autoplay', 'android']];
    const cle = (g) => g.join('/');
    // Pub collée : la marque de Twitch, ou à défaut un morceau dont le titre n'est pas « live » alors que ceux du direct le sont.
    const MARQUE = /stitched|CLASS="twitch-[a-z-]*\bad\b/i;
    const enPub = (t) => MARQUE.test(t) || (/^#EXTINF:[\d.]+,live/m.test(t) && /^#EXTINF:[\d.]+,(?!live)[^\s]/m.test(t));
    const variantes = new Map(); // adresse d'une qualité -> { d: direct, r: définition, f: images/s, c: codec }
    const directs = new Map();
    const lire = (texte) => {
      const l = texte.replace(/\r/g, '').split('\n'), v = [];
      for (let i = 0; i < l.length - 1; i++) {
        if (!l[i].startsWith('#EXT-X-STREAM-INF') || !l[i + 1].startsWith('https://')) continue;
        const a = (n) => (new RegExp('[:,]' + n + '=("[^"]*"|[^,]*)').exec(l[i]) || ['', ''])[1].replace(/"/g, '');
        v.push({ u: l[i + 1].trim(), r: a('RESOLUTION'), f: Math.round(Number(a('FRAME-RATE')) || 0), c: a('CODECS').slice(0, 3) });
      }
      return v;
    };
    // Juste avant une pub, Twitch annonce ses deux premiers morceaux à charger d'avance, derrière une coupure, sans encore marquer la
    // liste : le lecteur en jouait quatre secondes. Ce qui est annoncé derrière une coupure n'est donc pas donné ; si c'est du direct,
    // il revient dans la liste suivante comme un morceau ordinaire.
    const sansAnnonce = (texte) => {
      if (!texte.includes('#EXT-X-TWITCH-PREFETCH:')) return texte;
      const l = texte.replace(/\r/g, '').split('\n');
      let der = l.length - 1;
      while (der >= 0 && !l[der].startsWith('#EXTINF:')) der--;
      const c = l.indexOf('#EXT-X-DISCONTINUITY', der + 1);
      return c < 0 ? texte : l.filter((x, i) => i < c || !(x === '#EXT-X-DISCONTINUITY' || x.startsWith('#EXT-X-TWITCH-PREFETCH') || x.startsWith('#EXT-X-MAP:'))).join('\n');
    };
    // Pub finie mais encore marquée dans la liste : ses morceaux sont retirés s'il y a déjà du direct derrière. Vide sinon.
    const propre = (texte, assez = 3) => {
      texte = sansAnnonce(texte);
      if (!enPub(texte)) return texte;
      const l = texte.replace(/\r/g, '').split('\n'), seg = [];
      let debut = -1, seq = -1;
      for (let i = 0; i < l.length; i++) {
        if (l[i].startsWith('#EXT-X-MEDIA-SEQUENCE:')) seq = i;
        else if (/^#EXT-X-(PROGRAM-DATE-TIME|DISCONTINUITY$|DATERANGE)/.test(l[i])) { if (debut < 0) debut = i; } else if (l[i].startsWith('#EXTINF:')) { seg.push({ i: debut < 0 ? i : debut, vrai: /,live/.test(l[i]) }); debut = -1; }
      }
      const der = seg.map((x) => x.vrai).lastIndexOf(false);
      if (seq < 0 || seg.length - 1 - der < assez) return '';
      const n = Number(l[seq].slice(22));
      if (!Number.isFinite(n)) return '';
      return l.filter((x, i) => (i < seg[0].i || i >= seg[der + 1].i) && !(x.startsWith('#EXT-X-DATERANGE:') && /stitched|twitch-ad/i.test(x))).map((x) => (x === l[seq] ? '#EXT-X-MEDIA-SEQUENCE:' + (n + der + 1) : x)).join('\n');
    };
    // Durée de pub donnée au lecteur depuis le début de cette pub (chaque morceau compté une fois, par son numéro : son
    // adresse change quand le lecteur change de qualité).
    const compter = (d, texte) => {
      const l = texte.replace(/\r/g, '').split('\n');
      if (d.etat !== 'muette') { d.vus = new Set(); d.duree = 0; }
      let n = 0;
      for (const x of l) {
        if (x.startsWith('#EXT-X-MEDIA-SEQUENCE:')) n = Number(x.slice(22)) || 0;
        if (!x.startsWith('#EXTINF:')) continue;
        if (!/,live/.test(x) && !d.vus.has(n)) { d.vus.add(n); d.duree += parseFloat(x.slice(8)) || 0; }
        n++;
      }
    };
    const surface = (r) => { const m = /^(\d+)x(\d+)$/.exec(r); return m ? m[1] * m[2] : 0; };
    const JETON = '(params: {platform: $platform, playerBackend: "mediaplayer", playerType: $playerType})';
    const REQ = 'query PlaybackAccessToken_Template($login: String!, $playerType: String!, $platform: String!) { streamPlaybackAccessToken' + JETON.replace('(', '(channelName: $login, ') + ' { value signature } }';
    const REQ_VOD = 'query PlaybackAccessToken_Template($vodID: ID!, $playerType: String!, $platform: String!) { videoPlaybackAccessToken' + JETON.replace('(', '(id: $vodID, ') + ' { value signature } }';
    const demande = async (query, variables) => (await (await vrai('https://gql.twitch.tv/gql', { method: 'POST', credentials: 'omit', headers: { 'Client-ID': CLIENT, 'X-Device-Id': appareil },
      body: JSON.stringify({ query, variables }) })).json()).data;
    const maitre = async (u) => {
      const r = await vrai(u.href);
      if (!r.ok) throw new Error('refus');
      const v = lire(await r.text());
      if (!v.length) throw new Error('vide');
      return { t: Date.now(), v };
    };
    const ouvre = async (d, genre, plateforme) => {
      const t = (await demande(REQ, { login: d.nom, playerType: genre, platform: plateforme })).streamPlaybackAccessToken, u = new URL(d.adresse);
      u.searchParams.set('sig', t.signature);
      u.searchParams.set('token', t.value);
      u.searchParams.delete('parent_domains');
      u.searchParams.delete('play_session_id');
      return maitre(u);
    };
    // La qualité la plus proche de celle regardée, dans le même codec : le lecteur n'en change pas en route.
    const choisir = (x, v) => v.filter((y) => y.r && y.c === x.c)
      .sort((a, b) => Math.abs(surface(a.r) - surface(x.r)) - Math.abs(surface(b.r) - surface(x.r)) || Math.abs(a.f - x.f) - Math.abs(b.f - x.f))[0];
    // Liste de cette session. Vide : elle a une pub aussi, ou rien de lisible.
    const liste = async (x, e) => {
      const v = choisir(x, e.v);
      if (!v) return '';
      const r = await vrai(v.u);
      if (!r.ok) throw new Error('fini');
      const t = propre(await r.text(), x.d.etat === 'muette' ? 1 : 3); // pub à l'écran : le premier morceau de direct suffit
      return t && { t, plein: surface(v.r) >= surface(x.r) * 0.8 };
    };
    // ───────── La rediffusion publique du direct en cours ─────────
    const ouvreRediff = async (d) => {
      const s = (await demande('query($login: String!) { user(login: $login) { stream { archiveVideo { id status } } } }', { login: d.nom })).user.stream;
      if (!s || !s.archiveVideo || s.archiveVideo.status !== 'RECORDING') return null;
      const id = s.archiveVideo.id, t = (await demande(REQ_VOD, { vodID: id, playerType: 'site', platform: 'web' })).videoPlaybackAccessToken;
      const u = new URL('https://usher.ttvnw.net/vod/' + encodeURIComponent(id) + '.m3u8'), codecs = new URL(d.adresse).searchParams.get('supported_codecs');
      for (const [k, v] of [['allow_source', 'true'], ['player_backend', 'mediaplayer'], ['playlist_include_framerate', 'true'], ['sig', t.signature], ['token', t.value]]) u.searchParams.set(k, v);
      if (codecs) u.searchParams.set('supported_codecs', codecs);
      return maitre(u); // réservée aux abonnés : Twitch refuse ici, et on en reste là
    };
    // Derniers morceaux de la rediffusion, présentés comme un direct. Sa liste contient tout depuis le début (jusqu'à 1 Mo) : lue une
    // fois en entier, ensuite seulement la fin.
    const suite = async (q) => {
      const h = q.octets ? { headers: { Range: 'bytes=' + q.octets + '-' } } : undefined, r = await vrai(q.u, h);
      if (r.status === 416) return; // rien de neuf
      if (!r.ok) throw new Error('fini');
      let t = await r.text();
      if (r.status !== 206) { q.seg = []; q.n = 0; q.carte = ''; q.octets = 0; }
      t = t.slice(0, t.lastIndexOf('\n') + 1); // une ligne coupée attend la prochaine lecture
      let date = NaN, duree = 0, lu = 0, place = 0;
      for (const x of t.split('\n')) {
        place += x.length + 1;
        if (x.startsWith('#EXT-X-PROGRAM-DATE-TIME:')) date = Date.parse(x.slice(25));
        else if (x.startsWith('#EXT-X-MAP:')) q.carte = x.replace(/URI="([^"]+)"/, (_, a) => 'URI="' + new URL(a, q.u).href + '"');
        else if (x.startsWith('#EXTINF:')) duree = parseFloat(x.slice(8)) || 0;
        else if (x && x[0] !== '#') { q.seg.push({ n: q.n++, date, duree, carte: q.carte, u: new URL(x.trim(), q.u).href }); if (q.seg.length > 8) q.seg.shift(); date = NaN; lu = place; }
      }
      q.octets += lu;
    };
    const rediffusion = async (x, texte) => {
      const d = x.d;
      if (!d.rediff || (d.rediff.vide && Date.now() - d.rediff.t > 60000) || Date.now() - d.rediff.t > 900000) {
        const f = d.rediff = { t: Date.now(), vide: false, e: null };
        f.e = ouvreRediff(d).catch(() => null).then((e) => { if (!e) f.vide = true; return e; });
      }
      const e = await d.rediff.e, q = e && choisir(x, e.v);
      if (!q) return null;
      try { if (!q.seg) { q.seg = []; q.n = 0; q.octets = 0; q.carte = ''; } if (Date.now() - (q.lu || 0) > 1500) { q.lu = Date.now(); await suite(q); } } catch (_) { d.rediff = null; return null; }
      let seg = q.seg.filter((y) => Number.isFinite(y.date) && y.duree);
      if (!seg.length) return null;
      // Au démarrage, le lecteur prend toute la liste : un seul morceau (dix secondes) suffit à lancer l'image, plus ferait du retard.
      // Deux s'il vient à peine de se terminer : le suivant n'arriverait pas à temps.
      if (!d.dernier && !e.depart) { const f = seg[seg.length - 1], frais = Date.now() - f.date - f.duree * 1000 < 4000; e.depart = (frais && seg[seg.length - 2] || f).date; }
      if (e.depart) seg = seg.filter((y) => y.date >= e.depart - 1000);
      if (!seg.length) return null;
      const l = ['#EXTM3U', '#EXT-X-VERSION:' + (q.carte ? 6 : 3), '#EXT-X-TARGETDURATION:' + ((/#EXT-X-TARGETDURATION:(\d+)/.exec(texte) || [])[1] || 6), '#EXT-X-MEDIA-SEQUENCE:' + seg[0].n];
      let carte = '';
      for (const y of seg) {
        if (y.carte !== carte) { l.push(y.carte); carte = y.carte; }
        l.push('#EXT-X-PROGRAM-DATE-TIME:' + new Date(y.date).toISOString(), '#EXTINF:' + y.duree.toFixed(3) + ',live', y.u);
      }
      return ['rediff', l.join('\n') + '\n'];
    };
    // Une version du direct : la session déjà ouverte, puis une neuve. Twitch met souvent sa pub de démarrage dans toutes les
    // sessions ouvertes au même moment, et plus dans celles ouvertes juste après : en garder une seule, c'était rester coincé avec
    // sa pub jusqu'au bout. Les essais s'espacent (1 s, 1,5 s, 2,5 s, puis 4 s) pour ne pas harceler Twitch.
    const essaie = async (x, g) => {
      const d = x.d, c = cle(g), e = d.autres.get(c);
      if (e && Date.now() - e.t < 600000) {
        try { const t = await liste(x, e); if (t) return { g, s: c + e.t, ...t }; } catch (_) { d.autres.delete(c); }
      }
      const k = d.rate.get(c) || { n: 0, t: 0 };
      if (k.t > Date.now()) return null;
      d.rate.set(c, { n: k.n + 1, t: Date.now() + [1000, 1500, 2500, 4000][Math.min(k.n, 3)] });
      try {
        const n = await ouvre(d, ...g), t = await liste(x, n);
        if (t || !d.autres.has(c)) d.autres.set(c, n);
        if (t) { d.rate.delete(c); return { g, s: c + n.t, ...t }; }
      } catch (_) { /* version suivante */ }
      return null;
    };
    // Plusieurs versions ensemble : la première sans pub en pleine qualité gagne. Une version en petite qualité attend un peu les autres.
    const course = (x, genres) => new Promise((fini) => {
      let reste = genres.length, mieux = null;
      const rend = (r) => { if (r) x.d.bon = r.g; fini(r); };
      for (const g of genres) essaie(x, g).catch(() => null).then((r) => {
        if (r && r.plein) return rend(r);
        if (r && !mieux) { mieux = r; setTimeout(() => rend(r), 600); }
        return --reste || rend(mieux);
      });
      setTimeout(() => rend(mieux), 4000); // réseau lent : le lecteur n'attend pas davantage
    });
    // Même direct, sans la pub. La version qui marchait d'abord, puis celles qui n'ont pas de coupures, puis les autres.
    const sansPub = async (x, vite) => {
      const d = x.d;
      let r = null;
      if (d.bon) { r = await essaie(x, d.bon); if (!r) d.bon = null; }
      if (!r) r = await course(x, SURS);
      if (!r && !vite) r = await course(x, AUTRES);
      return r && [r.s, r.t];
    };
    // Chaque version du direct numérote ses morceaux à sa façon. Passer de l'une à l'autre ferait reculer les numéros, et le lecteur
    // s'arrêterait : la nouvelle liste est renumérotée pour que son premier morceau pas encore vu suive le dernier donné.
    // Chaque changement est une coupure pour le lecteur. Toutes celles encore visibles dans la liste y restent, avec leur rang : n'y
    // laisser que la dernière lui faisait ranger un passage sur deux au mauvais endroit, et l'image se figeait.
    const numeroter = (d, source, texte) => {
      const l = texte.replace(/\r/g, '').split('\n'), seg = [];
      let seq = 0, ligneSeq = -1, date = NaN, debut = -1, avance = 0, rupture = false;
      for (let i = 0; i < l.length; i++) {
        const x = l[i];
        if (x.startsWith('#EXT-X-MEDIA-SEQUENCE:')) { seq = Number(x.slice(22)); ligneSeq = i; } else if (x.startsWith('#EXT-X-PROGRAM-DATE-TIME:')) { date = Date.parse(x.slice(25)); if (debut < 0) debut = i; } else if (x === '#EXT-X-DISCONTINUITY') { rupture = true; if (debut < 0) debut = i; } else if (x.startsWith('#EXTINF:')) {
          const duree = (parseFloat(x.slice(8)) || 2) * 1000;
          seg.push({ i: debut < 0 ? i : debut, date, duree, fin: i + 1, rupture });
          rupture = false;
          date += duree;
          debut = -1;
        } else if (x.startsWith('#EXT-X-TWITCH-PREFETCH:')) avance++;
      }
      if (ligneSeq < 0 || !seg.length || !Number.isFinite(seq)) return null;
      const der = seg[seg.length - 1];
      if (d.source !== source) {
        d.decalage = 0;
        d.coupure = -1;
        if (d.dernier) {
          let k = Number.isFinite(d.dernier.fin) ? seg.findIndex((x) => (x.duree > 5000 ? x.date + x.duree > d.dernier.fin + 1000 : x.date >= d.dernier.fin - x.duree / 2)) : seg.length - 1;
          // Morceaux longs de la rediffusion, tous déjà donnés : le dernier est rejoué plutôt que de figer l'image dix secondes.
          if (k < 0 && der.duree > 5000 && der.date + der.duree > d.dernier.fin - 12000) k = seg.length - 1;
          // Tout est déjà donné : le lecteur en est aux morceaux annoncés d'avance, on reprend au même endroit.
          if (k < 0) k = seg.length + Math.min(avance, Math.max(0, Math.round((d.dernier.fin - der.date - der.duree) / der.duree)));
          d.coupure = seq + k;
          d.decalage = d.dernier.seq + 1 - d.coupure;
        }
        d.source = source;
      }
      const base = seq + d.decalage, trop = Math.min(Math.max(0, -base), seg.length - 1);
      d.dernier = { seq: base + seg.length - 1 + avance, fin: der.date + der.duree * (1 + avance) };
      const rangs = d.rangs || (d.rangs = new Map()), saut = d.coupure - seq; // saut : place du premier morceau de la nouvelle version
      for (let i = 0; i < seg.length; i++) {
        const n = base + i;
        if (rangs.has(n)) seg[i].rang = rangs.get(n);
        else if (rangs.size && n < d.premier) seg[i].rang = rangs.get(d.premier); // plus vieux que tout ce qui a été donné
        else { seg[i].rang = (d.rang || 0) + (rangs.size && (seg[i].rupture || i === saut) ? 1 : 0); d.rang = seg[i].rang; if (!rangs.size) d.premier = n; rangs.set(n, d.rang); }
      }
      while (rangs.size > 120) { rangs.delete(d.premier); d.premier = rangs.keys().next().value; }
      if (!d.decalage && d.coupure < 0) return null; // rien à changer
      const r = [];
      let coupures = 0, place = -1;
      for (let i = 0, k = 0; i < l.length; i++) {
        if (i === ligneSeq) { place = r.push('#EXT-X-MEDIA-SEQUENCE:' + (base + trop)); continue; }
        while (k < seg.length && i >= seg[k].fin + 1) k++;
        if (trop && i >= seg[0].i && i <= seg[trop - 1].fin) continue;
        if (k < seg.length && i === seg[k].i && k > trop && seg[k].rang !== seg[k - 1].rang) { r.push('#EXT-X-DISCONTINUITY'); coupures++; }
        if (l[i] !== '#EXT-X-DISCONTINUITY' && !l[i].startsWith('#EXT-X-DISCONTINUITY-SEQUENCE')) r.push(l[i]);
      }
      r.splice(place, 0, '#EXT-X-DISCONTINUITY-SEQUENCE:' + Math.max(0, der.rang - coupures));
      return r.join('\n');
    };
    const etat = (d, e) => { const m = e + d.source + (e === 'muette' ? d.duree : ''); d.etat = e; if (d.dit !== m) { d.dit = m; self.postMessage({ astraTwitch: e, duree: d.duree, total: d.total, retard: d.source === 'rediff', nom: d.nom }); } };
    self.fetch = async function (adresse, o) {
      const u = typeof adresse === 'string' ? adresse.trim() : adresse && adresse.url;
      if (typeof u !== 'string' || !u.includes('.m3u8')) return vrai.apply(this, arguments);
      const direct = /\/channel\/hls\/([^/?]+)\.m3u8/.exec(u);
      const r = await vrai.apply(this, arguments);
      if (!r.ok) return r;
      try {
        if (direct) {
          const texte = await r.clone().text();
          const nom = decodeURIComponent(direct[1]).toLowerCase();
          const d = directs.get(nom) || { nom, autres: new Map(), rate: new Map(), bon: null, etat: '', source: '', dernier: null, decalage: 0, coupure: -1, vus: new Set(), duree: 0, dit: '', total: 0, rendue: '', quand: 0, rediff: null, depuis: 0 };
          d.adresse = u;
          directs.set(nom, d);
          for (const v of lire(texte)) variantes.set(v.u, { d, r: v.r, f: v.f, c: v.c });
          return r;
        }
        const x = variantes.get(u);
        if (!x) return r;
        const texte = await r.clone().text();
        const rend = (t) => (t ? new Response(t, { status: 200, headers: r.headers }) : r);
        const d = x.d, garde = (t) => { d.rendue = t; d.quand = Date.now(); return rend(t); };
        let p = propre(texte);
        // Retour au direct principal seulement s'il commence là où l'autre version s'est arrêtée : sinon deux secondes manqueraient.
        const suit = (t) => { const m = /#EXT-X-PROGRAM-DATE-TIME:(\S+)/.exec(t); return !m || !d.dernier || !(Date.parse(m[1]) > d.dernier.fin + 500); };
        if (p && p !== texte && d.etat === 'evitee' && !suit(p)) p = '';
        if (p) { const t = numeroter(d, 'normale', p) || p; etat(d, ''); d.rate.clear(); if (d.rediff) d.rediff.fini = true; d.depuis = 0; return garde(t); }
        if (!d.depuis) d.depuis = Date.now();
        // Au démarrage, la pub touche toutes les versions à la fois : la rediffusion est préparée en même temps que la première, et les
        // autres ne sont essayées que sans elle. Une réponse trop lente laisserait le lecteur à l'arrêt.
        const secours = !d.dernier || d.source === 'rediff' ? rediffusion(x, texte).catch(() => null) : null;
        let net = await sansPub(x, !!secours);
        if (!net && secours && !(await secours)) net = await sansPub(x);
        if (net && d.source === 'rediff' && !suit(net[1]) && Date.now() - d.depuis < 90000) net = null;
        if (!net) net = await (secours || rediffusion(x, texte).catch(() => null));
        // Pub qui commence en plein direct : on insiste un peu avant de répondre. Une version neuve est souvent propre après une ou deux secondes.
        const attente = d.etat !== 'muette' && d.rendue && Date.now() - d.quand < 9000;
        for (let i = 0; !net && attente && i < 6; i++) { await new Promise((f) => setTimeout(f, 500)); net = await sansPub(x); }
        if (net) { const t = numeroter(d, net[0], net[1]) || net[1]; etat(d, 'evitee'); return garde(t); }
        // Toujours rien : la dernière liste est redonnée. Donner la pub tout de suite, c'était en remplir la mémoire du lecteur.
        if (attente) return rend(d.rendue);
        d.rendue = '';
        compter(d, texte);
        // Longueur annoncée de toute la coupure, pour le compte à rebours.
        d.total = [...texte.matchAll(/#EXT-X-DATERANGE:[^\n]*stitched[^\n]*?[,:]DURATION=([\d.]+)/g)].reduce((n, m) => n + Number(m[1]), 0);
        const t = numeroter(d, 'normale', texte);
        etat(d, 'muette');
        return rend(t);
      } catch (_) { return r; }
    };
  };

  const video = () => document.querySelector('.video-player video, video');
  // Le lecteur de Twitch, retrouvé en remontant depuis la vidéo : relancé après un saut, et son coupé ou remis par ses propres commandes.
  const lecteur = () => {
    let el = video();
    for (let k = 0; el && k < 8; el = el.parentElement, k++) {
      const c = Object.keys(el).find((x) => x.startsWith('__reactFiber$') || x.startsWith('__reactInternalInstance$'));
      for (let f = c && el[c], n = 0; f && n < 90; f = f.return, n++) {
        for (const p of [f.memoizedProps, f.stateNode && f.stateNode.props]) if (p && p.mediaPlayerInstance) return p.mediaPlayerInstance.playerInstance || p.mediaPlayerInstance;
      }
    }
    return null;
  };
  // Pub que rien n'évite : son coupé seulement pendant que Twitch affiche « publicité ». La marque reste dans la liste une demi-minute
  // de plus que la pub : s'y fier laisserait le direct muet. Si l'utilisateur remet le son, son choix gagne.
  const AFFICHEE = '[data-a-target="video-ad-label"],[data-a-target="video-ad-countdown"]';
  const muet = (v) => { const p = lecteur(), e = video(); if (v === undefined) return p && p.isMuted ? p.isMuted() : !!e && e.muted; if (p && p.setMuted) p.setMuted(v); else if (e) e.muted = v; return v; };
  // Témoignage pour l'alerte de panne, indépendant du reste : il voit la pub même si Twitch a changé son lecteur et que rien n'est
  // remarqué dans les listes. Une coupure = une pub affichée quatre secondes au moins ; elle est finie après trente secondes sans pub.
  let vue = 0, depuisPub = 0, evitee = false;
  setInterval(() => {
    if (document.hidden) return;
    const t = Date.now();
    if (document.querySelector(AFFICHEE)) { depuisPub = t; evitee = false; if (++vue === 3) dire('temoin:pub'); return; }
    if (vue && t - depuisPub > 30000) vue = 0;
  }, 2000);
  // Le lecteur garde d'avance plusieurs secondes de vidéo. Une version sans pub trouvée en retard arrivait donc derrière la pub déjà en
  // mémoire, qui était jouée jusqu'au bout, avec le son puisque Twitch n'affichait plus « publicité ». On retient donc où elle commence
  // (debut) et combien il en a été donné (duree) : l'image et le son restent coupés jusque-là, et ce passage est sauté dès que le direct
  // est en mémoire derrière.
  let avant = '', retard = false, total = 0, chaine = '', coupe = false, laisse = false, veille = 0, debut = NaN, prevu = NaN, duree = 0, finie = 0, saut = 0, cache = null;
  const bout = (v) => { try { return v && v.buffered.length ? v.buffered.end(v.buffered.length - 1) : NaN; } catch (_) { return NaN; } };
  // Le cache montre le dernier aperçu public du direct, flouté, et le temps qui reste.
  const reste = (v) => { const n = Math.ceil(debut + Math.max(total, duree) - (v ? v.currentTime : 0)); return n > 0 && n < 600 ? ' dans ' + n + ' s' : ' tout de suite'; };
  const cacher = (v) => {
    if (cache && cache.isConnected) { const m = 'Pub Twitch masquée, le direct revient' + reste(v); if (cache.lastChild.textContent !== m) cache.lastChild.textContent = m; return; }
    if (!v || !v.parentElement) return;
    cache = document.createElement('div');
    cache.setAttribute('data-astra-cache', '');
    cache.style.cssText = 'position:absolute;inset:0;display:flex;align-items:center;justify-content:center;background:#0e0e10;overflow:hidden;pointer-events:none';
    if (/^\w{2,30}$/.test(chaine)) {
      const i = document.createElement('div');
      i.style.cssText = 'position:absolute;inset:-24px;background:center/cover no-repeat url("https://static-cdn.jtvnw.net/previews-ttv/live_user_' + chaine + '-640x360.jpg");filter:blur(10px) brightness(.45)';
      cache.appendChild(i);
    }
    const m = document.createElement('div');
    m.style.cssText = 'position:relative;padding:10px 16px;border-radius:8px;background:rgba(14,14,16,.75);color:#efeff1;font:600 16px Inter,Roobert,sans-serif';
    m.textContent = 'Pub Twitch masquée, le direct revient' + reste(v);
    cache.appendChild(m);
    v.parentElement.appendChild(cache);
  };
  const montrer = () => { if (cache) cache.remove(); cache = null; };
  // Saut dans la vidéo. Seulement vers des morceaux venus d'une autre version du direct : à l'intérieur d'une même version, le lecteur
  // de Twitch vide sa mémoire et reste bloqué (mesuré). S'il reste en attente avec l'image prête, il est relancé.
  const sauter = (v, t) => {
    if (v.paused) return;
    try { v.currentTime = t; } catch (_) { return; }
    setTimeout(() => {
      const w = video(), q = lecteur();
      if (w && w.paused && w.readyState >= 3 && !(q && q.isPaused && q.isPaused())) { try { if (q && q.play) q.play(); else w.play().catch(() => {}); } catch (_) { /* le lecteur s'en charge */ } }
    }, 2500);
  };
  const veiller = () => {
    const v = video(), t = v ? v.currentTime : 0, etiquette = !!document.querySelector(AFFICHEE), encours = avant === 'muette';
    if (Number.isNaN(prevu) && v && v.buffered.length) debut = prevu = v.buffered.start(0); // pub de démarrage : elle ouvre la mémoire
    if (encours && etiquette && Number.isNaN(debut)) debut = t;
    if (Number.isNaN(debut) && t >= prevu) debut = prevu;
    const fin = debut + duree;
    if (!encours && !finie) finie = Date.now();
    if (encours) finie = 0;
    const pub = encours ? etiquette || t < fin - 0.1 && t >= debut : t < fin - 0.1 && t >= debut - 0.5 && Date.now() - finie < 30000;
    if (avant === 'evitee' && pub && fin - t > 0.7 && bout(v) > fin + 1 && Date.now() - saut > 3000) { saut = Date.now(); sauter(v, fin + 0.05); }
    if (coupe && !muet()) { coupe = false; laisse = true; }
    if (pub && !coupe && !laisse && !muet()) { muet(true); coupe = true; }
    const saute = !encours && v && !v.paused && v.readyState < 3 && Date.now() - finie < 15000; // l'image du direct n'est pas encore là
    if (pub && !laisse) cacher(v); else if (!saute) montrer();
    if (!pub && !saute && coupe) { muet(false); coupe = false; }
    // Fini : la pub est passée ou sautée, ou elle n'a jamais été jouée.
    if (!encours && !pub && !saute && (t >= fin - 0.1 || Date.now() - finie > 20000)) { clearInterval(veille); veille = 0; laisse = false; }
  };
  // La rediffusion a quelques secondes de retard : dès que le direct est de nouveau en mémoire, on le rejoint.
  const rejoindre = (n = 0) => {
    const v = video(), f = bout(v);
    if (avant === 'muette' || retard) return;
    if (v && !v.paused && f - v.currentTime > 7) sauter(v, f - 2.5);
    if (n < 6) setTimeout(rejoindre, 1500, n + 1);
  };
  // Lecteur resté à l'arrêt au lancement, le temps qu'une version sans pub arrive : il est relancé. Seulement si la vidéo n'a encore
  // rien joué ; ensuite, une pause est toujours celle de l'utilisateur.
  let eveil = '';
  const eveiller = (n = 0) => {
    const v = video(), p = lecteur();
    if (n > 5 || (v && v.currentTime > 0.2)) return;
    if (v && p && p.getState && p.getState() === 'Idle' && p.play) { try { p.play(); } catch (_) { /* il démarrera seul */ } }
    setTimeout(eveiller, 700, n + 1);
  };
  const surEtat = (e, d, m = {}) => {
    if (e && m.nom && m.nom !== eveil) { eveil = m.nom; setTimeout(eveiller, 500); }
    if (m.nom) chaine = m.nom;
    total = Number(m.total) || 0;
    if (retard && !m.retard && e !== 'muette') setTimeout(rejoindre, 1500);
    retard = !!m.retard;
    if (e && !avant) dire('pub');
    if (e === 'evitee' && !vue) evitee = true;
    if (!e && evitee) { evitee = false; if (!vue) dire('temoin:ok'); } // coupure passée sans que la pub se voie
    if (e === 'muette') { if (avant !== 'muette') { debut = NaN; prevu = bout(video()); } duree = Number(d) || 0; }
    avant = e;
    if (e === 'muette' && !veille) { veille = setInterval(veiller, 250); veiller(); }
  };

  // Encarts autour du lecteur, bannières de l'accueil et du répertoire, fenêtre « autorisez les pubs ». Feuille construite ici : elle
  // marche sans les listes publiques et sans clignoter.
  try {
    const f = new CSSStyleSheet();
    for (const regle of [
      '.stream-display-ad__wrapper,[data-test-selector^="sda-"],[class*="stream-display-ad__"]{display:none!important}',
      '[class*="video-player--stream-display-ad"]{width:100%!important;height:100%!important;transform:none!important}',
      '[class*="headliner-ad"],[id*="headliner-ad"],[class*="browse-banner-ad"],[id*="browse-banner-ad"],[data-a-target*="headliner-ad"],[data-test-selector*="banner-ad"]{display:none!important}',
      '.chat-shell div[style^="transition:"]:has(video[src^="https://m.media-amazon.com"]){display:none!important}',
      '.video-player__overlay .player-overlay-background:has(a[href*="/how-to-allow-ads-browser"]){display:none!important}',
    ]) try { f.insertRule(regle, f.cssRules.length); } catch (_) { /* sélecteur inconnu de ce navigateur */ }
    document.adoptedStyleSheets = [...document.adoptedStyleSheets, f];
  } catch (_) { /* les listes publiques en cachent déjà l'essentiel */ }

  const Vrai = window.Worker;
  const deTwitch = (u) => { try { const x = new URL(u, location.href); return x.protocol === 'blob:' && /(^|\.)twitch\.tv$/.test(new URL(x.origin).hostname); } catch (_) { return false; } };
  class Lecteur extends Vrai {
    constructor(adresse, options) {
      const u = String(adresse);
      if (!deTwitch(u) || (options && options.type === 'module')) { super(adresse, options); return; }
      let b = '';
      try { b = URL.createObjectURL(new Blob([`(${dansLecteur})();\nimportScripts(${JSON.stringify(u)});`], { type: 'text/javascript' })); } catch (_) { /* refusé */ }
      super(b || adresse, options);
      if (!b) return;
      this.addEventListener('message', (e) => { if (e.data && typeof e.data === 'object' && typeof e.data.astraTwitch === 'string') { e.stopImmediatePropagation(); surEtat(e.data.astraTwitch, e.data.duree, e.data); } });
    }
  }
  try { Object.defineProperty(Lecteur, 'name', { value: 'Worker' }); window.Worker = Lecteur; } catch (_) { /* verrouillé */ }
})();
