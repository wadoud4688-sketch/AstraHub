// AstraBlocker — anti pop-up (dans la page, chaque cadre).
// Une fenêtre ou un onglet ne s'ouvre que si l'on a vraiment cliqué sur ce qui le demande : rien au clic sur une
// zone vide, sur un calque invisible posé sur la page, ni à la place du lien cliqué ; une seule fenêtre par clic.
// Sont aussi stoppés : les pop-unders (fenêtre glissée derrière), la redirection de l'onglet juste après un pop-up,
// les liens de pub du site lui-même (« murs de pubs », sauf le clic de l'utilisateur sur ce lien en mode « mur de
// pubs »), les demandes de notifications sans clic et les rafales de boîtes d'alerte. Rien n'est envoyé nulle part.
// Tout est jugé sur le comportement (qui ouvre, comment, à la place de quoi), jamais sur une liste de sites : un site ou
// une régie qui change de domaine est traité pareil. Dans le doute, la fenêtre est retenue et un avis propose de l'ouvrir.
// Page de vérification Cloudflare (« Vérification de sécurité en cours ») : le script s'en retire entièrement, le
// navigateur y est tel quel. Et quand AstraBlocker a fermé une fenêtre de la page (cookies, lettre d'information),
// les écouteurs qu'elle laisse derrière elle ne peuvent plus empêcher d'écrire dans un champ.
(() => {
  'use strict';
  if (window.__astraGarde) return;
  // Cadre vide d'une page de vérification : la page répond qu'AstraBlocker s'en est retiré, rien n'est posé ici non plus.
  try {
    if (window.parent !== window && !window.parent.document.dispatchEvent(new window.parent.CustomEvent('astrablocker-verif', { cancelable: true }))) return;
  } catch (_) { /* cadre d'un autre site */ }

  // ───────── Page de vérification Cloudflare ─────────
  // Elle contrôle que le navigateur est bien d'origine : les fonctions remplacées ici la feraient tourner sans fin.
  // Reconnue avant l'exécution de son premier script ; tout est alors remis comme à l'origine.
  const origine = [];
  const garder = (o, noms) => { for (const p of noms) origine.push([o, p, Object.getOwnPropertyDescriptor(o, p)]); };
  const SOURIS = ['onclick', 'onmousedown', 'onmouseup', 'onpointerdown'];
  garder(window, ['__astraGarde', 'open', 'focus', 'alert', 'confirm', 'prompt', ...SOURIS]);
  garder(Window.prototype, SOURIS);
  garder(Document.prototype, SOURIS);
  garder(Node.prototype, ['appendChild', 'insertBefore', 'replaceChild']);
  garder(Element.prototype, ['append', 'prepend', 'replaceChildren', 'after', 'before', 'replaceWith', 'insertAdjacentElement', 'insertAdjacentHTML', 'innerHTML']);
  garder(EventTarget.prototype, ['addEventListener', 'removeEventListener', 'dispatchEvent']);
  garder(HTMLElement.prototype, ['click']);
  garder(HTMLFormElement.prototype, ['submit', 'requestSubmit']);
  garder(Document.prototype, ['open']);
  garder(HTMLIFrameElement.prototype, ['contentWindow']);
  if (window.Notification) garder(Notification, ['requestPermission']);
  if (window.PushManager) garder(PushManager.prototype, ['subscribe']);
  const ecoute = new AbortController(); // écouteurs posés ici : retirés d'un coup
  let retire = false;
  const seRetirer = () => {
    retire = true;
    ecoute.abort();
    for (const [o, p, d] of origine) {
      try { if (d) Object.defineProperty(o, p, d); else delete o[p]; } catch (_) { /* rien */ }
    }
  };
  document.addEventListener('astrablocker-verif', (e) => { if (retire) { e.preventDefault(); e.stopImmediatePropagation(); } });
  if (document.readyState === 'loading') {
    const vus = new Set();
    const guet = new MutationObserver((recs) => {
      for (const r of recs) {
        for (const n of [r.target, ...r.addedNodes]) {
          if (n.nodeName !== 'SCRIPT') continue;
          vus.add(n);
          const t = n.textContent;
          if (t.includes('_cf_chl_opt') && t.includes('/cdn-cgi/challenge-platform/')) { guet.disconnect(); seRetirer(); return; }
        }
      }
      if (vus.size > 6) guet.disconnect(); // une page de vérification n'a qu'un script, au tout début
    });
    guet.observe(document, { childList: true, subtree: true });
    document.addEventListener('DOMContentLoaded', () => guet.disconnect(), { once: true });
  }
  try { Object.defineProperty(window, '__astraGarde', { value: true, configurable: true }); } catch (_) { return; }

  const tell = (k) => { try { document.dispatchEvent(new CustomEvent('astrablocker', { detail: k })); } catch (_) { /* rien */ } };
  const now = () => performance.now();
  const native = (fn, name) => {
    try { Object.defineProperty(fn, 'toString', { value: () => `function ${name}() { [native code] }` }); } catch (_) { /* rien */ }
    return fn;
  };

  // Site d'un nom, d'après la liste officielle (version courte, voir suffixes.js).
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
  const urlOf = (u) => { try { return new URL(String(u), location.href); } catch (_) { return null; } };
  const webSite = (u) => {
    let x = urlOf(u);
    if (x && x.protocol === 'blob:') x = urlOf(x.pathname);
    return x && /^https?:$/.test(x.protocol) ? siteOf(x.hostname) : '';
  };
  // Connexions et partages courants, ouverts par des boutons gérés au niveau de la page.
  const TRUSTED = new Set(['google.com', 'youtube.com', 'facebook.com', 'instagram.com', 'twitter.com', 'x.com', 'linkedin.com',
    'pinterest.com', 'reddit.com', 'whatsapp.com', 'telegram.org', 't.me', 'apple.com', 'microsoft.com', 'microsoftonline.com',
    'live.com', 'discord.com', 'github.com', 'paypal.com', 'steampowered.com', 'steamcommunity.com', 'twitch.tv', 'tiktok.com',
    'spotify.com', 'epicgames.com', 'battle.net', 'amazon.com', 'amazon.fr']);
  const trusted = (site) => TRUSTED.has(site) || /^google\.[a-z.]+$/.test(site);
  const myHost = (() => { try { return new URL(self.origin).hostname; } catch (_) { return location.hostname; } })();
  const mySite = siteOf(myHost);
  // Cadre d'un autre site (pub ou widget intégré) : règles plus strictes.
  const thirdParty = (() => {
    if (window.top === window) return false;
    try { const o = location.ancestorOrigins; return !o.length || siteOf(new URL(o[o.length - 1]).hostname) !== mySite; } catch (_) { return true; }
  })();

  // ───────── Quel script a fait ça ? ─────────
  // L'adresse du script fautif se lit dans la pile d'appels. Les bibliothèques partagées (CDN publics) et les
  // services intégrés courants ne sont jamais tenus pour responsables.
  const LIB = new Set(['googleapis.com', 'gstatic.com', 'google.com', 'jsdelivr.net', 'cloudflare.com', 'unpkg.com', 'jquery.com',
    'bootstrapcdn.com', 'fontawesome.com', 'amazonaws.com', 'githubusercontent.com', 'github.io', 'youtube.com', 'ytimg.com',
    'facebook.net', 'facebook.com', 'twitter.com', 'twimg.com', 'x.com', 'instagram.com', 'recaptcha.net', 'hcaptcha.com',
    'stripe.com', 'paypal.com', 'paypalobjects.com', 'vimeo.com', 'dailymotion.com', 'spotify.com', 'disqus.com', 'tiktok.com',
    'microsoft.com', 'apple.com', 'jsdelivr.com', 'cdnjs.com', 'polyfill.io', 'wp.com', 'wordpress.com', 'shopify.com']);
  const culprit = () => {
    const lim = Error.stackTraceLimit;
    Error.stackTraceLimit = 40;
    const st = new Error().stack || '';
    Error.stackTraceLimit = lim;
    for (const m of st.matchAll(/(https?:\/\/[^\s()]+?):\d+:\d+/g)) {
      let h;
      try { h = new URL(m[1]).hostname; } catch (_) { continue; }
      const s = siteOf(h);
      if (s && s !== mySite && !LIB.has(s)) return h;
    }
    return '';
  };
  const learn = (strong) => { const h = culprit(); if (h) tell('appris:' + h + (strong ? ':fort' : '')); };

  // Éléments insérés par un script d'un autre site : on note lequel (attribut lu par le détecteur de pubs).
  // Sont suivis : cadres, liens vers un nouvel onglet, éléments posés directement sur la page ou fixés à l'écran
  // (fausses notifications, bulles flottantes) et feuilles de style ajoutées.
  const TAG = 'data-astra-by';
  const INSIDE = 'iframe,a[target="_blank"],[style*="fixed"]';
  const onPage = (p) => !!p && (p === document.body || p === document.documentElement);
  const worth = (n, parent) => {
    if (!n || typeof n !== 'object') return false;
    if (n.nodeType === 1) {
      const t = n.tagName;
      if (t === 'IFRAME' || t === 'LINK' || (t === 'A' && n.target === '_blank')) return true;
      if (t === 'SCRIPT' || t === 'STYLE') return false;
      if (onPage(parent) || (n.hasAttribute('style') && n.style.position === 'fixed')) return true;
      return n.firstElementChild !== null && !!n.querySelector(INSIDE);
    }
    return n.nodeType === 11 && (onPage(parent) ? n.children.length > 0 : !!n.querySelector(INSIDE));
  };
  const mark = (n, h) => {
    try {
      if (n.nodeType === 1) n.setAttribute(TAG, h);
      else if (n.nodeType === 11) for (const c of n.children) c.setAttribute(TAG, h);
    } catch (_) { /* rien */ }
  };
  const watchInsert = (proto, name, pick, where) => {
    const real = proto[name];
    if (typeof real !== 'function') return;
    proto[name] = native(function () {
      try {
        const nodes = pick(arguments);
        const parent = where ? where(this, arguments) : this;
        if (nodes.some((n) => worth(n, parent))) { const h = culprit(); if (h) nodes.forEach((n) => mark(n, h)); }
      } catch (_) { /* jamais bloquant */ }
      return real.apply(this, arguments);
    }, name);
  };
  const outer = (t) => t.parentNode;
  // Les trois plus appelées, des milliers de fois sur une grosse page : même travail, au plus court.
  for (const name of ['appendChild', 'insertBefore', 'replaceChild']) {
    const real = Node.prototype[name];
    Node.prototype[name] = native(function () {
      try {
        const n = arguments[0];
        if (worth(n, this)) { const h = culprit(); if (h) mark(n, h); }
      } catch (_) { /* jamais bloquant */ }
      return real.apply(this, arguments);
    }, name);
  }
  for (const name of ['append', 'prepend', 'replaceChildren']) watchInsert(Element.prototype, name, (a) => Array.from(a));
  for (const name of ['after', 'before', 'replaceWith']) watchInsert(Element.prototype, name, (a) => Array.from(a), outer);
  watchInsert(Element.prototype, 'insertAdjacentElement', (a) => [a[1]], (t, a) => (/^(beforebegin|afterend)$/i.test(a[0]) ? t.parentNode : t));
  const htmlWorth = (s) => typeof s === 'string' && /<iframe|target\s*=\s*["']?_blank|position\s*:\s*fixed/i.test(s);
  try {
    const d = Object.getOwnPropertyDescriptor(Element.prototype, 'innerHTML');
    Object.defineProperty(Element.prototype, 'innerHTML', {
      configurable: true, enumerable: d.enumerable, get: d.get,
      set: native(function (v) {
        d.set.call(this, v);
        try { if (htmlWorth(v)) { const h = culprit(); if (h) mark(this, h); } } catch (_) { /* rien */ }
      }, 'set innerHTML'),
    });
    const ia = Element.prototype.insertAdjacentHTML;
    Element.prototype.insertAdjacentHTML = native(function (pos, html) {
      const r = ia.apply(this, arguments);
      try { if (htmlWorth(html)) { const h = culprit(); if (h) mark(/^(afterbegin|beforeend)$/i.test(pos) || !this.parentElement ? this : this.parentElement, h); } } catch (_) { /* rien */ }
      return r;
    }, 'insertAdjacentHTML');
  } catch (_) { /* rien */ }

  // ───────── Le dernier geste réel de l'utilisateur ─────────
  const INTERACTIVE = 'a[href],button,input,select,textarea,label,summary,option,[role="button"],[role="link"],[role="menuitem"],'
    + '[role="tab"],[role="option"],[role="checkbox"],[role="switch"],[onclick],[contenteditable=""],[contenteditable="true"]';
  const firstElement = (path) => path.find((n) => n instanceof Element) || null;
  const interactiveIn = (path) => {
    for (const n of path) {
      if (!(n instanceof Element)) continue;
      if (n === document.body || n === document.documentElement) break;
      if (n.matches(INTERACTIVE)) return n;
    }
    return null;
  };
  // Calque posé sur la page : grand, positionné par-dessus, sans contenu visible.
  const overlay = (el) => {
    for (let n = el, i = 0; n && i < 4 && n !== document.body; n = n.parentElement, i++) {
      const r = n.getBoundingClientRect();
      if (r.width * r.height < innerWidth * innerHeight * 0.45) continue;
      const cs = getComputedStyle(n);
      if (cs.position !== 'fixed' && cs.position !== 'absolute') continue;
      const empty = (n.innerText || '').trim().length < 3 && !n.querySelector('img,video,canvas,svg,picture,iframe');
      if (empty || parseFloat(cs.opacity) < 0.1) return n;
    }
    return null;
  };

  let act = null;
  let enGeste = false, finGeste = 0;
  const plusTard = window.setTimeout.bind(window);
  const gesture = (e) => {
    if (!e.isTrusted) return;
    if (e.type === 'keydown' && e.key !== 'Enter' && e.key !== ' ') return;
    const path = e.composedPath ? e.composedPath() : [e.target];
    const el = firstElement(path);
    // Pendant le geste lui-même (le même « tour » du navigateur) ; une ouverture qui vient après est « différée ».
    enGeste = true;
    clearTimeout(finGeste);
    finGeste = plusTard(() => { enGeste = false; }, 0);
    if (act && act.el === el && now() - act.t < 800) { act.t = now(); return; }
    // Appui puis relâchement : un seul geste, même si un calque s'est glissé entre les deux.
    const suite = act && !/^(pointerdown|keydown)$/.test(e.type) && now() - act.t < 1500 ? act : null;
    const lien = el && el.closest ? el.closest('a[href]') : null;
    act = { t: now(), el, hit: interactiveIn(path), cover: el ? overlay(el) : null, opens: suite ? suite.opens : 0,
      x: e.clientX, y: e.clientY, lien, href: lien ? lien.href : '' };
  };

  // ───────── Caches invisibles posés sur les boutons ─────────
  // Certaines régies posent un bloc vide et transparent, tout au premier plan, exactement sur chaque bouton, lien et
  // champ : le clic part dans la pub, le menu ne s'ouvre pas et le champ ne reçoit rien. Reconnus à leur forme (vide,
  // sans couleur, premier plan extrême, calqué sur un élément cliquable), ils sont rendus traversables dès que la souris
  // arrive dessus : le clic suivant touche le vrai bouton.
  const perces = new WeakSet();
  const caches = (e) => {
    if (perces.has(e)) return true;
    if (!(e instanceof HTMLElement) || !/^(DIV|SPAN|INS|SECTION)$/.test(e.tagName) || e.childNodes.length || e.shadowRoot) return false;
    if (e.matches('[role],[tabindex],[title],[aria-label],[draggable="true"],[contenteditable]')) return false;
    const cs = getComputedStyle(e);
    if (!/^(fixed|absolute)$/.test(cs.position) || !(parseInt(cs.zIndex, 10) >= 1000000)) return false;
    return (parseFloat(cs.opacity) < 0.05 || (/^(transparent|rgba\(.*, 0(\.0\d*)?\))$/.test(cs.backgroundColor) && cs.backgroundImage === 'none'))
      && cs.boxShadow === 'none' && !(parseFloat(cs.borderTopWidth) > 0) && cs.backdropFilter === 'none';
  };
  const cliquable = (e) => e.matches(INTERACTIVE) || getComputedStyle(e).cursor === 'pointer';
  // Ce qui se trouve dessous : le vrai élément, si le cache a bien été calqué sur un élément cliquable.
  const dessous = (cache, x, y) => {
    const c = cache.getBoundingClientRect();
    const pile = document.elementsFromPoint(x, y).filter((e) => e !== cache && !caches(e));
    const ok = pile.slice(0, 6).some((e) => {
      const r = e.getBoundingClientRect();
      const commun = Math.max(0, Math.min(c.right, r.right) - Math.max(c.left, r.left)) * Math.max(0, Math.min(c.bottom, r.bottom) - Math.max(c.top, r.top));
      return commun > 0.7 * Math.max(c.width * c.height, r.width * r.height) && cliquable(e);
    });
    return ok ? pile[0] : null;
  };
  let perce = false;
  const percer = (e) => {
    const el = e.isTrusted && e.target;
    if (!el || !caches(el)) return null;
    const vrai = dessous(el, e.clientX, e.clientY);
    if (!vrai && !perces.has(el)) return null;
    perces.add(el);
    el.style.setProperty('pointer-events', 'none', 'important');
    if (!perce) { perce = true; tell('popup'); }
    return vrai;
  };
  for (const type of ['pointerover', 'pointermove']) window.addEventListener(type, percer, { capture: true, passive: true, signal: ecoute.signal });
  // Appui sans survol avant (écran tactile, cache apparu à l'instant) : l'appui est retiré à la pub et rendu au vrai élément.
  let rendu = null;
  const appui = (e) => {
    if (!e.isTrusted) return;
    if (e.type === 'pointerdown') { const vrai = percer(e); rendu = vrai ? { t: now(), vrai } : null; }
    if (!rendu || now() - rendu.t > 1500) { rendu = null; return; }
    const { vrai } = rendu;
    if (e.type === 'click' && e.composedPath().includes(vrai)) { rendu = null; return; }
    if (e.cancelable && !/^(pointer|touch)/.test(e.type)) e.preventDefault();
    e.stopImmediatePropagation();
    if (e.type !== 'click') return;
    rendu = null;
    act = { t: now(), el: vrai, hit: vrai.closest(INTERACTIVE), cover: null, opens: 0 };
    if (champ(vrai)) vrai.focus();
    if (vrai.click) vrai.click(); else vrai.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, composed: true, view: window }));
  };
  for (const type of ['pointerdown', 'mousedown', 'touchstart', 'pointerup', 'mouseup', 'touchend', 'click']) window.addEventListener(type, appui, { capture: true, signal: ecoute.signal });

  for (const type of ['pointerdown', 'mousedown', 'mouseup', 'click', 'auxclick', 'touchend', 'keydown']) window.addEventListener(type, gesture, { capture: true, signal: ecoute.signal });

  // Écouteurs de clic posés sur toute la page (les scripts de pop-under s'y accrochent) : on sait quand l'un d'eux s'exécute.
  let inGlobal = 0;
  let inCapture = 0; // écouteur de toute la page, exécuté avant l'élément visé
  const MOUSE = /^(click|auxclick|mousedown|mouseup|pointerdown|pointerup|touchstart|touchend)$/;
  // Clavier : suivi pour la même raison par « Champs de saisie » plus bas, sans compter comme un clic.
  const KEYS = /^(keydown|keypress)$/;
  const isGlobal = (o) => o === window || o === document || o === document.documentElement || o === document.body;
  const wrappers = new WeakMap();
  const wrap = (fn) => {
    if (!fn || (typeof fn !== 'function' && typeof fn.handleEvent !== 'function')) return fn;
    let w = wrappers.get(fn);
    if (!w) {
      w = function (e) {
        const clic = !e || !KEYS.test(e.type), avant = !!e && e.eventPhase === 1;
        if (clic) inGlobal++;
        if (avant) inCapture++;
        try { return typeof fn === 'function' ? fn.call(this, e) : fn.handleEvent(e); } finally { if (clic) inGlobal--; if (avant) inCapture--; }
      };
      wrappers.set(fn, w);
    }
    return w;
  };
  const realAdd = EventTarget.prototype.addEventListener, realRemove = EventTarget.prototype.removeEventListener;
  // « unload » interdit par la page (règle Permissions-Policy) : Chrome l'ignorerait de toute façon, mais l'erreur
  // serait rangée sous AstraBlocker parce que l'appel passe par ici. Même résultat, sans le bruit.
  const noUnload = (() => {
    try { const p = document.featurePolicy; return !!p && p.features().includes('unload') && !p.allowsFeature('unload'); } catch (_) { return false; }
  })();
  // Fausse alerte reconnue (alertes.js) : elle ne peut plus retenir l'utilisateur par « Voulez-vous vraiment quitter ? ». Chrome suit
  // l'ordre d'arrivée des écouteurs : le nôtre est donc posé juste avant le premier de la page, et seulement si elle en pose un.
  let retenue = false, partir = false;
  document.addEventListener('astrablocker-quitter', () => { partir = true; window.onbeforeunload = null; });
  EventTarget.prototype.addEventListener = native(function addEventListener(type, fn) {
    if (noUnload && type === 'unload' && this === window) return undefined;
    if (type === 'beforeunload' && !retenue && (this === window || this === undefined)) { retenue = true; realAdd.call(window, 'beforeunload', (e) => { if (partir) e.stopImmediatePropagation(); }); }
    if (isGlobal(this) && (MOUSE.test(type) || KEYS.test(type))) { const a = Array.from(arguments); a[1] = wrap(fn); return realAdd.apply(this, a); }
    return realAdd.apply(this, arguments);
  }, 'addEventListener');
  EventTarget.prototype.removeEventListener = native(function removeEventListener(type, fn) {
    if (isGlobal(this) && (MOUSE.test(type) || KEYS.test(type)) && fn && wrappers.has(fn)) { const a = Array.from(arguments); a[1] = wrappers.get(fn); return realRemove.apply(this, a); }
    return realRemove.apply(this, arguments);
  }, 'removeEventListener');
  for (const [proto, owner] of [[Document.prototype, document], [Window.prototype, window]]) {
    for (const name of SOURIS) {
      const d = Object.getOwnPropertyDescriptor(proto, name) || Object.getOwnPropertyDescriptor(owner, name);
      if (!d || !d.set || !d.configurable) continue;
      try {
        Object.defineProperty(proto === Window.prototype && !Object.getOwnPropertyDescriptor(proto, name) ? owner : proto, name, {
          configurable: true, enumerable: d.enumerable, get: d.get,
          set: native(function (fn) { return d.set.call(this, typeof fn === 'function' && isGlobal(this) ? wrap(fn) : fn); }, 'set ' + name),
        });
      } catch (_) { /* rien */ }
    }
  }

  // ───────── Champs de saisie ─────────
  // Une fenêtre de cookies ou d'inscription garde le clavier et la souris pour elle tant qu'on n'y a pas répondu : ses
  // écouteurs, posés sur toute la page, annulent les clics et les touches faits ailleurs. Une fois cette fenêtre fermée
  // par AstraBlocker, ils ne peuvent plus annuler un clic dans un champ de texte ni une lettre tapée dedans. Ce que le
  // champ lui-même refuse (chiffres seulement…) reste refusé.
  let libre = false;
  document.addEventListener('astrablocker-libre', () => { libre = true; });
  const TEXTE = /^(text|search|email|url|tel|password|number|)$/;
  const champ = (n) => (n instanceof HTMLInputElement ? TEXTE.test(n.getAttribute('type') || '') : n instanceof HTMLTextAreaElement || (n instanceof HTMLElement && n.isContentEditable));
  const proteger = (e) => {
    if (!libre || !e.isTrusted) return;
    if (/^key/.test(e.type) && (e.ctrlKey || e.metaKey || e.altKey || !(e.key.length === 1 || /^(Backspace|Delete|Arrow(Left|Right)|Home|End)$/.test(e.key)))) return;
    if (!champ(e.composedPath()[0])) return;
    const annuler = e.preventDefault;
    e.preventDefault = function preventDefault() { if (!inCapture) annuler.call(e); };
  };
  for (const type of ['pointerdown', 'mousedown', 'touchstart', 'click', 'keydown', 'keypress']) window.addEventListener(type, proteger, { capture: true, passive: true, signal: ecoute.signal });

  // Lien dont l'adresse a été échangée pendant le clic, vers un autre site : la vraie adresse est remise, le clic continue.
  const echange = (e) => {
    if (!e.isTrusted || !act || !act.lien || !act.href || act.lien.href === act.href) return;
    const avant = webSite(act.href), apres = webSite(act.lien.href);
    if (!avant || !apres || avant === apres || apres === mySite || bare(act.href) === bare(location.href)) return;
    learn(true);
    act.lien.href = act.href;
    tell('popup');
    tell('piege');
  };
  for (const type of ['click', 'auxclick']) for (const capture of [true, false]) window.addEventListener(type, echange, { capture, signal: ecoute.signal });

  // Lien géant et invisible posé sur la page qui mène ailleurs : le clic est rendu à la page.
  const trap = (e) => {
    if (!e.isTrusted || !act || !act.cover) return;
    const a = act.el && act.el.closest && act.el.closest('a[href]');
    if (!a || webSite(a.href) === mySite || !webSite(a.href)) return;
    e.preventDefault();
    e.stopImmediatePropagation();
    act.cover.remove();
    tell('popup');
    tell('piege');
  };
  window.addEventListener('click', trap, { capture: true, signal: ecoute.signal });
  window.addEventListener('auxclick', trap, { capture: true, signal: ecoute.signal });

  // ───────── Liens de pub du site lui-même (« murs de pubs ») ─────────
  // Avant une vidéo ou un téléchargement, certains sites font passer des pubs par leurs propres liens : un bouton
  // « Continuer » qui ouvre dans un nouvel onglet /go/<jeton>, aussitôt renvoyé vers une régie. Ces liens (connus pour
  // ce site, ou appris par le service de fond) n'ouvrent plus rien : le site compte alors la pub comme bloquée par le
  // navigateur, et rien ne s'ouvre. Seuls les liens du site lui-même suivis d'un jeton sont concernés.
  // Mode « mur de pubs » (site qui vérifie que ses pubs s'ouvrent, sinon la vidéo reste bloquée) : le clic réel de
  // l'utilisateur sur ce lien, visible, ouvre sa pub, une seule par clic ; tout autre moyen de l'ouvrir reste bloqué.
  let redirs = [];
  let mur = false;
  let permis = false; // fenêtres de ce site toujours autorisées par l'utilisateur
  let strict = false; // site déjà pris plusieurs fois à piéger les clics
  // Clé partagée avec relais.js avant le premier script de la page : elle seule permet de changer ces réglages.
  const cle = Array.from(crypto.getRandomValues(new Uint32Array(4)), (n) => n.toString(36)).join('');
  const donnerCle = () => document.dispatchEvent(new CustomEvent('astrablocker-cle', { detail: cle }));
  document.addEventListener('astrablocker-cle?', donnerCle);
  document.addEventListener('astrablocker-cle-ok', () => document.removeEventListener('astrablocker-cle?', donnerCle), { once: true });
  donnerCle();
  document.addEventListener('astrablocker-redirs', (e) => {
    try {
      const v = JSON.parse(String(e.detail));
      if (!v || v.cle !== cle) return;
      permis = v.libre === true;
      strict = v.strict === true;
      const p = Array.isArray(v.p) ? v.p : [];
      redirs = p.filter((x) => typeof x === 'string' && /^\/[\w-]{1,24}\/$/.test(x)).slice(0, 8);
      mur = v.mur === true;
    } catch (_) { /* rien */ }
  });
  const TOKEN = /^[A-Za-z0-9_-]{20,}/;
  const adLink = (u) => {
    if (!redirs.length || !u) return false;
    const x = urlOf(u);
    if (!x || !/^https?:$/.test(x.protocol) || siteOf(x.hostname) !== mySite) return false;
    return redirs.some((p) => x.pathname.startsWith(p) && TOKEN.test(x.pathname.slice(p.length)));
  };
  // Mur de pubs reconnu à sa façon de faire, sans connaître le site : un lien du site vers un nouvel onglet, réduit à un
  // jeton (/mot/<jeton>), dans un encadré qui parle de pubs à ouvrir ou à passer. Retenu ensuite pour ce site.
  const PUBS = /\b(pub(licit[ée])?s?|ads?|advert\w*|sponsor\w*|anuncios?|publicidad|werbung|annonces?)\b/i;
  const PASSER = /onglet|ouvr|contin|passer|d[ée]bloqu|attend|\b(tab|open|skip|unlock|wait|watch)|abrir|continuar/i;
  const murVu = (a) => {
    const x = urlOf(a.href);
    const m = x && siteOf(x.hostname) === mySite && !thirdParty && newWindow(a) && /^(\/[\w-]{1,24}\/)([A-Za-z0-9_-]{32,})\/?$/.exec(x.pathname);
    if (!m || !/\d/.test(m[2]) || !/[a-z]/i.test(m[2])) return false;
    for (let n = a, i = 0; n && i < 8 && n !== document.body; n = n.parentElement, i++) {
      const t = (n.innerText || '').trim();
      if (t.length > 1500) return false;
      if (PUBS.test(t) && PASSER.test(t)) {
        if (!redirs.includes(m[1])) redirs = [...redirs, m[1]].slice(-8);
        tell('mur-vu:' + x.pathname);
        return true;
      }
    }
    return false;
  };
  // Même mur sans lien à jeton : un bouton, ou un lien direct vers la régie. Reconnu à sa phrase (« 5 publicités à passer »,
  // « Watch 3 ads to unlock ») autour d'un bouton pour continuer, dans toutes les langues courantes. Une page qui parle
  // simplement de pubs ou d'annonces n'a pas cette phrase.
  const NOM = '(?:pub(?:licit[ée])?s?|ads?|advert(?:isement)?s?|sponsors?|sponsored (?:links?|pages?|sites?)|anuncios?|publicidad(?:es)?|an[úu]ncios?|werbung(?:en)?|werbeanzeigen?|pubblicit[àa]|reklam\\w*)';
  const BUT = '(?:unlock|continue|watch|access|start|get|play|view|see|proceed|reach|d[ée]bloque[rz]?|continuer|lancer|acc[ée]der|voir|regarder|d[ée]marrer|obtenir|desbloquear|continuar|ver|acceder|acessar|assistir|sbloccare|continuare|guardare|freizuschalten|fortzufahren)';
  const VOIR = '(?:watch|view|open|click|visit|see|complete|regarde\\w*|ouvr\\w*|visite\\w*|voir|passe\\w*|clique\\w*|mira\\w*|abr\\w*|ve|assist\\w*|veja|guarda\\w*|apri\\w*|öffne\\w*|sieh)';
  const OBSTACLE = [
    '(?:^|[^\\p{L}\\d])\\d+\\s+' + NOM + '\\s+(?:à (?:passer|voir|regarder|ouvrir)|restante?s?|to (?:watch|view|go|skip|open|unlock|complete)|left|remaining|por ver|para (?:ver|continuar|desbloquear)|rimanenti|übrig)(?!\\p{L})',
    '(?:^|\\P{L})' + VOIR + '\\s+(?:[\\p{L}\\d]+\\s+){0,3}' + NOM + '(?!\\p{L})[^.!?\\n]{0,60}?(?:to|pour|para|per|um)\\s+(?:[\\p{L}\\d]+\\s+){0,4}' + BUT + '(?!\\p{L})',
    '(?:^|\\P{L})' + BUT + '(?!\\p{L})[^.!?\\n]{0,60}\\s(?:by|en)\\s+(?:watching|viewing|opening|clicking|visiting|regardant|ouvrant|cliquant|visitant|viendo|abriendo)\\s[^.!?\\n]{0,40}?' + NOM + '(?!\\p{L})',
  ].map((r) => new RegExp(r, 'iu'));
  const SUITE = /contin|suivant|next|ouvr|open|voir|regard|watch|view|visit|d[ée]bloqu|unlock|passer|skip|lanc|start|d[ée]marr|cliqu|click|abrir|\bver\b|mira|siguiente|pr[óo]ximo|assist|apri|avanti|weiter|öffnen|\b(pub|ad|anuncio)\b/i;
  const HORS = /premium|\bvip\b|abonn|subscri|suscri|connex|connect|log ?in|sign ?(in|up)|inscri|regist|\bpay|achet|\bbuy\b|compr|checkout|partag|share|sans pub|ad-?free|(remove|no) ads|sin anuncios|sem an/i;
  const murBouton = (el) => {
    if (thirdParty || permis || !(el instanceof HTMLElement)) return false;
    const t = (el.innerText || el.value || el.getAttribute('aria-label') || '').trim();
    if (!t || t.length > 80 || !SUITE.test(t) || HORS.test(t)) return false;
    if (el instanceof HTMLAnchorElement && el.href) {
      const u = urlOf(el.href);
      if (u && /^https?:$/.test(u.protocol) && ((bare(u.href) !== bare(location.href) && !newWindow(el)) || utile(u))) return false;
    }
    for (let n = el, i = 0; n && i < 8 && n !== document.documentElement; n = n.parentElement, i++) {
      const x = (n.innerText || '').trim();
      if (x.length > 1500) return false;
      if (OBSTACLE.some((r) => r.test(x))) return true;
    }
    return false;
  };
  const BOUTONS = 'a,button,[role="button"],input[type="button"],input[type="submit"]';
  // Mur de pubs : c'est l'utilisateur qui clique, un clic pour une pub. Le site ignore un clic fait pendant qu'il vérifie encore le
  // précédent (et bloque son bouton au troisième) : ce clic-là est gardé, puis transmis dès que le site est prêt. Jamais un clic de
  // plus que ceux de l'utilisateur, aucune pub ouverte. Vérification (robot, captcha) : les clics gardés sont oubliés.
  const clicNatif = HTMLElement.prototype.click;
  const ROBOT = /captcha|robot|v[ée]rifi(e|ez|er|cation)\b|\bverif(y|ication)\b|humain|\bhuman\b/i;
  let autoClic = false; // pendant la transmission d'un clic gardé : rien ne s'ouvre
  let suivi = null;
  const NOMBRE = new RegExp('(\\d+)\\s+' + NOM + '(?!\\p{L})', 'iu');
  const boiteMur = (a) => {
    let n = a;
    for (let i = 0; n.parentElement && n.parentElement !== document.body && i < 8; i++) {
      n = n.parentElement;
      const t = n.innerText || '';
      if (PUBS.test(t) && /\d/.test(t)) break;
    }
    return n;
  };
  const visible = (a) => {
    if (!a.isConnected || !a.getClientRects().length || a.closest('[disabled],[aria-disabled="true"],[inert]')) return false;
    const s = getComputedStyle(a);
    return s.visibility !== 'hidden' && s.pointerEvents !== 'none';
  };
  // Attente imposée après chaque clic par l'horloge de la page (« la pub s'est-elle ouverte ? ») : l'horloge est avancée d'autant, et le
  // site pose tout de suite sa question à son serveur, qui décide. Seulement si l'utilisateur est sur la page (le site ne doit pas
  // croire qu'il regardait la pub). Après le mur, l'avance est rendue peu à peu : l'heure ne recule jamais.
  const heure = Date.now;
  let avanceH = 0, renduH = 0, horloge = null;
  const avanceDe = () => (suivi ? avanceH : Math.max(0, avanceH - (now() - renduH) / 2));
  const avancer = (ms) => {
    avanceH += ms;
    if (!horloge) Date.now = horloge = native(function now() { return heure.call(Date) + Math.round(avanceDe()); }, 'now');
  };
  const suivreMur = (lien, bouton) => {
    const s = { a: lien, clic: now(), texte: '', change: now(), etape: '', avance: false, sans: 0, file: 0, cache: 0, pret: false, vus: new Set(), fini: false, tic: now(), lent: false,
      bouton, nom: (lien.innerText || lien.value || '').trim(), url: lien instanceof HTMLAnchorElement && /^https?:/.test(lien.href) ? lien.href : '', defile: 0, eteint: false, reagi: false, courts: 0, fns: new Map(), tour: 0, saute: false, retour: false, places: [] };
    avanceH = avanceDe();
    const lireMur = () => {
      const brut = (boiteMur(s.a).innerText || '').slice(0, 1500), t = brut.replace(/\s+/g, ' ');
      const c = /(\d+)\s*(?:\/|sur|of|de)\s*(\d+)/i.exec(t);
      const r = c ? null : NOMBRE.exec(t); // « 3 pubs restantes » ; un chrono n'est pas une étape
      return { t, brut, etape: c ? c[1] + '/' + c[2] : r ? r[1] : '' };
    };
    const depart = lireMur();
    s.texte = depart.t; s.etape = depart.etape;
    const phrase = (l) => l.replace(/\d+/g, '#').trim();
    const consignes = new Set(depart.brut.split('\n').map(phrase)); // déjà là avant le premier clic
    const dire = (quoi) => { const c = /^\d+\/\d+$/.exec(s.etape); tell('mur-etat:' + quoi + ':' + s.file + ':' + (c ? c[0] : '')); };
    // Le site redemande plusieurs fois à son serveur si la pub s'est ouverte, avec une pause entre deux : ces pauses sont raccourcies
    // pendant qu'il vérifie un clic (même fonction relancée sans que rien ne change à l'écran, ou pause qui n'est pas une seconde
    // ronde). Un compte à rebours affiché garde sa vitesse ; les demandes et les réponses du serveur restent les mêmes.
    const pause = window.setTimeout;
    const courte = native(function setTimeout(f, d, ...r) {
      if (!s.pret && d >= 1000 && d <= 3000 && s.courts < 4 && s.a.isConnected) {
        const ici = lireMur().t, encore = s.fns.get(f) === ici;
        s.fns.set(f, ici);
        if (encore || (d > 1000 && d <= 1250)) { s.courts++; d = 20; }
      }
      return pause.call(window, f, d, ...r);
    }, 'setTimeout');
    window.setTimeout = courte;
    const fin = () => {
      clearInterval(s.minuterie);
      if (window.setTimeout === courte) window.setTimeout = pause;
      if (suivi === s) { suivi = null; renduH = now(); }
      tell('mur-fin');
    };
    const sauter = () => pause.call(window, () => {
      if (s.bouton || s.sans >= 2 || suivi !== s || document.hidden || !document.hasFocus()) return; // deux refus de suite : rythme du site
      s.saute = true;
      avancer(1500); // pas plus : son serveur n'accepte une pub bloquée qu'après toutes ses vérifications
    }, 0);
    // Un clic part vers le site : le sien, ou un clic gardé.
    const parti = (t) => {
      s.avance = false; s.pret = false; s.fini = false; s.retour = false; s.lent = false; s.vus.clear(); s.defile = 0; s.eteint = false; s.courts = 0; s.reagi = false; s.saute = false; s.clic = t; s.change = t;
      sauter();
      dire('attente');
    };
    // Vrai : le site est prêt, ce clic lui revient tel quel. Faux : il est gardé.
    const trouver = () => [...document.querySelectorAll(s.bouton ? BOUTONS : 'a[href]')].find((x) => visible(x)
      && (s.bouton ? (x.innerText || x.value || '').trim() === s.nom && murBouton(x) : adLink(x.href)));
    s.zone = lien.getBoundingClientRect();
    s.cliquer = (a) => {
      if (a) {
        s.a = a; s.zone = a.getBoundingClientRect();
        if (s.pret && !s.file) { parti(now()); return true; }
      }
      if (s.file < 10) s.file++;
      dire('garde');
      return false;
    };
    s.minuterie = setInterval(() => {
      const t = now();
      if (document.hidden || t - s.tic > 400) s.lent = true; // onglet caché ou page à la peine : tout y arrive en retard
      s.tic = t;
      if (s.pret && !s.file && (s.tour = (s.tour + 1) % 5)) return; // rien en cours : le mur est relu bien moins souvent
      if (t - s.clic > 60000) { fin(); return; } // plus de clic depuis une minute : le suivant repart de zéro
      // Le bouton disparaît un instant après chaque clic : le mur est lu quand même, sinon son message d'attente passerait inaperçu.
      if (!s.a.isConnected) s.a = trouver() || s.a;
      if (!s.a.isConnected) { if (!s.cache) s.cache = t; if (t - s.cache > 2500) fin(); return; }
      const m = lireMur();
      if (ROBOT.test(m.t) && !ROBOT.test(depart.t)) { fin(); return; }
      if (m.t !== s.texte) {
        if (s.texte.replace(/\d+/g, '#') === m.t.replace(/\d+/g, '#')) s.defile = t; // seul un nombre change : compte à rebours
        s.texte = m.t; s.change = t; s.reagi = true;
        // Phrase jamais vue depuis ce clic, bien après lui : c'est la réponse du site (celles de l'attente viennent tout de suite ;
        // un chrono qui tourne ou un bouton qui change ne comptent pas).
        for (const l of m.brut.split('\n')) {
          const p = phrase(l);
          if (p.length < 12 || s.vus.has(p)) continue;
          s.vus.add(p);
          if (t - s.clic <= (s.lent ? 3500 : s.saute ? 350 : 1200)) continue;
          // Consigne de départ réaffichée : souvent un passage entre deux demandes du site, retenue si elle reste.
          if (consignes.has(p)) s.retour = true; else s.fini = true;
        }
      }
      if (m.etape !== s.etape) { s.etape = m.etape; s.avance = true; s.sans = 0; }
      if (!visible(s.a)) {
        const b = trouver();
        if (b) s.a = b;
        else {
          const eteint = s.a.matches(':disabled,[aria-disabled="true"]'); // bouton grisé le temps d'un compte à rebours
          if (eteint) s.eteint = true;
          if (!s.cache) s.cache = t;
          if (t - s.cache > (eteint ? 60000 : 12000)) fin();
          return;
        }
      }
      const r = s.a.getBoundingClientRect(), ici = s.places.find((p) => Math.abs(p.r.top - r.top) < 2 && Math.abs(p.r.left - r.left) < 2);
      if (ici) ici.t = t; else s.places = [...s.places, { r, t }].slice(-6);
      s.cache = 0;
      if (s.eteint) { s.eteint = false; s.fini = true; } // le bouton est rendu
      if (s.pret && !s.file) return;
      if (t - s.change < 60 || t - s.clic < (s.saute ? 350 : 1200)) return; // le mur est en train de changer
      // Le site a fini de regarder si la pub s'est ouverte : l'étape a avancé, ou il a donné sa réponse.
      // Sans réaction du tout, il n'attend rien ; pendant un compte à rebours, il attend encore.
      if (!s.avance && !s.fini && !(s.retour && t - s.change > 2500) && (t - s.defile < 1700 || t - s.clic < (s.reagi ? 13000 : 2500))) return; // il a réagi au clic : il vérifie encore
      s.pret = true;
      if (!s.avance && ++s.sans === 3) tell('avis-mur:' + (s.url || location.origin + '/#astra-sans')); // trois clics traités sans avancer
      if (!s.file) { dire(s.avance ? 'compte' : 'refuse'); return; }
      s.file--;
      parti(t);
      autoClic = true;
      try { clicNatif.call(s.a); } catch (_) { /* rien */ }
      autoClic = false;
    }, 40);
    suivi = s;
    sauter();
    dire('attente');
  };
  // Le bouton du mur se déplace et disparaît un instant à chaque clic : un clic là où il a été cliqué, ou là où il était juste
  // avant, dans le mur et sur rien d'autre, est pour lui.
  const surMur = (e) => {
    const s = suivi, n = e.target, dans = (r) => e.clientX >= r.left && e.clientX <= r.right && e.clientY >= r.top && e.clientY <= r.bottom;
    return !!s && e.type === 'click' && e.button === 0 && (dans(s.zone) || s.places.some((p) => now() - p.t < 1500 && dans(p.r)))
      && n instanceof Element && !n.closest('a,button,input,select,textarea,label,summary,video,iframe,[role="button"],[onclick]')
      && s.a.isConnected && (n.contains(s.a) || boiteMur(s.a).contains(n)); // le bouton a pu bouger pendant l'appui
  };
  const adClick = (e) => {
    const chemin = e.composedPath ? e.composedPath() : [e.target];
    let a = chemin.find((n) => n instanceof HTMLAnchorElement);
    if (!e.isTrusted) { if (autoClic && a) e.preventDefault(); return; }
    if (!a && surMur(e)) { e.preventDefault(); e.stopImmediatePropagation(); suivi.cliquer(null); return; }
    const bouton = !a || (!adLink(a.href) && !murVu(a));
    if (bouton) {
      a = e.button === 0 ? chemin.find((n) => n instanceof Element && n.matches(BOUTONS)) : null;
      if (!a || !murBouton(a)) return;
      if (mur) { if (act && !act.cover) { act.wallTout = true; tell('mur'); } return; }
    }
    // Mode « mur de pubs » : le lien cliqué ouvre sa pub (annoncé au service de fond, qui garde l'onglet), sauf s'il
    // est posé en calque invisible sur la page.
    if (mur && act && !act.cover) { act.wall = bare(a.href); tell('mur'); return; }
    if (a instanceof HTMLAnchorElement) e.preventDefault(); // le site garde son clic (il saura que rien ne s'est ouvert), l'onglet ne s'ouvre pas
    if (act) act.ad = true;
    tell('popup');
    if (e.type !== 'click') return;
    if (!suivi) suivreMur(a, bouton);
    else if (!suivi.cliquer(a)) e.stopImmediatePropagation();
  };
  window.addEventListener('click', adClick, { capture: true, signal: ecoute.signal });
  window.addEventListener('auxclick', adClick, { capture: true, signal: ecoute.signal });
  // Vise une autre fenêtre : cible du lien ou du formulaire, sinon celle de la page (<base target>).
  function newWindow(a) {
    const b = document.querySelector('base[target]');
    const t = (a.target || (b && b.target) || '').toLowerCase();
    return !!t && t !== '_self' && t !== '_top' && t !== '_parent';
  }
  const adGesture = () => autoClic || (!!act && !!act.ad && now() - act.t < 5000);
  // Le site ouvre lui-même, par script, le lien de pub que l'utilisateur vient de cliquer (mode « mur de pubs »).
  const wallOk = (u) => mur && !!act && (!!act.wall || !!act.wallTout) && !act.cover && act.opens < 1 && now() - act.t < 5000 && (act.wallTout || act.wall === bare(u));

  // ───────── Décision : ouverture autorisée ? ─────────
  let lastTry = -1e9;
  let quiet = false; // refus déjà compté (clic sur un lien de pub du site)
  let doute = ''; // adresse retenue sans certitude : proposée à l'utilisateur
  const refused = () => {
    if (!quiet) tell('popup');
    if (doute) tell('avis:' + doute);
    quiet = false;
    doute = '';
  };
  // Connexion, paiement, partage : ouverts par script même quand tout est en règle.
  const UTILE = /(^|[/._-])(oauth2?|openid|sso|saml|auth|authorize|accounts?|login|signin|sign-in|connexion|share|sharer|sharing|intent|checkout|payments?|paiement|pay|3ds?2?)([/._?-]|$)/i;
  const utile = (u) => UTILE.test(u.hostname + u.pathname);
  // Adresse typique d'une régie, quel que soit son domaine (numéro de zone ou de bannière).
  const SIGNE = /\/afu\.php\?|[?&](zone_?id|banner_?id|popunder|ad_?zone)=[\w-]|^\/4\/\d{6,9}\/?(\?|$)/i;
  const signe = (u) => SIGNE.test(u.pathname + u.search);
  // Lien de sortie du site suivi d'un jeton : renvoie ailleurs.
  const SORTIE = /^\/(go|out|away|exit|redir(ect)?|click|clk|visit|ads?|adv|pub|aff|r|l|links?|jump|leave)\/[A-Za-z0-9_-]{20,}/i;
  // Bouton de lecture, de fermeture ou posé sur une vidéo : il n'a jamais besoin d'un autre site.
  const LECT = /^(▶|►|⏵|play|pause|lecture|lire|(lancer|démarrer) la (lecture|vidéo)|play video|close|fermer|skip|passer|ignorer|×|✕|✖|x)$/i;
  const LECT_CLASSE = /(^|[\s_-])(vjs|jw|plyr|big-play|play-?(btn|button|icon)|(btn|button)-?(play|close)|close-?(btn|button|icon))/i;
  const lecteur = () => {
    const h = act.hit;
    if (h && ([h.innerText, h.getAttribute('aria-label'), h.title].some((t) => t && LECT.test(t.trim())) || LECT_CLASSE.test(h.getAttribute('class') || ''))) return true;
    if (!act.x && !act.y) return false;
    for (const v of document.querySelectorAll('video,iframe')) {
      const r = v.getBoundingClientRect();
      if (r.width >= 200 && r.height >= 100 && act.x > r.left && act.x < r.right && act.y > r.top && act.y < r.bottom
        && (v.tagName === 'VIDEO' || v.allowFullscreen || /fullscreen/.test(v.allow))) return true;
    }
    return false;
  };
  // Script d'un autre site, sauf si ce domaine sert aussi la mise en page du site (c'est alors le site lui-même).
  const etranger = () => {
    const s = siteOf(culprit());
    if (!s) return false;
    for (const e of document.querySelectorAll('link[rel~="stylesheet"][href]:not([data-astra-by]),script[type="module"][src]:not([data-astra-by])')) if (webSite(e.href || e.src) === s) return false;
    return true;
  };
  // Adresse sans l'ancre (#…).
  const bare = (u) => { const x = urlOf(u); return x && /^https?:$/.test(x.protocol) ? x.origin + x.pathname + x.search : ''; };
  // « Tab-under » : la page s'ouvre elle-même dans un nouvel onglet, demandé par un script d'un autre site ou par un
  // écouteur posé sur toute la page, pour que la régie remplace l'onglet d'origine par sa pub. Un lien cliqué qui mène
  // à cette même page, ou un bouton du site qui le fait lui-même, reste libre.
  const selfCopy = (target) => {
    const t = bare(target);
    if (!t || t !== bare(location.href)) return false;
    const link = act.hit && act.hit.closest('a[href]');
    if (link && bare(link.href) === t) return false;
    return inGlobal > 0 || !!culprit();
  };
  // Refus : le script fautif est appris (« fort » quand le geste ne laisse aucun doute : clic dans le vide,
  // sur un calque, ou lien détourné).
  const allowed = (target, anchor) => {
    lastTry = now();
    doute = '';
    if (wallOk(target)) { act.opens++; tell('mur'); return true; } // pub du mur demandée par le clic : ouverte
    if (adGesture()) { if (suivi && /^https?:/.test(target || '')) suivi.url = target; quiet = true; return false; } // clic sur un lien de pub du site : rien ne s'ouvre
    if (adLink(target)) return false;
    const dest = webSite(target || 'about:blank');
    const fresh = act && (navigator.userActivation ? navigator.userActivation.isActive : now() - act.t < 5000);
    if (!fresh) { learn(false); return false; } // aucun clic récent
    if (act.opens >= 1) { learn(false); return false; } // un clic, une fenêtre
    let ok, sur = false; // sur : piège certain, sans avis
    const u = urlOf(target || 'about:blank') || location;
    if (anchor && act.hit && (act.hit === anchor || act.hit.contains(anchor))) ok = true; // le lien cliqué lui-même
    else if (signe(u) && !(act.hit && act.hit.closest('a[href]') && bare(act.hit.closest('a[href]').href) === bare(target))) { learn(false); sur = true; ok = false; }
    else if (!thirdParty && selfCopy(target)) { learn(true); sur = true; ok = false; } // la page qui s'ouvre elle-même : tab-under
    else if (dest && dest === mySite && !thirdParty) {
      const l = act.hit && act.hit.closest('a[href]');
      ok = permis || !SORTIE.test(u.pathname) || (!!l && bare(l.href) === bare(target));
    }
    else if (act.cover || !act.hit) { learn(true); sur = !!act.cover; ok = false; } // clic sur un calque ou dans le vide
    else {
      const link = act.hit.closest('a[href]');
      // « href="#" » : un bouton écrit comme un lien.
      const linkSite = link && bare(link.href) !== bare(location.href) ? webSite(link.href) : '';
      if (linkSite) { ok = linkSite === dest; if (!ok) { learn(true); sur = true; } } // un lien qui mène ailleurs que ce qui s'ouvre : détournement
      else if (thirdParty) { learn(false); ok = false; } // bouton dans un cadre de pub
      // Bouton : ce qui trahit un pop-up, c'est la façon d'ouvrir. Écouteur posé sur toute la page (signature des
      // pop-unders), script d'un autre site, ouverture différée après le clic, bouton de lecture ou de fermeture, ou
      // site déjà pris à piéger les clics. Une fenêtre vide compte comme un autre site : elle est redirigée ensuite.
      else if (permis || (dest && trusted(dest))) ok = true;
      else {
        const global = inGlobal > 0, film = lecteur();
        if (dest && !film && utile(u)) ok = true;
        else if (global || film) { learn(false); sur = global && !!culprit(); ok = false; }
        else ok = !(etranger() || !enGeste || (strict && dest));
      }
    }
    if (ok) act.opens++;
    else if (sur) tell('piege');
    else if (dest && !thirdParty) doute = u.href;
    return ok;
  };

  // ───────── window.open ─────────
  const realOpen = window.open;
  const realFocus = window.focus;
  let under = null; // fenêtre ouverte à surveiller (pop-under)
  const killUnder = () => {
    if (!under || now() - under.t > 1500) { under = null; return; }
    try { under.w.close(); } catch (_) { /* rien */ }
    under = null;
    tell('popup');
  };
  const guardedOpen = native(function open(url) {
    if (!allowed(url)) { refused(); return null; }
    const w = realOpen.apply(window, arguments);
    if (w && webSite(url) !== mySite) {
      under = { w, t: now() };
      try { w.blur = native(function blur() { killUnder(); }, 'blur'); } catch (_) { /* fenêtre d'un autre site */ }
    }
    return w;
  }, 'open');
  window.open = guardedOpen;
  window.focus = native(function focus() {
    if (under && this === window) killUnder();
    return realFocus.apply(this, arguments);
  }, 'focus');

  // Fenêtre d'un cadre vide fraîchement créé : son window.open passe aussi par le contrôle.
  try {
    const cw = Object.getOwnPropertyDescriptor(HTMLIFrameElement.prototype, 'contentWindow');
    Object.defineProperty(HTMLIFrameElement.prototype, 'contentWindow', {
      configurable: true, enumerable: cw.enumerable,
      get: native(function contentWindow() {
        const w = cw.get.call(this);
        try { if (w && w.open !== guardedOpen) w.open = guardedOpen; } catch (_) { /* autre site */ }
        return w;
      }, 'get contentWindow'),
    });
  } catch (_) { /* rien */ }

  // ───────── Liens cliqués par un script ─────────
  const anchorOk = (a, ailleurs) => {
    if (!a.href || a.hasAttribute('download')) return true;
    if (adLink(a.href)) {
      if (wallOk(a.href)) { act.opens++; tell('mur'); return true; }
      if (adGesture()) quiet = true;
      return false;
    }
    const nouvelle = ailleurs || newWindow(a);
    if (!nouvelle && webSite(a.href) === mySite) return true;
    if (!nouvelle && !thirdParty) return true; // même onglet : géré par la garde de navigation
    return allowed(a.href, a);
  };
  const lienDe = (n) => { const a = n.closest('a[href],area[href]'); return a instanceof HTMLElement ? a : null; };
  // Bouton d'envoi cliqué par script : son formulaire.
  const formDe = (n) => { const b = n.closest('button,input'); return b && b.form && /^(submit|image)$/.test(b.type) ? b.form : null; };
  const attr = (o, nom) => { try { return Object.getOwnPropertyDescriptor(HTMLFormElement.prototype, nom).get.call(o); } catch (_) { return ''; } };
  function formOk(f, bouton) {
    const cible = (bouton && bouton.getAttribute && bouton.getAttribute('formtarget')) || attr(f, 'target');
    if (!newWindow({ target: cible })) return true;
    if (act && act.hit && act.hit.form === f && now() - act.t < 5000 && !act.cover) return true; // le formulaire que l'on envoie soi-même
    return allowed((bouton && bouton.getAttribute && bouton.getAttribute('formaction')) || attr(f, 'action'));
  }
  const realClick = HTMLElement.prototype.click;
  HTMLElement.prototype.click = native(function click() {
    const a = lienDe(this), f = !a && formDe(this);
    if ((a && !anchorOk(a)) || (f && !formOk(f, this))) { refused(); return; }
    return realClick.apply(this, arguments);
  }, 'click');
  const realDispatch = EventTarget.prototype.dispatchEvent;
  EventTarget.prototype.dispatchEvent = native(function dispatchEvent(ev) {
    if (ev && ev.type === 'click' && !ev.isTrusted && this instanceof Element) {
      const a = ev.bubbles || this.matches('a,area') ? lienDe(this) : null, f = !a && formDe(this);
      // Clic fabriqué avec Ctrl, Maj ou la molette : ne sert qu'à ouvrir un onglet derrière la page.
      const force = !!a && (ev.ctrlKey || ev.metaKey || ev.shiftKey || ev.button === 1) && !permis;
      if (force && webSite(a.href) !== mySite) { lastTry = now(); if (act && !thirdParty) doute = a.href; refused(); return false; }
      if ((a && !anchorOk(a, force)) || (f && !formOk(f, this))) { refused(); return false; }
    }
    return realDispatch.apply(this, arguments);
  }, 'dispatchEvent');

  // ───────── Formulaires envoyés dans une nouvelle fenêtre, et document.open(adresse, nom, options) ─────────
  for (const nom of ['submit', 'requestSubmit']) {
    const real = HTMLFormElement.prototype[nom];
    if (typeof real !== 'function') continue;
    HTMLFormElement.prototype[nom] = native(function () {
      if (!formOk(this, arguments[0])) { refused(); return undefined; }
      return real.apply(this, arguments);
    }, nom);
  }
  const realDocOpen = Document.prototype.open;
  Document.prototype.open = native(function open() {
    return arguments.length > 2 ? guardedOpen.apply(window, arguments) : realDocOpen.apply(this, arguments);
  }, 'open');

  // ───────── Redirection de l'onglet juste après un pop-up ─────────
  if (window.top === window && window.navigation) {
    navigation.addEventListener('navigate', (e) => {
      // Lien de pub du site ouvert dans l'onglet même : la page reste où elle est.
      if (e.cancelable && e.navigationType !== 'traverse' && adLink(e.destination.url)) { e.preventDefault(); if (!adGesture()) tell('popup'); return; }
      if (e.userInitiated || !e.cancelable || e.navigationType === 'traverse' || e.navigationType === 'reload') return;
      const dest = webSite(e.destination.url);
      if (!dest || dest === mySite) return;
      const link = act && act.hit && act.hit.closest('a[href]');
      if (link && webSite(link.href) === dest) return;
      // Juste après une tentative de pop-up ; ou au clic, par un calque ou un écouteur posé sur toute la page.
      const suite = now() - lastTry <= 2500, u = urlOf(e.destination.url);
      const vol = !!act && now() - act.t < 1500 && (!!act.cover || inGlobal > 0 || signe(u));
      if (!suite && (!vol || permis || trusted(dest) || (utile(u) && !act.cover))) return;
      e.preventDefault();
      learn(false);
      // Une fenêtre vient de s'ouvrir et l'onglet veut partir ailleurs : c'est la même manœuvre, elle est refermée aussi.
      if (under && now() - under.t < 1500) { killUnder(); tell('piege'); }
      tell('popup');
      if (vol && !act.cover && !signe(u)) tell('avis:' + u.href); else tell('piege');
    }, { signal: ecoute.signal });
  }

  // ───────── Notifications : demande refusée si elle ne suit pas un clic ─────────
  const noGesture = () => navigator.userActivation && !navigator.userActivation.isActive;
  try {
    const N = window.Notification;
    if (N && N.requestPermission) {
      const real = N.requestPermission;
      N.requestPermission = native(function requestPermission(cb) {
        if (N.permission === 'default' && noGesture()) {
          tell('popup');
          if (typeof cb === 'function') setTimeout(() => cb('denied'));
          return Promise.resolve('denied');
        }
        return real.apply(N, arguments);
      }, 'requestPermission');
    }
    if (window.PushManager && PushManager.prototype.subscribe) {
      const real = PushManager.prototype.subscribe;
      PushManager.prototype.subscribe = native(function subscribe() {
        if (N && N.permission === 'default' && noGesture()) {
          tell('popup');
          return Promise.reject(new DOMException('Permission denied', 'NotAllowedError'));
        }
        return real.apply(this, arguments);
      }, 'subscribe');
    }
  } catch (_) { /* rien */ }

  // ───────── Rafales de boîtes d'alerte (« votre PC est infecté ») ─────────
  const shown = [];
  const burst = () => {
    const t = now();
    while (shown.length && t - shown[0] > 10000) shown.shift();
    shown.push(t);
    return shown.length > 3;
  };
  for (const [name, blocked] of [['alert', undefined], ['confirm', false], ['prompt', null]]) {
    const real = window[name];
    if (typeof real !== 'function') continue;
    window[name] = native(function () {
      if (burst()) { tell('popup'); return blocked; }
      try { if (!document.dispatchEvent(new CustomEvent('astrablocker-boite', { cancelable: true, detail: String(arguments[0] ?? '') }))) return blocked; } catch (_) { /* boîte normale */ } // fausse alerte (alertes.js)
      return real.apply(window, arguments);
    }, name);
  }
})();
