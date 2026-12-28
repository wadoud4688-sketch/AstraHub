// AstraBlocker — détecteur de pubs (monde isolé de l'extension, chaque cadre).
// Les régies agressives changent de nom de domaine sans arrêt : aucune liste ne les suit. Ici, une pub est reconnue
// à sa forme et à son comportement, où qu'elle vienne :
// - cadre d'un autre site aux dimensions d'un emplacement publicitaire standard (300×250, 728×90, 160×600…) ;
// - image cliquable de ces dimensions qui mène vers un autre site ;
// - bloc de vignettes inséré par le script d'un autre site, dont les liens passent par un traceur de clics ;
// - tout ce qui vient d'une régie déjà apprise, et les éléments bloqués à la main (« Bloquer un élément »).
// Chaque régie prise sur le fait est apprise (service de fond) : ses scripts ne se chargent plus.
// Les vidéos intégrées, cartes, captchas, paiements et réseaux sociaux ne sont jamais touchés. Rien ne sort du navigateur.
(() => {
  'use strict';
  if (window.__astraChasseur) return;
  window.__astraChasseur = true;
  if (/(^|\.)youtube\.com$/.test(location.hostname)) return; // YouTube : géré par page.js

  // <suffixes Site>
  // Fabriqué par tools/AstraBlockerYouTube/suffixes.cjs, ne pas modifier à la main. Liste officielle du 2026-12-23 (https://publicsuffix.org/list/, MPL 2.0).
  const siteOf = (() => {
    const S = ' ac:com,edu,gov,mil,net,org, ae:ac,co,gov,mil,net,org,sch, aero:media,press, af:com,edu,gov,net,org, ag:co,com,net,nom,org, ai:com,net,off,org, al:com,edu,gov,mil,net,org, am:co,com,commune,net,org, ao:co,ed,edu,gov,gv,it,og,org,pb, app:netlify,replit,vercel,web, ar:bet,com,coop,edu,gob,gov,int,mil,musica,mutual,net,org,seg,senasa,tur, as:gov, at:ac,co,gv,or, au:act,asn,com,conf,edu,gov,id,net,nsw,nt,org,oz,qld,sa,tas,vic,wa, aw:com, az:biz,co,com,edu,gov,info,int,mil,name,net,org,pp,pro, ba:com,edu,gov,mil,net,org, bb:biz,co,com,edu,gov,info,net,org,store,tv, bd:ac,ai,co,com,edu,gov,id,info,it,mil,net,org,sch,tv, be:ac, bf:gov, bg:b,i, bh:com,edu,gov,net,org, bi:co,com,edu,or,org, bj:africa,agro,architectes,assur,avocats,co,com,eco,econo,edu,info,loisirs,money,net,org,ote,restaurant,resto,tourism,univ, bm:com,edu,gov,net,org, bn:com,edu,gov,net,org, bo:agro,com,edu,gob,ia,info,int,mil,net,org,tv,web, br:art,b,com,coop,edu,eng,fm,gov,ia,ind,inf,med,mil,net,org,pro,rec,tur,tv, bs:com,edu,gov,net,org, bt:com,edu,gov,net,org, bw:ac,agric,co,gov,me,net,org,shop, by:com,gov,mil,of, bz:co,com,edu,gov,net,org, ca:ab,bc,gc,mb,nb,nf,nl,ns,nt,nu,on,pe,qc,sk,yk, cd:gov, ci:ac,asso,co,com,ed,edu,go,gouv,int,net,or,org,xn--aroport-bya, ck:*, cl:co,gob,gov,mil, cm:co,com,gov,net, cn:ac,com,edu,gov,mil,mo,net,org,sc,xn--55qx5d,xn--od0alg, co:com,edu,gov,mil,net,nom,org,repl, com:appspot,blogspot,firebaseapp,herokuapp,myshopify,onrender,wixsite, cr:ac,co,ed,fi,go,or,sa, cu:com,edu,gob,inf,nat,net,org, cv:com,edu,id,int,net,nome,org,publ, cw:com,edu,net,org, cx:gov, cy:ac,biz,com,ekloges,gov,ltd,mil,net,org,press,pro,tm, cz:gov, dev:deno,fly,pages,r2,workers, dm:co,com,edu,gov,net,org, do:art,com,edu,gob,gov,mil,net,org,sld,web, dz:art,asso,com,edu,gov,net,org,pol,soc,tm, ec:art,com,edu,eng,fin,gob,gov,info,k12,med,mil,net,org,pro,tur, ee:aip,com,edu,fie,gov,lib,med,org,pri,riik, eg:ac,com,edu,eun,gov,info,me,mil,name,net,org,sci,sport,tv, er:*, es:com,edu,gob,nom,org, et:biz,com,edu,gov,info,name,net,org, fi:aland, fj:ac,biz,com,edu,gov,id,info,mil,name,net,org,pro, fk:*, fm:com,edu,net,org, fr:asso,avoues,cci,com,gouv,greta,huissier-justice,nom,prd,tm, gd:edu,gov, ge:com,cyb,edu,gov,llc,net,online,org,pvt,school,tnx, gg:co,net,org, gh:biz,com,edu,gov,mil,net,org, gi:com,edu,gov,ltd,mod,org, gl:co,com,edu,net,org, gn:ac,com,edu,gov,net,org, goog:translate, gp:asso,com,edu,mobi,net,org, gr:com,edu,gov,net,org, gt:com,edu,gob,ind,mil,net,org, gu:com,edu,gov,guam,info,net,org,web, gy:co,com,edu,gov,net,org, hk:com,edu,gov,idv,net,org,xn--55qx5d,xn--ciqpn,xn--gmq050i,xn--gmqw5a,xn--io0a7i,xn--lcvr32d,xn--mk0axi,xn--mxtq1m,xn--od0alg,xn--od0aq3b,xn--tn0ag,xn--uc0atv,xn--uc0ay4a,xn--wcvs22d,xn--zf0avx, hn:com,edu,gob,mil,net,org, hr:com,from,iz,name, ht:adult,art,asso,com,coop,edu,firm,gouv,info,med,net,org,perso,pol,pro,rel,shop, hu:co,hotel,info,media,org,priv,shop,tm, id:ac,ai,biz,co,desa,go,kop,mil,my,net,or,ponpes,sch,web,xn--9tfky, ie:gov, il:ac,co,gov,idf,k12,muni,net,org, im:ac,co,com,net,org,tt,tv, in:ac,ai,biz,ca,cn,co,com,coop,edu,fin,firm,gen,gov,ind,info,int,io,me,mil,net,nic,org,pro,school,tv, io:co,com,edu,github,gitlab,gov,mil,net,nom,org,webflow, iq:com,edu,gov,mil,net,org, ir:ac,co,gov,id,net,org,sch,xn--mgba3a4f16a,xn--mgba3a4fra, it:al,ca,cn,co,edu,fm,go,gov,me,mi,mo,ms,or,pe,pr,re,sa,tv,va, je:co,net,org, jm:*, jo:agri,ai,com,edu,eng,fm,gov,mil,net,org,per,phd,sch,tv, jp:ac,co,ed,go,ne,or, ke:ac,co,go,info,me,mobi,ne,or,sc, kg:com,edu,gov,mil,net,org, kh:com,edu,gov,net,org, ki:biz,com,edu,gov,info,net,org, km:ass,asso,com,coop,edu,gouv,gov,medecin,mil,nom,notaires,org,pharmaciens,prd,presse,tm,veterinaire, kn:edu,gov,net,org, kp:com,edu,gov,org,rep,tra, kr:ac,ai,co,go,io,it,me,mil,ms,ne,or,pe,re,sc, kw:com,edu,emb,gov,ind,net,org, ky:com,edu,net,org, kz:com,edu,gov,mil,net,org, la:com,edu,gov,info,int,net,org,per, lb:com,edu,gov,net,org, lc:co,com,edu,gov,net,org, lk:ac,assn,com,edu,gov,grp,hotel,int,ltd,net,ngo,org,sch,soc,web, lr:com,edu,gov,net,org, ls:ac,biz,co,edu,gov,info,net,org,sc, lt:gov, lv:asn,com,conf,edu,gov,id,mil,net,org, ly:com,edu,gov,id,med,net,org,plc,sch, ma:ac,co,gov,net,org,press, mc:asso,tm, me:ac,co,edu,gov,its,net,org,priv, mg:co,com,edu,gov,mil,nom,org,prd, mk:com,edu,gov,inf,name,net,org, ml:ac,art,asso,com,edu,gouv,gov,info,inst,net,org,pr,presse, mm:*, mn:edu,gov,org, mo:com,edu,gov,net,org, mr:gov, ms:com,edu,gov,net,org, mt:com,edu,net,org, mu:ac,co,com,gov,net,or,org, mv:aero,biz,com,coop,edu,gov,info,int,mil,museum,name,net,org,pro, mw:ac,biz,co,com,coop,edu,gov,int,net,org, mx:com,edu,gob,net,org, my:biz,com,edu,gov,mil,name,net,org, mz:ac,adv,co,edu,gov,mil,net,org, na:alt,co,com,gov,net,org, nc:asso,nom, net:azurewebsites,ddns, nf:arts,com,firm,info,net,other,per,rec,store,web, ng:com,edu,gov,i,mil,mobi,name,net,org,sch, ni:ac,biz,co,com,edu,gob,in,info,int,mil,net,nom,org,web, no:al,fm,mil,museum,nt,priv,re,tm,va, np:*, nr:biz,com,edu,gov,info,net,org, nz:ac,co,cri,geek,gen,govt,health,iwi,kiwi,maori,mil,net,org,parliament,school,xn--mori-qsa, om:co,com,edu,gov,med,museum,net,org,pro, org:duckdns,eu, pa:abo,ac,com,edu,gob,ing,med,net,nom,org,sld, pe:com,edu,gob,mil,net,nom,org, pf:com,edu,org, pg:*, ph:com,edu,gov,i,mil,net,ngo,org, pk:ac,biz,com,edu,fam,gkp,gob,gog,gok,gop,gos,gov,net,org,web, pl:agro,biz,com,edu,gov,info,media,mil,net,nom,org,priv,shop,tm,tourism, pn:co,edu,gov,net,org, pr:ac,biz,com,edu,est,gov,info,isla,name,net,org,pro,prof, pro:eng,med, ps:com,edu,gov,net,org,plo,sec, pt:com,edu,gov,int,net,nome,org,publ, pw:gov, py:com,coop,edu,gov,mil,net,org, qa:com,edu,gov,mil,name,net,org,sch, re:asso,com, ro:arts,com,firm,info,nom,nt,org,rec,store,tm,www, rs:ac,co,edu,gov,in,org, rw:ac,co,coop,gov,mil,net,org, sa:com,edu,gov,med,net,org,pub,sch, sb:com,edu,gov,net,org, sc:com,edu,gov,net,org, sd:com,edu,gov,info,med,net,org,tv, se:ac,b,i,org,press,tm, sg:com,edu,gov,net,org, sh:com,gov,mil,net,org,surge, sk:org, sl:com,edu,gov,net,org, sn:art,com,edu,gouv,org,univ, so:com,edu,gov,me,net,org, ss:biz,co,com,edu,gov,me,net,org,sch, st:co,com,consulado,edu,embaixada,mil,net,org,principe,saotome,store, sv:com,edu,gob,org,red, sx:gov, sy:com,edu,gov,mil,net,org, sz:ac,co,org, th:ac,co,go,in,mi,net,or, tj:biz,co,com,edu,go,gov,int,mil,name,net,nic,org,test,web, tl:gov, tm:co,com,edu,gov,mil,net,nom,org, tn:com,ens,fin,gov,ind,info,intl,mincom,nat,net,org,perso,tourism, to:com,edu,gov,mil,net,org, tr:av,bbs,bel,biz,com,dr,edu,gen,gov,info,k12,kep,mil,name,nc,net,org,pol,tel,tsk,tv,web, tt:biz,co,com,edu,gov,info,mil,name,net,org,pro, tw:club,com,ebiz,edu,game,gov,idv,mil,net,org, tz:ac,co,go,hotel,info,me,mil,mobi,ne,or,sc,tv, ua:cn,com,edu,gov,in,net,org, ug:ac,co,com,edu,go,gov,mil,ne,or,org,sc,us, uk:ac,co,gov,ltd,me,net,nhs,org,plc,police, us:al,ca,co,ia,id,in,me,mi,mo,ms,ne,or,pr,sc,va, uy:com,edu,gub,mil,net,org, uz:co,com,net,org, vc:com,edu,gov,mil,net,org, ve:arts,bib,co,com,e12,edu,emprende,firm,gob,gov,ia,info,int,mil,net,nom,org,rar,rec,store,tec,web, vg:edu, vi:co,com,k12,net,org, vn:ac,ai,biz,com,edu,gov,id,info,int,io,name,net,org,pro, vu:com,edu,net,org, ws:com,edu,gov,net,org, xn--j6w193g:xn--55qx5d,xn--od0alg, ye:com,edu,gov,mil,net,org, za:ac,agric,alt,co,edu,gov,grondar,law,mil,net,ngo,nic,nis,nom,org,school,tm,web, zm:ac,biz,co,com,edu,gov,info,mil,net,org,sch, zw:ac,co,gov,mil,org, ';
    const garde = new Map();
    return (host) => {
      host = String(host || '').toLowerCase().replace(/\.$/, '');
      let r = garde.get(host);
      if (r !== undefined) return r;
      const p = host.split('.'), n = p.length;
      if (n <= 2 || /^[\d.]+$/.test(host) || host.includes(':')) r = host;
      else {
        const i = S.indexOf(' ' + p[n - 1] + ':'), l = i < 0 ? '' : ',' + S.slice(i + p[n - 1].length + 2, S.indexOf(' ', i + 1));
        r = p.slice(l.includes(',' + p[n - 2] + ',') || l === ',*,' ? -3 : -2).join('.');
      }
      if (garde.size > 2000) garde.clear();
      garde.set(host, r);
      return r;
    };
  })();
  // </suffixes>
  // Un des sites de cette liste, ou un de ses sous-domaines.
  const dans = (host, liste) => { for (let h = String(host || ''); h;) { if (liste.has(h)) return true; const i = h.indexOf('.'); if (i < 0) return false; h = h.slice(i + 1); } return false; };
  const urlOf = (u) => { try { return new URL(String(u), location.href); } catch (_) { return null; } };
  const hostOf = (u) => { if (!u) return ''; const x = urlOf(u); return x && /^https?:$/.test(x.protocol) ? x.hostname.toLowerCase() : ''; }; // adresse vide : aucune (pas la page)
  const myHost = (() => { try { return new URL(self.origin).hostname; } catch (_) { return location.hostname; } })();
  const mySite = siteOf(myHost);
  const top = window.top === window;
  const topHost = (() => {
    if (top) return myHost;
    try { const o = location.ancestorOrigins; return o.length ? new URL(o[o.length - 1]).hostname : ''; } catch (_) { return ''; }
  })();
  const topSite = siteOf(topHost);
  const ici = (site) => topHost === site || topHost.endsWith('.' + site); // sites tels que le service de fond les a rangés
  const tell = (k) => { try { document.dispatchEvent(new CustomEvent('astrablocker', { detail: k })); } catch (_) { /* rien */ } };

  // Contenus intégrés légitimes : jamais traités comme des pubs.
  const CONTENT = new Set(['youtube.com', 'youtube-nocookie.com', 'ytimg.com', 'vimeo.com', 'dailymotion.com', 'twitch.tv',
    'spotify.com', 'soundcloud.com', 'deezer.com', 'google.com', 'gstatic.com', 'googleapis.com', 'recaptcha.net', 'hcaptcha.com',
    'cloudflare.com', 'stripe.com', 'stripe.network', 'paypal.com', 'paypalobjects.com', 'disqus.com', 'twitter.com', 'x.com',
    'twimg.com', 'facebook.com', 'facebook.net', 'instagram.com', 'tiktok.com', 'reddit.com', 'redditmedia.com', 'streamable.com',
    'openstreetmap.org', 'mapbox.com', 'apple.com', 'microsoft.com', 'live.com', 'office.com', 'github.com', 'codepen.io',
    'jsfiddle.net', 'discord.com', 'steampowered.com', 'archive.org', 'wikipedia.org', 'gfycat.com', 'imgur.com', 'giphy.com',
    // Liens que les gens mettent eux-mêmes sur leur page : communauté, dons, soutien.
    'discord.gg', 'streamelements.com', 'streamlabs.com', 'patreon.com', 'ko-fi.com', 'buymeacoffee.com', 'tipeee.com',
    'tipeeestream.com', 'paypal.me', 'linktr.ee', 'bsky.app', 'threads.net', 'throne.com']);
  const isContent = (host) => dans(host, CONTENT) || /(^|\.)google\.[a-z]{2,3}(\.[a-z]{2})?$/.test(host);
  // Fenêtres flottantes légitimes : discussion avec le support, consentement aux cookies, lecteurs vidéo.
  const WIDGET = new Set(['intercom.io', 'intercomcdn.com', 'crisp.chat', 'tawk.to', 'zendesk.com', 'zdassets.com', 'zopim.com',
    'drift.com', 'driftt.com', 'hubspot.com', 'hs-scripts.com', 'hsforms.net', 'hscollectedforms.net', 'livechatinc.com',
    'livechat.com', 'olark.com', 'freshchat.com', 'freshworks.com', 'tidio.co', 'tidiochat.com', 'smartsupp.com', 'userlike.com',
    'chatra.io', 'gorgias.chat', 'gorgias.io', 'helpscout.net', 'onetrust.com', 'cookielaw.org', 'cookiebot.com', 'didomi.io',
    'privacy-center.org', 'quantcast.com', 'consensu.org', 'trustarc.com', 'usercentrics.eu', 'axeptio.eu', 'iubenda.com',
    'termly.io', 'osano.com', 'sirdata.com', 'sp-prod.net', 'privacymanager.io', 'cookieyes.com', 'trustpilot.com',
    'jwplayer.com', 'jwpcdn.com', 'jwplatform.com', 'brightcove.net', 'brightcove.com', 'kaltura.com', 'wistia.com', 'wistia.net',
    'vidyard.com', 'dmcdn.net', 'rumble.com', 'ok.ru', 'vk.com', 'zoom.us', 'calendly.com', 'typeform.com']);
  const safe = (host) => !host || isContent(host) || dans(host, WIDGET);
  // Domaines qui servent aussi la mise en page ou le code d'origine du site (feuilles de style, polices, modules) :
  // le site lui-même, sous un autre nom (CDN maison). Jamais appris ni traités comme une régie. Les preuves sont
  // relevées et gardées par relais.js (même monde isolé) ; dans un cadre secondaire, le service de fond demande
  // à la page principale avant d'apprendre quoi que ce soit.
  const partner = (host) => {
    if (!top || !host) return false;
    if (siteOf(host) === mySite) return true;
    const f = window.__astraPartenaire;
    return typeof f === 'function' && f(host);
  };

  // Formats publicitaires standard (IAB), à 4 pixels près.
  const SIZES = [[300, 250], [336, 280], [728, 90], [970, 90], [970, 250], [160, 600], [120, 600], [300, 600], [320, 50],
    [320, 100], [468, 60], [234, 60], [250, 250], [200, 200], [180, 150], [125, 125], [300, 100], [300, 50], [970, 66],
    [300, 1050], [240, 400], [250, 360], [580, 400], [930, 180], [980, 120], [750, 200], [750, 100], [728, 250], [320, 480]];
  const adSize = (w, h) => SIZES.some(([a, b]) => Math.abs(w - a) <= 4 && Math.abs(h - b) <= 4);

  // Lien de traceur : jeton aléatoire long (majuscules, minuscules et chiffres mêlés) dans l'adresse.
  const trackerish = (u) => {
    const x = urlOf(u);
    if (!x) return false;
    for (const m of (x.pathname + x.search).matchAll(/[A-Za-z0-9_\-+=%.]{28,}/g)) {
      const s = m[0];
      if (/[A-Z]/.test(s) && /[a-z]/.test(s) && /\d/.test(s)) return true;
    }
    return false;
  };

  // Régies apprises, pour ce site et partout.
  let known = new Set();
  const knownAd = (h) => {
    for (let x = h; x;) {
      if (known.has(x)) return true;
      const i = x.indexOf('.');
      if (i < 0) break;
      x = x.slice(i + 1);
    }
    return false;
  };
  const load = async () => {
    try {
      const { appris = {} } = await chrome.storage.local.get('appris');
      known = new Set(Object.entries(appris).filter(([, v]) => (v.f || v.s.length >= 2 || v.s.some(ici)) && !(v.non || []).some(ici)).map(([h]) => h));
      settled = new WeakSet(); // nouvelles régies connues : tous les liens sont rejugés
      later();
    } catch (_) { /* extension rechargée */ }
  };
  load();
  try { chrome.storage.onChanged.addListener((c, area) => { if (area === 'local' && c.appris) load(); }); } catch (_) { /* rien */ }

  const learn = (host) => {
    if (!host || siteOf(host) === topSite || siteOf(host) === mySite || safe(host) || partner(host)) return;
    tell('appris:' + host + ':page');
  };

  // ───────── Masquage ─────────
  const hidden = new WeakSet();
  const hide = (el) => {
    if (hidden.has(el)) return;
    hidden.add(el);
    el.style.setProperty('display', 'none', 'important');
    el.setAttribute('data-astra-cache', ''); // tient même si la régie réécrit le style de l'élément
    tell('masque');
    // Enveloppe restée vide (« Publicité », marge…) : repliée aussi.
    let p = el.parentElement;
    for (let i = 0; i < 3 && p && p !== document.body && p !== document.documentElement; i++, p = p.parentElement) {
      const visible = [...p.children].some((c) => !hidden.has(c) && c.offsetParent !== null && c.tagName !== 'SCRIPT' && c.tagName !== 'STYLE');
      if (visible || (p.innerText || '').trim().length > 24) break;
      hidden.add(p);
      p.style.setProperty('display', 'none', 'important');
    }
  };
  const by = (el) => { const t = el.closest && el.closest('[data-astra-by]'); return t ? t.getAttribute('data-astra-by') : ''; };
  // Panneaux sous un direct Twitch : ils sont écrits par le streamer (règles, matériel, réseaux…) et leur image fait souvent 320 × 100,
  // un format de pub. La taille n'y prouve rien ; une régie connue y reste masquée.
  const PANNEAU = mySite === 'twitch.tv' ? '.default-panel,.panels-container,[data-a-target^="panel-"]' : '';
  const imageIn = (a) => {
    if (a.querySelector('img,picture,svg,video,canvas')) return true;
    for (const e of [a, ...a.querySelectorAll('div,span')].slice(0, 12)) if (getComputedStyle(e).backgroundImage !== 'none') return true;
    return false;
  };

  // Bouton d'un mur de pubs (« 3 publicités à regarder… Continuer ») : il mène à une régie, mais sans lui le visiteur reste
  // coincé. Il reste affiché ; garde.js empêche sa pub de s'ouvrir.
  const M_PUB = /(^|[^\p{L}])(pub(licit[ée])?s?|ads?|advert\w*|sponsors?|anuncios?|an[úu]ncios?|publicidad|werbung|pubblicit[àa])(?!\p{L})/iu;
  const M_SUITE = /contin|suivant|next|ouvr|open|voir|regard|watch|view|visit|d[ée]bloqu|unlock|passer|skip|lanc|start|d[ée]marr|cliqu|click|abrir|mira|siguiente|assist|apri|avanti|weiter|öffnen/i;
  const boutonMur = (a) => {
    const t = (a.innerText || '').trim();
    if (!t || t.length > 80 || !M_SUITE.test(t) || a.querySelector('img,picture,video,canvas')) return false;
    for (let n = a.parentElement, i = 0; n && n !== document.body && i < 8; n = n.parentElement, i++) {
      const x = (n.innerText || '').trim();
      if (x.length > 1500) return false;
      if (x.length > t.length + 8 && /\d/.test(x) && M_PUB.test(x)) return true;
    }
    return false;
  };

  // Cartes flottantes : petit bloc fixé à l'écran, à la taille d'une notification ou d'une bulle.
  const card = (r) => r.width >= 120 && r.width <= 520 && r.height >= 40 && r.height <= 320;
  const fixedUp = (el) => {
    for (let e = el, i = 0; e && e !== document.body && i < 8; e = e.parentElement, i++) if (getComputedStyle(e).position === 'fixed') return true;
    return false;
  };
  const partsOf = (el) => {
    const out = [el];
    const add = (root) => { for (const e of root.querySelectorAll('*')) { if (out.length >= 80) return; out.push(e); } };
    add(el);
    let sr = null;
    try { sr = el.shadowRoot || (chrome.dom && chrome.dom.openOrClosedShadowRoot ? chrome.dom.openOrClosedShadowRoot(el) : null); } catch (_) { /* rien */ }
    if (sr) add(sr);
    return out;
  };
  const fixedCard = (e) => getComputedStyle(e).position === 'fixed' && card(e.getBoundingClientRect());
  const pictured = (e) => /^(img|picture|svg|canvas)$/i.test(e.tagName) || getComputedStyle(e).backgroundImage !== 'none';
  const tries = new WeakMap(); // cartes candidates : regardées pendant une vingtaine de secondes, le temps qu'elles s'affichent

  // Fausse notification dans un cadre sans adresse, écrit par le code du site (régie qui se fond dans le site) :
  // cadre fixé à l'écran tout au-dessus du reste (z-index énorme), à la taille d'une notification, avec un lien ou
  // une image d'un autre site, sans champ à remplir. Discussions, cookies, captchas et lecteurs exclus par leur nom.
  const WNAME = /chat|intercom|zendesk|tawk|crisp|drift|hubspot|livechat|tidio|freshchat|freshworks|olark|smartsupp|gorgias|helpscout|cookie|consent|cmp|gdpr|privacy|didomi|onetrust|captcha|support|messenger|launcher|webwidget|player|video/i;
  const named = (e) => [e.id, typeof e.className === 'string' ? e.className : '', e.getAttribute('title') || '', e.getAttribute('name') || '', e.getAttribute('aria-label') || ''].join(' ');
  let blankWait = false;
  const blankShape = (f) => {
    const src = (f.getAttribute('src') || '').trim();
    if (src && !/^(about:blank|javascript:)/i.test(src)) return false;
    let fixed = false, z = 0;
    const tour = [];
    for (let e = f, i = 0; e && e !== document.body && e !== document.documentElement && i < 6; e = e.parentElement, i++) tour.push(e);
    // Les noms d'abord : ils se lisent sans calculer la page.
    if (tour.some((e) => WNAME.test(named(e)))) return false;
    for (const e of tour) {
      const cs = getComputedStyle(e);
      z = Math.max(z, parseInt(cs.zIndex, 10) || 0);
      if (cs.position === 'fixed') fixed = true;
    }
    if (!fixed || z < 100000) return false;
    const r = f.getBoundingClientRect();
    return r.width >= 120 && r.width <= 520 && r.height >= 40 && r.height <= 480;
  };
  const awayUrl = (u) => { const h = hostOf(u); return !!h && siteOf(h) !== mySite; };
  // Verdict : 'pub', 'non', ou 'attendre' tant que la régie n'a pas encore écrit le contenu du cadre.
  const blankVerdict = (f) => {
    if (!blankShape(f)) return 'non';
    let d = null;
    try { d = f.contentDocument; } catch (_) { /* cadre fermé */ }
    if (!d || !d.body) return 'pub'; // contenu illisible : la forme suffit
    if (d.querySelector('input,textarea,select,form,video')) return 'non';
    if ([...d.querySelectorAll('a[href],img[src]')].some((x) => awayUrl(x.href || x.src))) return 'pub';
    const els = [...d.body.querySelectorAll('*')].slice(0, 40);
    if (els.some((e) => { const m = /url\(["']?([^"')]+)/.exec(getComputedStyle(e).backgroundImage); return !!m && awayUrl(m[1]); })) return 'pub';
    const n = (tries.get(f) || 0) + 1;
    tries.set(f, n);
    const written = els.some((e) => !/^(SCRIPT|STYLE|LINK|META)$/.test(e.tagName)) || (d.body.innerText || '').trim();
    if (written || n > 20) return 'non';
    blankWait = true;
    return 'attendre';
  };
  // Cadre suspect tenu invisible dès son insertion, le temps du verdict : la fausse notification ne s'affiche
  // jamais, et un cadre légitime réapparaît aussitôt jugé.
  const veiled = new WeakMap();
  const veil = (f) => {
    if (veiled.has(f) || hidden.has(f)) return;
    veiled.set(f, [f.style.getPropertyValue('visibility'), f.style.getPropertyPriority('visibility')]);
    f.style.setProperty('visibility', 'hidden', 'important');
  };
  const unveil = (f) => {
    const v = veiled.get(f);
    if (!v) return;
    veiled.delete(f);
    if (v[0]) f.style.setProperty('visibility', v[0], v[1]); else f.style.removeProperty('visibility');
  };
  // Le verdict de forme demande la place du cadre à l'écran. La demander dès l'insertion forçait un calcul complet de la page à chaque
  // cadre ; le navigateur prévient ici juste après son propre calcul et juste avant d'afficher : même protection, sans ce coût.
  const vusCadres = new WeakSet();
  const forme = typeof ResizeObserver === 'function' ? new ResizeObserver((l) => {
    for (const { target: f } of l) {
      if (f.isConnected && !f.getClientRects().length) continue; // posé caché : jugé au moment où il est montré
      forme.unobserve(f);
      try { if (!hidden.has(f) && !by(f) && blankShape(f)) veil(f); } catch (_) { /* jamais bloquant */ }
    }
  }) : null;
  const cadres = document.getElementsByTagName('iframe'); // liste tenue à jour par le navigateur
  const quick = () => {
    if (!top || !forme) return;
    for (let i = 0; i < cadres.length; i++) {
      const f = cadres[i];
      if (vusCadres.has(f)) continue;
      vusCadres.add(f);
      const src = (f.getAttribute('src') || '').trim();
      if (!src || /^(about:blank|javascript:)/i.test(src)) forme.observe(f);
    }
  };
  // Calque vide posé au même endroit (piège à clics) : retiré avec.
  const twins = (f) => {
    const r = f.getBoundingClientRect();
    for (const e of [...document.documentElement.children, ...(document.body ? document.body.children : [])]) {
      if (e === f || hidden.has(e) || e.children.length || (e.textContent || '').trim() || getComputedStyle(e).position !== 'fixed') continue;
      const q = e.getBoundingClientRect();
      if (Math.abs(q.left - r.left) <= 4 && Math.abs(q.top - r.top) <= 4 && Math.abs(q.width - r.width) <= 4) {
        hidden.add(e);
        e.style.setProperty('display', 'none', 'important');
        e.setAttribute('data-astra-cache', '');
      }
    }
  };

  // ───────── Emplacements restés vides ─────────
  // La pub bloquée laisse son emplacement vide : un grand trou blanc, parfois surmonté de « Publicité ». Un bloc qui
  // porte un nom de pub et ne contient rien d'autre qu'une étiquette est replié ; il réapparaît aussitôt si autre
  // chose s'y écrit (le site s'en sert finalement). Ce n'est pas compté comme un blocage.
  const SLOT_WORDS = new Set(['ad', 'ads', 'adv', 'advert', 'adverts', 'advertising', 'advertisement', 'advertisements', 'adslot',
    'adslots', 'adunit', 'adbox', 'adcontainer', 'adwrapper', 'adzone', 'adplaceholder', 'dfp', 'gpt', 'pub', 'pubs', 'publicite',
    'publicit', 'publicidad', 'pubblicita', 'werbung', 'anzeige', 'sponsor', 'sponsored', 'banner', 'banniere', 'habillage',
    'megaban', 'pave', 'outbrain', 'taboola', 'teads']);
  const SLOT_TAGS = /^(DIV|SECTION|ASIDE|INS|FIGURE)$/;
  // Noms qui ne servent qu'à la pub (« banner » ou « sponsor » peuvent nommer autre chose) : le dessin de fond d'un tel bloc est
  // un remplissage en attendant la pub, il ne le rend pas utile.
  const SLOT_PUR = new Set([...SLOT_WORDS].filter((w) => !/^(banner|banniere|habillage|pave|sponsor|sponsored)$/.test(w)));
  const balisePub = (e) => e.tagName.includes('-') && words(e.tagName).some((w) => SLOT_PUR.has(w)); // <r-pub>, <ad-slot>…
  const NAMED = 'div[class],div[id],section[class],section[id],aside[class],aside[id],ins[class],ins[id],figure[class],figure[id],'
    + 'r-pub,ad-slot,ad-unit,ad-container,ad-banner,ad-placeholder,dfp-ad,google-ad,gpt-ad,pub-slot,pub-banner,x-ad,app-ad,app-pub,app-ads'; // balises maison de sites
  const HINT = /ad|pub|dfp|gpt|sponsor|banner|banniere|habillage|megaban|pave|outbrain|taboola|teads|werbung|anzeige/i;
  const words = (s) => String(s || '').replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase().split(/[^a-z0-9]+/);
  const slotPur = (e) => balisePub(e) || words(e.id).some((w) => SLOT_PUR.has(w)) || words(e.getAttribute('class')).some((w) => SLOT_PUR.has(w));
  const slotNamed = (e) => balisePub(e) || words(e.id).some((w) => SLOT_WORDS.has(w))
    || words(typeof e.className === 'string' ? e.className : '').some((w) => SLOT_WORDS.has(w));
  const LABEL = /ad feedback|report (this )?ad(vertisement)?|signaler (cette |la )?(pub(licit[ée])?|annonce)|publicit[ée]s?|annonces?|advertisements?|advertising|sponsoris[ée]e?s?|sponsored|anzeigen?|werbung|publicidad|pubblicit[àa]|la suite (de l'article )?(apr[èe]s|ci-dessous)( cette| la)?( publicit[ée])?|(article|story|content) continues below( this)?( ad| advertisement)?|scroll (down )?to continue( with content)?|continue reading below|\bads?\b|\bpub\b/gi;
  const textOf = (el) => {
    let s = '';
    const w = document.createTreeWalker(el, NodeFilter.SHOW_TEXT, {
      acceptNode: (n) => (n.parentElement && n.parentElement.closest('script,style,noscript,template') ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT),
    });
    for (let n = w.nextNode(); n && s.length < 400; n = w.nextNode()) s += ' ' + n.data;
    return s;
  };
  const shadowOf = (e) => { try { return e.shadowRoot || (chrome.dom && chrome.dom.openOrClosedShadowRoot ? chrome.dom.openOrClosedShadowRoot(e) : null); } catch (_) { return null; } };
  // Vide : pas d'image, de vidéo, de cadre, de champ, de composant ni d'image de fond ; du texte, seulement l'étiquette.
  const emptySlot = (el) => {
    const all = el.getElementsByTagName('*');
    if (all.length > 40) return false;
    if (el.querySelector('img,picture,video,audio,canvas,iframe,frame,object,embed,input,select,textarea,[contenteditable]')) return false;
    const pur = slotPur(el);
    for (const e of [el, ...all]) {
      if ((e.tagName.includes('-') && !balisePub(e)) || shadowOf(e)) return false;
      if (e.tagName.toLowerCase() === 'svg' && (parseFloat(e.getAttribute('width')) || 100) > 48) return false;
      if (!pur && getComputedStyle(e).backgroundImage !== 'none') return false;
    }
    return textOf(el).replace(LABEL, '').replace(/[\s\-–—·|:•×✕]+/g, '').length < 3;
  };
  const folded = new Map(); // bloc replié -> style « display » d'origine et contenu au moment du repli
  const given = new WeakSet(); // blocs rendus au site (il s'en sert) : plus jamais repliés
  // Au-delà de 40 éléments, un bloc n'est jamais vide (emptySlot) : la longueur de son texte n'y apprendrait rien.
  const sigOf = (el) => { const n = el.getElementsByTagName('*').length; return n > 40 ? String(n) : n + ':' + el.textContent.length; };
  const fold = (el) => {
    folded.set(el, [el.style.getPropertyValue('display'), el.style.getPropertyPriority('display'), sigOf(el)]);
    el.style.setProperty('display', 'none', 'important');
    el.setAttribute('data-astra-vide', '');
  };
  const unfold = (el) => {
    const v = folded.get(el);
    folded.delete(el);
    el.removeAttribute('data-astra-vide');
    if (v && v[0]) el.style.setProperty('display', v[0], v[1]); else el.style.removeProperty('display');
    given.add(el);
  };
  // Emplacements candidats, trouvés une fois à leur arrivée dans la page puis regardés pendant 30 s au plus,
  // seulement quand leur contenu change : le coût reste minime même sur une page énorme qui bouge sans arrêt.
  const slots = new Map(); // bloc -> { sig, t }
  let fresh = []; // éléments ajoutés depuis le dernier tour
  let freshAll = true; // toute la page à parcourir (premier tour, ou trop d'ajouts d'un coup)
  const consider = (e) => {
    if (slots.has(e) || folded.has(e) || given.has(e)) return;
    if (!(HINT.test(e.id + ' ' + e.className) || e.tagName.includes('-')) || !slotNamed(e)) return;
    slots.set(e, { sig: '', t: performance.now() });
  };

  // ───────── Contenus sponsorisés du site lui-même ─────────
  // Article, recette ou produit payé par une marque, servi par le site : aucune régie à bloquer, mais la loi oblige à l'étiqueter.
  // Une étiquette seule dans son coin désigne sa carte ; la carte est retirée si elle ressemble à ses voisines (élément de liste),
  // ou si elle porte aussi un nom de pub. Un lien « Publicité » de pied de page ou de rubrique n'est pas une étiquette.
  const ETIQUETTE = /^[\s[(•·|]*((contenus?|articles?|offres?|annonces?) )?(sponsoris[ée]e?s?|publicit[ée]|publi-?(r[ée]dactionnel|reportage)|sponsored|promoted|advertisement|advertorial|anzeige|gesponsert|patrocinado|sponsorizzato|gesponsord)[\s\])•·|:]*$/i;
  const MOT = /sponsor|publi|promoted|advert|anzeige|patrocinado/i;
  const cartes = new Set();
  const PIED = 'footer,nav,header,form,[role="navigation"],[role="contentinfo"],[contenteditable],[class*="footer" i],[id*="footer" i],[class*="menu" i],[class*="breadcrumb" i],[class*="cookie" i],[class*="consent" i]';
  const etiquettes = (root) => {
    if (!top || cartes.size > 200) return;
    // Textes courts lus un par un : bien plus rapide qu'une requête XPath sur une grande page.
    const marche = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    for (let n, i = 0; i < 200 && (n = marche.nextNode());) {
      if (n.length >= 60 || !MOT.test(n.data)) continue;
      i++;
      const e = n.parentElement;
      if (e && ETIQUETTE.test(n.data) && !/^(SCRIPT|STYLE|NOSCRIPT|TEMPLATE|TITLE|OPTION)$/.test(e.tagName)) cartes.add(e);
    }
  };
  // Deux blocs du même genre : même balise et même première classe ; sans classe, même début de contenu.
  const genre = (e) => {
    const c = (e.getAttribute('class') || '').trim().split(/\s+/)[0], f = e.firstElementChild;
    return e.tagName + '.' + (c || '/' + (f ? f.tagName + '.' + (f.getAttribute('class') || '') : ''));
  };
  const MELANGE = /(^|[^a-z])(has|with|no|without|avec|sans|content|contenu|main|list|liste|page|wrapper)([^a-z]|$)/i;
  const carteDe = (e) => {
    const seul = (e.textContent || '').trim();
    const pied = e.closest(PIED);
    if (!ETIQUETTE.test(seul) || (pied && !slotPur(pied))) return null; // « pub__footer » : le bas d'un bloc de pub, pas celui du site
    const lien = e.closest('a,button');
    if (lien && (lien.textContent || '').trim() === seul && !lien.querySelector('img,picture')) return null;
    let nom = null, liste = false;
    for (let c = e.parentElement, i = 0; c && i < 10 && c !== document.body && !/^(MAIN|HTML)$/.test(c.tagName); c = c.parentElement, i++) {
      const r = c.getBoundingClientRect();
      if (r.height > 720 || r.width * r.height > innerWidth * innerHeight * 0.75) break;
      // Lecteur (podcast ou vidéo parrainés) : c'est un contenu du site, pas une carte de pub.
      if (/player|lecteur|podcast/i.test(c.id + ' ' + (c.getAttribute('class') || '')) || c.querySelector('main,article article,h1,form,textarea,audio,video') || (c.textContent || '').length > 3000) break;
      if (/^(DIV|SECTION|ASIDE|LI|ARTICLE)$/.test(c.tagName) && slotPur(c) && !MELANGE.test(c.id + ' ' + (c.getAttribute('class') || ''))) nom = c;
      // Plus d'une carte là-dedans : c'est la liste elle-même, on ne monte plus (sauf vers un bloc nommé « pub »).
      if (liste || c.querySelectorAll('img,picture > source:first-child').length > 3 || new Set([...c.querySelectorAll('a[href]')].map((a) => a.href)).size > 4) { liste = true; continue; }
      if (r.width < 90 || r.height < 60) continue;
      // Élément de liste : illustré ou cliquable, avec un titre, et au moins un voisin du même genre.
      const g = genre(c), p = c.parentElement;
      const voisin = p && [...p.children].slice(0, 60).find((v) => v !== c && v.childElementCount && genre(v) === g);
      if (!voisin) continue;
      const texte = (c.textContent || '').replace(/\s+/g, ' ').trim().length - seul.length;
      if (texte >= 12 && texte <= 900 && (c.querySelector('img,picture,a[href]') || c.closest('a[href]'))) {
        // Un intertitre de l'article dans le même bloc que la pub : seule la pub s'en va.
        const k = encartDe(e, seul);
        return k && c.contains(k) && [...c.querySelectorAll('h2,h3,h4')].some((h) => !k.contains(h)) ? k : c;
      }
      if (c.querySelector('img,picture')) liste = true; // la carte s'arrête ici : son titre est l'étiquette elle-même
    }
    return nom || encartDe(e, seul);
  };
  // Encart isolé dans un article : aucun voisin à qui le comparer. Il faut donc que le site ait lui-même déclaré publicitaires tous
  // ses liens (« sponsored », « nofollow »). Seul le plus petit bloc qui les contient est retiré : ce qui suit appartient à l'article.
  const encartDe = (e, seul) => {
    let c = e.parentElement;
    for (let i = 0; c && i < 8 && !c.querySelector('a[href]'); i++) c = c.parentElement;
    if (!c || !/^(DIV|SECTION|ASIDE|FIGURE)$/.test(c.tagName) || !c.parentElement.closest('article,main') || c.querySelector('main,article,h1,form,textarea,audio,video,iframe') || !c.querySelector('img,picture')) return null;
    const liens = [...c.querySelectorAll('a[href]')], r = c.getBoundingClientRect(), texte = c.innerText.trim().length - seul.length;
    return liens.length <= 6 && liens.every((a) => /(^|\s)(sponsored|nofollow)(\s|$)/i.test(a.rel)) && r.width >= 250 && r.height >= 100 && r.height <= 720 && texte >= 12 && texte <= 600
      && !/player|lecteur|podcast|comment|avis|review/i.test(c.id + ' ' + (c.getAttribute('class') || '')) ? c : null;
  };
  const retirerCartes = (over) => {
    for (const e of cartes) {
      if (over()) return;
      if (!e.isConnected) { cartes.delete(e); continue; }
      if (!e.getClientRects().length) continue; // pas encore affichée
      cartes.delete(e);
      const c = carteDe(e);
      if (c && !hidden.has(c)) hide(c);
    }
  };
  const discover = (root) => {
    if (root.nodeType !== 1 || !root.isConnected) return;
    if (root.tagName.includes('-')) consider(root);
    if (SLOT_TAGS.test(root.tagName) && (root.id || typeof root.className === 'string' && root.className)) consider(root);
    if (root.firstElementChild) for (const e of root.querySelectorAll(NAMED)) consider(e);
    etiquettes(root);
  };
  const noted = (records) => {
    if (!top || freshAll) return;
    for (const m of records) for (const n of m.addedNodes) if (n.nodeType === 1) fresh.push(n);
    if (fresh.length > 3000) { fresh = []; freshAll = true; }
  };
  const emptySlots = (over) => {
    for (const [el, v] of [...folded]) {
      if (!el.isConnected) { folded.delete(el); continue; }
      const sig = sigOf(el);
      if (sig === v[2]) continue; // rien n'a changé dedans
      v[2] = sig;
      if (!emptySlot(el)) unfold(el);
    }
    if (freshAll) { freshAll = false; fresh = []; discover(document.documentElement); }
    if (fresh.length > 1) {
      const lot = new Set(fresh);
      fresh = [...lot].filter((n) => { for (let p = n.parentNode; p; p = p.parentNode) if (lot.has(p)) return false; return n.isConnected; });
    }
    while (fresh.length && !over()) discover(fresh.pop());
    // Lectures d'abord, écritures ensuite : replier un bloc entre deux mesures forcerait la page entière à se
    // recalculer à chaque fois.
    const now = performance.now();
    const toFold = new Set();
    for (const [el, s] of slots) {
      if (over()) break;
      if (!el.isConnected || folded.has(el) || now - s.t > 30000) { slots.delete(el); continue; }
      const sig = sigOf(el);
      if (s.sig && sig === s.sig) continue; // déjà vu avec du contenu, rien n'a changé
      const r = el.getBoundingClientRect();
      if (r.width < 20 || r.height < 20) continue; // sans taille pour l'instant : revu au prochain tour
      s.sig = sig;
      if (el.closest('[data-astra-vide]') || !emptySlot(el)) continue;
      slots.delete(el);
      toFold.add(el);
    }
    const gone = (c) => folded.has(c) || toFold.has(c) || c.offsetParent === null || /^(SCRIPT|STYLE|LINK|META)$/.test(c.tagName);
    for (const el of [...toFold]) {
      // Enveloppe qui ne contenait que ce bloc : repliée aussi.
      for (let p = el.parentElement, i = 0; i < 2 && p && p !== document.body && /^(DIV|SECTION|ASIDE|FIGURE)$/.test(p.tagName); i++, p = p.parentElement) {
        // Une enveloppe n'a que quelques enfants : inutile de parcourir une liste de milliers d'articles.
        if (given.has(p) || toFold.has(p) || p.childElementCount > 8) break;
        let only = true;
        for (const c of p.children) if (!gone(c)) { only = false; break; }
        if (!only || !emptySlot(p)) break;
        toFold.add(p);
      }
    }
    for (const el of toFold) fold(el);
  };

  // Liens déjà jugés (même site, contenu intégré, lien sans image, image chargée hors format) : plus regardés,
  // jusqu'à ce qu'une nouvelle régie soit apprise. Les très grosses pages restent fluides.
  let settled = new WeakSet();
  const tries3 = new WeakMap();
  // Un cadre : 'pub', 'non' ou 'attendre'.
  const judgeFrame = (f) => {
    const host = hostOf(f.src);
    if (host && (siteOf(host) === mySite || safe(host))) return 'non';
    const author = by(f);
    // Cadre sans adresse (about:blank, srcdoc) : seulement s'il a été inséré par le script d'un autre site,
    // ou s'il a tout d'une fausse notification (régie cachée dans le code du site lui-même).
    if (!host && (!author || isContent(author))) {
      if (author || !top) return 'non';
      const v = blankVerdict(f);
      if (v === 'pub') twins(f);
      return v;
    }
    if ((host && knownAd(host)) || (author && knownAd(author))) return 'pub';
    const r = f.getBoundingClientRect();
    if (!r.width || !r.height) return 'non';
    // Hors format standard : seulement un petit cadre fixé à l'écran (fausse notification, bulle flottante).
    if (!adSize(r.width, r.height) && !(card(r) && fixedUp(f) && (host ? !safe(host) && !partner(host) : !safe(author) && !partner(author)))) return 'non';
    learn(host);
    learn(author);
    return 'pub';
  };
  const scan = () => {
    if (!document.documentElement) return;
    blankWait = false;
    const t0 = performance.now();
    let more = false;
    const over = () => { if (performance.now() - t0 > 12) more = true; return more; };
    // 1. Cadres aux formats publicitaires, ou venant d'une régie connue.
    for (const f of document.querySelectorAll('iframe,frame')) {
      if (hidden.has(f)) continue;
      const v = judgeFrame(f);
      if (v === 'pub') hide(f);
      else if (v === 'non') unveil(f);
    }
    // 2. Images cliquables aux formats publicitaires vers un autre site, liens vers une régie connue.
    for (const a of document.querySelectorAll('a[href]')) {
      if (hidden.has(a) || settled.has(a)) continue;
      if (over()) break;
      const host = hostOf(a.href);
      if (!host || siteOf(host) === mySite || isContent(host)) { settled.add(a); continue; }
      if (knownAd(host)) { if (boutonMur(a)) settled.add(a); else hide(a); continue; }
      const img = a.querySelector('img');
      if (!img || (PANNEAU && a.closest(PANNEAU))) { settled.add(a); continue; }
      const r = img.getBoundingClientRect();
      if (r.width && adSize(r.width, r.height)) { hide(a); learn(by(a)); } else if (img.complete && r.width) settled.add(a);
    }
    // 3. Blocs insérés par le script d'un autre site, dont les vignettes passent par un traceur de clics.
    for (const box of document.querySelectorAll('[data-astra-by]')) {
      if (hidden.has(box)) continue;
      const author = box.getAttribute('data-astra-by');
      if (!author || safe(author) || partner(author)) continue;
      if (knownAd(author)) { hide(box); continue; }
      const n3 = (tries3.get(box) || 0) + 1;
      if (n3 > 20 || over()) continue;
      tries3.set(box, n3);
      const links = [...box.querySelectorAll('a[href]')].filter((a) => {
        const h = hostOf(a.href);
        return h && siteOf(h) !== mySite && !isContent(h) && imageIn(a)
          && (siteOf(h) === siteOf(author) || knownAd(h) || trackerish(a.href));
      });
      if (!links.length) continue;
      hide(box);
      learn(author);
    }
    // 4. Cadre d'un autre site rempli de vignettes qui passent par un traceur de clics (bloc « sponsorisé ») :
    //    vidé ici, et sa régie apprise pour ce site.
    if (!top && !frameDone && topSite && mySite !== topSite && !isContent(myHost) && document.body) {
      const tiles = [...document.querySelectorAll('a[href]')].filter((a) => {
        const h = hostOf(a.href);
        return h && siteOf(h) !== topSite && trackerish(a.href) && imageIn(a);
      });
      if (tiles.length >= 2) {
        frameDone = true;
        document.documentElement.style.setProperty('visibility', 'hidden', 'important');
        tell('masque');
        tell('appris:' + myHost + ':page');
      }
    }
    // 5. Carte flottante posée par le script d'un autre site (fausse notification « Get a Free VPN », bulle « Skip Ad ») :
    //    petite, fixée à l'écran, avec une image, sans champ à remplir ni vidéo. Discussions, cookies et lecteurs exclus.
    if (top) {
      let waiting = false;
      for (const el of document.querySelectorAll('[data-astra-by]')) {
        if (hidden.has(el) || /^(IFRAME|A|LINK)$/.test(el.tagName)) continue;
        const author = el.getAttribute('data-astra-by');
        if (safe(author) || partner(author)) continue;
        const n = (tries.get(el) || 0) + 1;
        if (n > 20 || over()) continue;
        tries.set(el, n);
        const parts = partsOf(el);
        if (!parts.some(fixedCard)) { waiting = true; continue; }
        if (parts.some((e) => /^(INPUT|TEXTAREA|SELECT|VIDEO)$/.test(e.tagName) || (e.tagName === 'IFRAME' && hostOf(e.src) && safe(hostOf(e.src))))) { tries.set(el, 99); continue; }
        if (!parts.some(pictured)) { waiting = true; continue; }
        hide(el);
        learn(author);
      }
      if (waiting || blankWait) setTimeout(later, 1000);
      // 6. Emplacements de pub restés vides : repliés.
      emptySlots(over);
      // 7. Cartes étiquetées « Sponsorisé ».
      retirerCartes(over);
    }
    if (more) setTimeout(later, 100); // temps de passage dépassé : la suite au prochain tour
  };
  let frameDone = false;

  // Onglet caché : le tour attend qu'il soit regardé, et se fait alors avant l'affichage.
  let queued = false, du = false;
  const tour = () => {
    if (document.hidden) { du = true; return; }
    try { scan(); } catch (_) { /* jamais bloquant */ }
  };
  const ensuite = window.scheduler && scheduler.postTask ? (f) => { scheduler.postTask(f, { priority: 'user-blocking' }).catch(() => {}); } : (f) => setTimeout(f, 0);
  const later = () => {
    if (queued || du) return;
    queued = true;
    // Juste après un affichage : la mise en page est à jour, la consulter ne coûte presque rien. Au plus tard une demi-seconde après.
    setTimeout(() => {
      let fait = false; // un seul tour par demande : le minuteur de secours ne relance pas le suivant
      const go = () => { if (fait) return; fait = true; queued = false; tour(); };
      requestAnimationFrame(() => ensuite(go));
      setTimeout(go, 500);
    }, top ? 280 : 700); // cadre intégré (vidéo, message…) : il change sans arrêt, et il y a peu à y retirer
  };
  document.addEventListener('visibilitychange', () => { if (du && !document.hidden) { du = false; tour(); } });
  // Surveillance dès le début du chargement : les cadres suspects sont voilés avant même d'être affichés.
  let started = false, watching = false;
  const mo = new MutationObserver((records) => {
    try { quick(); } catch (_) { /* jamais bloquant */ }
    if (started) { noted(records); later(); }
  });
  const watch = () => {
    if (watching || !document.documentElement) return;
    watching = true;
    mo.observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['src', 'width', 'height', 'data-astra-by'] });
  };
  watch();
  const start = () => {
    started = true;
    freshAll = true; // un tour a pu passer pendant le chargement : la suite de la page n'avait pas été notée
    watch();
    later();
    // Les cadres prennent leur taille un peu après leur insertion.
    let n = 0;
    const t = setInterval(() => { later(); if (++n >= 15) clearInterval(t); }, 1000);
  };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, { once: true });
  else start();
})();
