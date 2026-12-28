// AstraBlocker — relais (monde isolé de l'extension, chaque cadre).
// - Transmet au service de fond ce que les scripts de la page ont bloqué (compteurs).
// - Replie les cadres et images de pub bloqués par les règles réseau.
// - Donne à l'anti pop-up de la page les liens de pub du site lui-même connus pour ce site (« murs de pubs ») et le mode
//   « mur de pubs » du site ; annonce au service de fond le clic de l'utilisateur sur un tel lien dans ce mode.
// - Page principale : retire les fenêtres « désactivez votre bloqueur » et les fenêtres d'inscription à une lettre
//   d'information qui s'ouvrent d'elles-mêmes, puis rend le défilement de la page. Rien n'est envoyé nulle part.
(() => {
  'use strict';
  if (window.__astraRelais) return;
  window.__astraRelais = true;

  // Clé donnée par l'anti pop-up (garde.js) avant le premier script de la page : prouve que les réglages viennent d'ici.
  let cle = '';
  document.addEventListener('astrablocker-cle', (e) => {
    if (cle) return;
    cle = String(e.detail);
    document.dispatchEvent(new CustomEvent('astrablocker-cle-ok'));
  });
  document.dispatchEvent(new CustomEvent('astrablocker-cle?'));

  // ───────── Compteurs ─────────
  let pending = { pub: 0, masque: 0, popup: 0 };
  let timer = 0;
  const flush = () => {
    timer = 0;
    const p = pending;
    pending = { pub: 0, masque: 0, popup: 0 };
    try { chrome.runtime.sendMessage({ compte: p }).catch(() => {}); } catch (_) { /* extension rechargée */ }
  };
  // Script ou régie repérés en flagrant délit : transmis une fois au service de fond, qui apprend.
  // Jamais un domaine qui sert aussi la mise en page du site (feuilles de style d'origine, polices) : c'est le site
  // lui-même sous un autre nom, le bloquer le casserait.
  // Fichiers du site : jugés par propriétaire du nom (a.cloudfront.net et b.cloudfront.net servent souvent la même page).
  // <suffixes Propriétaire>
  // Fabriqué par tools/AstraBlockerYouTube/suffixes.cjs, ne pas modifier à la main. Liste officielle du 2026-12-23 (https://publicsuffix.org/list/, MPL 2.0).
  const siteOf = (() => {
    const S = ' ac:com,edu,gov,mil,net,org, ae:ac,co,gov,mil,net,org,sch, aero:media,press, af:com,edu,gov,net,org, ag:co,com,net,nom,org, ai:com,net,off,org, al:com,edu,gov,mil,net,org, am:co,com,commune,net,org, ao:co,ed,edu,gov,gv,it,og,org,pb, ar:bet,com,coop,edu,gob,gov,int,mil,musica,mutual,net,org,seg,senasa,tur, as:gov, at:ac,co,gv,or, au:act,asn,com,conf,edu,gov,id,net,nsw,nt,org,oz,qld,sa,tas,vic,wa, aw:com, az:biz,co,com,edu,gov,info,int,mil,name,net,org,pp,pro, ba:com,edu,gov,mil,net,org, bb:biz,co,com,edu,gov,info,net,org,store,tv, bd:ac,ai,co,com,edu,gov,id,info,it,mil,net,org,sch,tv, be:ac, bf:gov, bg:b,i, bh:com,edu,gov,net,org, bi:co,com,edu,or,org, bj:africa,agro,architectes,assur,avocats,co,com,eco,econo,edu,info,loisirs,money,net,org,ote,restaurant,resto,tourism,univ, bm:com,edu,gov,net,org, bn:com,edu,gov,net,org, bo:agro,com,edu,gob,ia,info,int,mil,net,org,tv,web, br:art,b,com,coop,edu,eng,fm,gov,ia,ind,inf,med,mil,net,org,pro,rec,tur,tv, bs:com,edu,gov,net,org, bt:com,edu,gov,net,org, bw:ac,agric,co,gov,me,net,org,shop, by:com,gov,mil,of, bz:co,com,edu,gov,net,org, ca:ab,bc,gc,mb,nb,nf,nl,ns,nt,nu,on,pe,qc,sk,yk, cd:gov, ci:ac,asso,co,com,ed,edu,go,gouv,int,net,or,org,xn--aroport-bya, ck:*, cl:co,gob,gov,mil, cm:co,com,gov,net, cn:ac,com,edu,gov,mil,mo,net,org,sc,xn--55qx5d,xn--od0alg, co:com,edu,gov,mil,net,nom,org, cr:ac,co,ed,fi,go,or,sa, cu:com,edu,gob,inf,nat,net,org, cv:com,edu,id,int,net,nome,org,publ, cw:com,edu,net,org, cx:gov, cy:ac,biz,com,ekloges,gov,ltd,mil,net,org,press,pro,tm, cz:gov, dm:co,com,edu,gov,net,org, do:art,com,edu,gob,gov,mil,net,org,sld,web, dz:art,asso,com,edu,gov,net,org,pol,soc,tm, ec:art,com,edu,eng,fin,gob,gov,info,k12,med,mil,net,org,pro,tur, ee:aip,com,edu,fie,gov,lib,med,org,pri,riik, eg:ac,com,edu,eun,gov,info,me,mil,name,net,org,sci,sport,tv, er:*, es:com,edu,gob,nom,org, et:biz,com,edu,gov,info,name,net,org, fi:aland, fj:ac,biz,com,edu,gov,id,info,mil,name,net,org,pro, fk:*, fm:com,edu,net,org, fr:asso,avoues,cci,com,gouv,greta,huissier-justice,nom,prd,tm, gd:edu,gov, ge:com,cyb,edu,gov,llc,net,online,org,pvt,school,tnx, gg:co,net,org, gh:biz,com,edu,gov,mil,net,org, gi:com,edu,gov,ltd,mod,org, gl:co,com,edu,net,org, gn:ac,com,edu,gov,net,org, gp:asso,com,edu,mobi,net,org, gr:com,edu,gov,net,org, gt:com,edu,gob,ind,mil,net,org, gu:com,edu,gov,guam,info,net,org,web, gy:co,com,edu,gov,net,org, hk:com,edu,gov,idv,net,org,xn--55qx5d,xn--ciqpn,xn--gmq050i,xn--gmqw5a,xn--io0a7i,xn--lcvr32d,xn--mk0axi,xn--mxtq1m,xn--od0alg,xn--od0aq3b,xn--tn0ag,xn--uc0atv,xn--uc0ay4a,xn--wcvs22d,xn--zf0avx, hn:com,edu,gob,mil,net,org, hr:com,from,iz,name, ht:adult,art,asso,com,coop,edu,firm,gouv,info,med,net,org,perso,pol,pro,rel,shop, hu:co,hotel,info,media,org,priv,shop,tm, id:ac,ai,biz,co,desa,go,kop,mil,my,net,or,ponpes,sch,web,xn--9tfky, ie:gov, il:ac,co,gov,idf,k12,muni,net,org, im:ac,co,com,net,org,tt,tv, in:ac,ai,biz,ca,cn,co,com,coop,edu,fin,firm,gen,gov,ind,info,int,io,me,mil,net,nic,org,pro,school,tv, io:co,com,edu,gov,mil,net,nom,org, iq:com,edu,gov,mil,net,org, ir:ac,co,gov,id,net,org,sch,xn--mgba3a4f16a,xn--mgba3a4fra, it:al,ca,cn,co,edu,fm,go,gov,me,mi,mo,ms,or,pe,pr,re,sa,tv,va, je:co,net,org, jm:*, jo:agri,ai,com,edu,eng,fm,gov,mil,net,org,per,phd,sch,tv, jp:ac,co,ed,go,ne,or, ke:ac,co,go,info,me,mobi,ne,or,sc, kg:com,edu,gov,mil,net,org, kh:com,edu,gov,net,org, ki:biz,com,edu,gov,info,net,org, km:ass,asso,com,coop,edu,gouv,gov,medecin,mil,nom,notaires,org,pharmaciens,prd,presse,tm,veterinaire, kn:edu,gov,net,org, kp:com,edu,gov,org,rep,tra, kr:ac,ai,co,go,io,it,me,mil,ms,ne,or,pe,re,sc, kw:com,edu,emb,gov,ind,net,org, ky:com,edu,net,org, kz:com,edu,gov,mil,net,org, la:com,edu,gov,info,int,net,org,per, lb:com,edu,gov,net,org, lc:co,com,edu,gov,net,org, lk:ac,assn,com,edu,gov,grp,hotel,int,ltd,net,ngo,org,sch,soc,web, lr:com,edu,gov,net,org, ls:ac,biz,co,edu,gov,info,net,org,sc, lt:gov, lv:asn,com,conf,edu,gov,id,mil,net,org, ly:com,edu,gov,id,med,net,org,plc,sch, ma:ac,co,gov,net,org,press, mc:asso,tm, me:ac,co,edu,gov,its,net,org,priv, mg:co,com,edu,gov,mil,nom,org,prd, mk:com,edu,gov,inf,name,net,org, ml:ac,art,asso,com,edu,gouv,gov,info,inst,net,org,pr,presse, mm:*, mn:edu,gov,org, mo:com,edu,gov,net,org, mr:gov, ms:com,edu,gov,net,org, mt:com,edu,net,org, mu:ac,co,com,gov,net,or,org, mv:aero,biz,com,coop,edu,gov,info,int,mil,museum,name,net,org,pro, mw:ac,biz,co,com,coop,edu,gov,int,net,org, mx:com,edu,gob,net,org, my:biz,com,edu,gov,mil,name,net,org, mz:ac,adv,co,edu,gov,mil,net,org, na:alt,co,com,gov,net,org, nc:asso,nom, nf:arts,com,firm,info,net,other,per,rec,store,web, ng:com,edu,gov,i,mil,mobi,name,net,org,sch, ni:ac,biz,co,com,edu,gob,in,info,int,mil,net,nom,org,web, no:al,fm,mil,museum,nt,priv,re,tm,va, np:*, nr:biz,com,edu,gov,info,net,org, nz:ac,co,cri,geek,gen,govt,health,iwi,kiwi,maori,mil,net,org,parliament,school,xn--mori-qsa, om:co,com,edu,gov,med,museum,net,org,pro, pa:abo,ac,com,edu,gob,ing,med,net,nom,org,sld, pe:com,edu,gob,mil,net,nom,org, pf:com,edu,org, pg:*, ph:com,edu,gov,i,mil,net,ngo,org, pk:ac,biz,com,edu,fam,gkp,gob,gog,gok,gop,gos,gov,net,org,web, pl:agro,biz,com,edu,gov,info,media,mil,net,nom,org,priv,shop,tm,tourism, pn:co,edu,gov,net,org, pr:ac,biz,com,edu,est,gov,info,isla,name,net,org,pro,prof, pro:eng,med, ps:com,edu,gov,net,org,plo,sec, pt:com,edu,gov,int,net,nome,org,publ, pw:gov, py:com,coop,edu,gov,mil,net,org, qa:com,edu,gov,mil,name,net,org,sch, re:asso,com, ro:arts,com,firm,info,nom,nt,org,rec,store,tm,www, rs:ac,co,edu,gov,in,org, rw:ac,co,coop,gov,mil,net,org, sa:com,edu,gov,med,net,org,pub,sch, sb:com,edu,gov,net,org, sc:com,edu,gov,net,org, sd:com,edu,gov,info,med,net,org,tv, se:ac,b,i,org,press,tm, sg:com,edu,gov,net,org, sh:com,gov,mil,net,org, sk:org, sl:com,edu,gov,net,org, sn:art,com,edu,gouv,org,univ, so:com,edu,gov,me,net,org, ss:biz,co,com,edu,gov,me,net,org,sch, st:co,com,consulado,edu,embaixada,mil,net,org,principe,saotome,store, sv:com,edu,gob,org,red, sx:gov, sy:com,edu,gov,mil,net,org, sz:ac,co,org, th:ac,co,go,in,mi,net,or, tj:biz,co,com,edu,go,gov,int,mil,name,net,nic,org,test,web, tl:gov, tm:co,com,edu,gov,mil,net,nom,org, tn:com,ens,fin,gov,ind,info,intl,mincom,nat,net,org,perso,tourism, to:com,edu,gov,mil,net,org, tr:av,bbs,bel,biz,com,dr,edu,gen,gov,info,k12,kep,mil,name,nc,net,org,pol,tel,tsk,tv,web, tt:biz,co,com,edu,gov,info,mil,name,net,org,pro, tw:club,com,ebiz,edu,game,gov,idv,mil,net,org, tz:ac,co,go,hotel,info,me,mil,mobi,ne,or,sc,tv, ua:cn,com,edu,gov,in,net,org, ug:ac,co,com,edu,go,gov,mil,ne,or,org,sc,us, uk:ac,co,gov,ltd,me,net,nhs,org,plc,police, us:al,ca,co,ia,id,in,me,mi,mo,ms,ne,or,pr,sc,va, uy:com,edu,gub,mil,net,org, uz:co,com,net,org, vc:com,edu,gov,mil,net,org, ve:arts,bib,co,com,e12,edu,emprende,firm,gob,gov,ia,info,int,mil,net,nom,org,rar,rec,store,tec,web, vg:edu, vi:co,com,k12,net,org, vn:ac,ai,biz,com,edu,gov,id,info,int,io,name,net,org,pro, vu:com,edu,net,org, ws:com,edu,gov,net,org, xn--j6w193g:xn--55qx5d,xn--od0alg, ye:com,edu,gov,mil,net,org, za:ac,agric,alt,co,edu,gov,grondar,law,mil,net,ngo,nic,nis,nom,org,school,tm,web, zm:ac,biz,co,com,edu,gov,info,mil,net,org,sch, zw:ac,co,gov,mil,org, ';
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
  // Preuves relevées dès le début du chargement et gardées : un site qui remplace ensuite ses feuilles de style par
  // script (React…) ou qui vide la liste des ressources chargées reste reconnu. Les cadres secondaires ne voient pas
  // la page principale : le service de fond lui pose la question (« partenaire »).
  const top = window.top === window;
  const mine = siteOf(location.hostname);
  const partners = { sites: new Set(), hosts: new Set() };
  const ORIGIN = 'link[rel~="stylesheet"][href]:not([data-astra-by]),link[rel="modulepreload"][href]:not([data-astra-by]),script[type="module"][src]:not([data-astra-by])';
  const note = (u) => {
    let h = '';
    try { const x = new URL(u, location.href); if (/^https?:$/.test(x.protocol)) h = x.hostname.toLowerCase(); } catch (_) { return; }
    if (!h || siteOf(h) === mine) return;
    partners.hosts.add(h);
    partners.sites.add(siteOf(h));
  };
  const collect = () => {
    for (const e of document.querySelectorAll(ORIGIN)) note(e.href || e.src);
    for (const e of performance.getEntriesByType('resource')) if (e.initiatorType === 'css' && /\.(woff2?|ttf|otf|eot)(\?|#|$)/i.test(e.name)) note(e.name);
  };
  const partner = (host) => {
    if (!top) return false;
    const s = siteOf(host);
    if (s === mine) return true;
    if (!partners.sites.has(s)) collect();
    return partners.sites.has(s);
  };
  if (top) {
    // Balises écrites dans la page elle-même (jamais marquées : seules les insertions par script le sont).
    const listes = [document.getElementsByTagName('link'), document.getElementsByTagName('script')], relevees = new WeakSet(), nombres = [0, 0];
    const mo = new MutationObserver(() => {
      listes.forEach((l, k) => {
        if (l.length === nombres[k]) return; // rien de nouveau dans cette liste (tout est relu à la fin du chargement)
        nombres[k] = l.length;
        for (let i = 0; i < l.length; i++) {
          const n = l[i];
          if (relevees.has(n)) continue;
          relevees.add(n);
          if (n.matches(ORIGIN)) note(n.href || n.src);
        }
      });
    });
    mo.observe(document, { childList: true, subtree: true });
    const ready = () => {
      mo.disconnect();
      collect();
      // Un domaine du site appris par erreur (avant cette protection) est oublié : le service de fond recharge alors
      // la page une fois, ses scripts n'étant plus bloqués.
      setTimeout(() => {
        collect();
        if (!partners.sites.size) return;
        const msg = { partenaires: { sites: [...partners.sites].slice(0, 40), hosts: [...partners.hosts].slice(0, 80) } };
        try { chrome.runtime.sendMessage(msg).catch(() => {}); } catch (_) { /* extension rechargée */ }
      }, 2000);
    };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', ready, { once: true }); else ready();
    window.__astraPartenaire = partner; // pour le détecteur de pubs (même monde isolé)
    // Liens de pub du site lui-même (« murs de pubs ») connus pour ce site : donnés à l'anti pop-up de la page.
    try {
      chrome.runtime.sendMessage({ redirs: 1 }).then((wall) => {
        if (!wall || !Array.isArray(wall.p) || !(wall.p.length || wall.mur || wall.libre || wall.strict)) return;
        giveRedirs(wall);
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', () => giveRedirs(wall), { once: true });
      }, () => {});
    } catch (_) { /* extension rechargée */ }
  }
  function giveRedirs(wall) {
    const detail = JSON.stringify({ cle, p: wall.p.slice(0, 8), mur: wall.mur === true, libre: wall.libre === true, strict: wall.strict === true });
    try { document.dispatchEvent(new CustomEvent('astrablocker-redirs', { detail })); } catch (_) { /* rien */ }
  }
  // ───────── Avis « pop-up bloqué » ─────────
  // Petit message en bas de la page, hors de portée de ses scripts (racine fermée, clic arrêté avant eux).
  let avis = 0, pieges = 0, boite = null;
  const vus = new Set();
  function montrerAvis(url, mur) {
    if (boite) boite.fin();
    montrerSuite('');
    let site = '';
    try { site = new URL(url).hostname.replace(/^www\./, ''); } catch (_) { return; }
    const hote = document.createElement('div');
    hote.setAttribute('data-astra-avis', '');
    hote.style.cssText = 'all:initial!important;position:fixed!important;right:16px!important;bottom:16px!important;z-index:2147483647!important';
    const r = hote.attachShadow({ mode: 'closed' });
    const style = document.createElement('style');
    style.textContent = 'div{font:13px/1.45 "Segoe UI",system-ui,sans-serif;color:#f4f4f7;background:#1c1c24;border:1px solid #3a3a48;border-radius:10px;padding:12px 14px;max-width:320px;box-shadow:0 8px 28px rgba(0,0,0,.45)}p{margin:0 0 10px;overflow-wrap:anywhere}b{font-weight:600}button{font:inherit;color:#f4f4f7;background:#30303d;border:0;border-radius:7px;padding:6px 11px;margin:0 6px 0 0;cursor:pointer}button:hover{background:#3d3d4d}button:focus-visible{outline:2px solid #a89dff}button:first-of-type{background:#6d5df6}button:first-of-type:hover{background:#7f70ff}';
    const d = document.createElement('div');
    d.setAttribute('role', 'status');
    const p = document.createElement('p');
    const b = document.createElement('b');
    b.textContent = mur ? 'La pub de ce site est bloquée.' : 'Fenêtre bloquée : ' + site.slice(0, 60);
    p.append(b);
    if (mur) p.append(document.createTextNode(' S\'il n\'avance pas sans elle, vous pouvez l\'ouvrir, ou laisser ce site ouvrir les siennes.'));
    d.append(p);
    for (const [act, texte] of [...(url.endsWith('#astra-sans') ? [] : [['ouvrir', mur ? 'Ouvrir la pub' : 'Ouvrir']]), mur ? ['mur', 'Laisser ce site ouvrir ses pubs'] : ['toujours', 'Toujours autoriser ici'], ['fermer', 'Fermer']]) {
      const x = document.createElement('button');
      x.type = 'button'; x.dataset.act = act; x.textContent = texte;
      d.append(x);
    }
    r.append(style, d);
    const fin = () => { clearTimeout(t); hote.remove(); for (const k of TYPES) window.removeEventListener(k, geste, true); boite = null; };
    const TYPES = ['pointerdown', 'mousedown', 'pointerup', 'mouseup', 'touchstart', 'touchend', 'click', 'auxclick'];
    const geste = (e) => {
      if (e.target !== hote) return;
      e.stopImmediatePropagation();
      if (e.type !== 'click' || !e.isTrusted) return;
      const x = e.detail === 0 ? r.activeElement : r.elementFromPoint(e.clientX, e.clientY);
      const quoi = x && x.dataset && x.dataset.act;
      if (!quoi) return;
      if (quoi === 'mur') try { chrome.runtime.sendMessage({ murIci: 1 }).catch(() => {}); } catch (_) { /* extension rechargée */ }
      else if (quoi !== 'fermer') try { chrome.runtime.sendMessage({ ouvrir: url, toujours: quoi === 'toujours' }).catch(() => {}); } catch (_) { /* extension rechargée */ }
      fin();
    };
    for (const k of TYPES) window.addEventListener(k, geste, true);
    const t = setTimeout(fin, 9000);
    boite = { fin };
    (document.body || document.documentElement).append(hote);
  }
  // Mur de pubs (garde.js) : ce que devient chaque clic de l'utilisateur, tant que le mur dure.
  let suite = null, suiteFin = 0;
  function montrerSuite(texte) {
    clearTimeout(suiteFin);
    if (!texte || boite) { if (suite) suite.hote.remove(); suite = null; return; } // un avis attend une réponse : il garde la place
    if (!suite) {
      const hote = document.createElement('div');
      hote.setAttribute('data-astra-suite', '');
      hote.style.cssText = 'all:initial!important;position:fixed!important;right:16px!important;bottom:16px!important;z-index:2147483647!important;pointer-events:none!important';
      const r = hote.attachShadow({ mode: 'closed' });
      const d = document.createElement('div');
      d.setAttribute('role', 'status');
      d.style.cssText = 'font:13px/1.45 "Segoe UI",system-ui,sans-serif;color:#f4f4f7;background:#1c1c24;border:1px solid #3a3a48;border-radius:10px;padding:12px 14px;max-width:320px;box-shadow:0 8px 28px rgba(0,0,0,.4)';
      r.append(d);
      suite = { hote, d };
      (document.body || document.documentElement).append(hote);
    }
    suite.d.textContent = texte;
    suiteFin = setTimeout(() => montrerSuite(''), 20000);
  }
  const learned = new Set();
  const add = (k) => {
    const mur = /^mur-etat:(attente|garde|compte|refuse):(\d{1,2}):(\d{1,3}\/\d{1,3})?$/.exec(k);
    if (mur) {
      const ou = mur[3] ? ' : ' + mur[3] : '', n = +mur[2];
      const garde = n ? ' ' + (n > 1 ? n + ' clics gardés, ils passeront' : 'Clic gardé, il passera') + ' juste après.' : '';
      if (top) montrerSuite(mur[1] === 'compte' ? 'Pub bloquée et comptée' + ou + '. Vous pouvez recliquer.'
        : mur[1] === 'refuse' ? 'Le site n\'a pas compté ce clic. Recliquez, la pub reste bloquée.'
          : 'Pub bloquée' + ou + '. Le site vérifie votre clic…' + garde);
      return;
    }
    if (k === 'mur-fin') { if (top) montrerSuite(''); return; }

    // Clic sur la pub d'un mur, en mode « mur de pubs » : annoncé tout de suite (l'onglet s'ouvre dans l'instant).
    if (k === 'mur') { if (top) try { chrome.runtime.sendMessage({ murOuvert: 1 }).catch(() => {}); } catch (_) { /* extension rechargée */ } return; }
    const dire = (m) => { try { return chrome.runtime.sendMessage(m).catch(() => null); } catch (_) { return Promise.resolve(null); } };
    const t = /^temoin:(ok|pub)(:court)?$/.exec(k); // vidéo vue sans pub, ou pub passée (alerte de panne)
    if (t) { if (top) dire({ temoin: { ok: t[1] === 'ok', court: !!t[2] } }); return; }
    if (k === 'piege') { if (top && pieges++ < 5) dire({ piege: 1 }); return; }
    if (k.startsWith('mur-vu:')) { if (top) dire({ murVu: k.slice(7) }); return; }
    const a = /^avis(-mur)?:(https?:\/\/.+)$/.exec(k);
    if (a) {
      // Au plus deux avis par page ; le service de fond l'évite pour une régie connue ou un site déjà pris à piéger.
      if (!top || a[2].length > 4000 || avis >= 2 || (vus.has(a[2]) && !a[1])) return;
      vus.add(a[2]);
      dire({ avis: a[2], mur: !!a[1] }).then((r) => { if (r && r.montrer) { avis++; montrerAvis(a[2], !!a[1]); } });
      return;
    }
    const m = /^appris:([a-z0-9.-]+)(:fort|:page)?$/.exec(k);
    if (m) {
      if (learned.has(k)) return;
      learned.add(k);
      if (partner(m[1])) return;
      try { chrome.runtime.sendMessage({ appris: { host: m[1], fort: m[2] === ':fort', page: m[2] === ':page' } }).catch(() => {}); } catch (_) { /* extension rechargée */ }
      return;
    }
    if (k === 'notif') k = 'popup';
    if (!(k in pending)) return;
    pending[k]++;
    if (!timer) timer = setTimeout(flush, 400);
  };
  document.addEventListener('astrablocker', (e) => add(String(e.detail)));
  // État des couches YouTube (page.js), page principale seulement : affiché dans le panneau de l'extension.
  if (top) {
    if (/(^|\.)youtube(?:-nocookie)?\.com$/.test(location.hostname)) {
      const envoyer = regles => document.dispatchEvent(new CustomEvent('astra-regles-yt', {
        detail: JSON.stringify(regles || { badges: [], cles: [] })
      }));
      const iphone = voulu => document.dispatchEvent(new CustomEvent('astra-iphone-yt', { detail: voulu === false ? 'non' : 'oui' }));
      // Demande sans pub : marques trouvées par fond.js, et marque qui marche.
      const marques = m => { if (m) document.dispatchEvent(new CustomEvent('astra-marques-yt', { detail: JSON.stringify({ liste: m.liste || [], bonne: m.bonne || null }) })); };
      document.addEventListener('astra-marque-etat', (e) => {
        try { chrome.runtime.sendMessage({ marque: JSON.parse(String(e.detail)) }).catch(() => {}); } catch (_) { /* extension rechargée */ }
      });
      // Règles du fil : celles de l'utilisateur, plus celles des réparations publiées.
      const fil = () => chrome.storage.local.get(['reglesYT', 'reparations']).then(r => {
        const u = r.reglesYT || { badges: [], cles: [] }, p = r.reparations?.youtube || {};
        envoyer({ badges: [...new Set([...u.badges, ...(p.badges || [])])].slice(0, 32), cles: [...new Set([...u.cles, ...(p.cles || [])])].slice(0, 32) });
      }).catch(() => {});
      fil();
      chrome.storage.local.get(['iphoneYT', 'marquesYT']).then(r => { iphone(r.iphoneYT); marques(r.marquesYT); }).catch(() => {});
      chrome.storage.onChanged.addListener((changes, zone) => {
        if (zone !== 'local') return;
        if (changes.reglesYT || changes.reparations) fil();
        if (changes.iphoneYT) iphone(changes.iphoneYT.newValue);
        if (changes.marquesYT) marques(changes.marquesYT.newValue);
      });
    }
    document.addEventListener('astrablocker-sante', (e) => {
      try { chrome.runtime.sendMessage({ sante: JSON.parse(String(e.detail)) }).catch(() => {}); } catch (_) { /* extension rechargée */ }
    });
  }

  // ───────── Cadres et images de pub bloqués ─────────
  chrome.runtime.onMessage.addListener((m, _s, reply) => {
    if (m && typeof m.partenaire === 'string') { if (top) reply(partner(m.partenaire)); return; }
    if (m && typeof m.avis === 'string') { if (top && avis < 2 && /^https?:\/\//.test(m.avis)) { avis++; montrerAvis(m.avis, false); } return; }
    if (m && m.redirs && Array.isArray(m.redirs.p)) { if (top) giveRedirs(m.redirs); return; } // lien appris ou mode changé
    if (!m || typeof m.masquer !== 'string') return;
    const hide = () => {
      for (const el of document.querySelectorAll('iframe,frame,img,embed,object')) {
        const src = el.src || el.data || '';
        if (src === m.masquer) el.style.setProperty('display', 'none', 'important');
      }
    };
    hide();
    setTimeout(hide, 300);
  });

  // YouTube a son propre traitement (page.js) ; ailleurs, seule la page principale est surveillée.
  if (window.top !== window || /(^|\.)youtube\.com$/.test(location.hostname)) return;

  // ───────── Fenêtres qui couvrent la page ─────────
  // Message anti-bloqueur : il parle d'un bloqueur de pub ET demande quelque chose. Un seul de ces mots ne suffit pas
  // (recherche, forum ou article qui parle d'un bloqueur).
  const ANTI = /\bad\s?-?block|bloqueurs?\s+(de\s+|d')?(contenus?\s+)?(pub|annonce)|bloqueurs? publicitaires?|\banti-?pub|disable\s+(your\s+)?ad\b|\b(votre|ton|vos|tes)\s+bloqueurs?\b(?!\s+(de|des|d')\s*(pop|fen|appel|script))|\byour\s+(content\s+)?blocker\b(?!\s+for\s+pop)/i;
  const ASK = /désactiv|disable|turn(ed)? off|whitelist|liste blanche|autoris|allow|détect|detect|support|souten|exception|pause|\busing\b|utilise/i;
  // Partie utile de la page : jamais retirée (menus, contenu principal, recherche), ni le champ où l'on est en train d'écrire.
  const PAGE = 'main,[role="main"],nav,[role="navigation"],input[type="search"],[role="search"],[role="searchbox"],[role="combobox"]';
  const EDIT = 'input:not([type="checkbox"]):not([type="radio"]):not([type="button"]):not([type="submit"]),textarea,[contenteditable=""],[contenteditable="true"]';
  const useful = (root) => {
    const a = document.activeElement;
    return root.matches(PAGE) || !!root.querySelector(PAGE) || (!!a && root.contains(a) && a.matches(EDIT) && performance.now() - lastClick < 60000);
  };
  const NEWS = /newsletter|lettre d'information|infolettre|inscrivez-vous|abonnez-vous à|subscribe to (our|the)|sign up for (our|the)/i;
  let lastClick = -1e9;
  window.addEventListener('pointerdown', (e) => { if (e.isTrusted) lastClick = performance.now(); }, true);
  window.addEventListener('keydown', (e) => { if (e.isTrusted) lastClick = performance.now(); }, true);

  let posCache = new Map();
  const fixed = (n) => {
    let v = posCache.get(n);
    if (v === undefined) { v = getComputedStyle(n).position === 'fixed'; posCache.set(n, v); }
    return v;
  };
  const fixedRoot = (el) => {
    let found = null;
    for (let n = el; n && n !== document.body && n !== document.documentElement; n = n.parentElement) if (fixed(n)) found = n;
    return found;
  };
  const covers = (el, share) => {
    const r = el.getBoundingClientRect();
    return r.width * r.height >= innerWidth * innerHeight * share;
  };

  // Fenêtre rangée dans une racine fantôme (composant isolé) : le navigateur ne montre que son hôte. L'extension peut la lire.
  const ombre = (el) => { try { return chrome.dom.openOrClosedShadowRoot(el); } catch (_) { return el.shadowRoot || null; } };
  const dedans = (sr) => [...sr.children].map((c) => (c.tagName === 'STYLE' || c.tagName === 'SCRIPT' ? '' : c.innerText || '')).join(' ');
  const hoteFixe = (el) => {
    const sr = el === document.body || el === document.documentElement ? null : ombre(el);
    if (!sr || sr.querySelector(PAGE)) return null;
    return [...sr.querySelectorAll('*')].slice(0, 300).some((n) => getComputedStyle(n).position === 'fixed' && covers(n, 0.1)) ? el : null;
  };

  let removed = false;
  const scan = () => {
    if (!document.body) return;
    posCache = new Map();
    const vw = innerWidth, vh = innerHeight;
    const seen = new Set();
    const stack = document.elementsFromPoint(vw / 2, vh / 2).slice(0, 8);
    let hit = false;
    for (const el of stack) {
      const root = fixedRoot(el) || (el.matches && el.matches('dialog[open]') ? el : null) || hoteFixe(el);
      if (!root || seen.has(root)) continue;
      seen.add(root);
      const sr = ombre(root) || (el !== root && ombre(el));
      const text = ((root.innerText || '') + (sr ? ' ' + dedans(sr) : '')).trim().slice(0, 4000);
      if (!text || useful(root)) continue;
      const anti = text.length < 2500 && ANTI.test(text) && ASK.test(text);
      const news = !anti && NEWS.test(text) && root.querySelector('input[type="email"]') && !root.querySelector('input[type="password"]')
        && performance.now() - lastClick > 2000;
      if (!anti && !news) continue;
      root.remove();
      hit = true;
    }
    if (!hit) return;
    // Voile sombre resté derrière : retiré aussi s'il ne contient rien.
    posCache = new Map();
    for (const el of document.elementsFromPoint(vw / 2, vh / 2).slice(0, 6)) {
      const root = fixedRoot(el);
      if (root && covers(root, 0.8) && !(root.innerText || '').trim() && !root.querySelector('img,video,canvas,iframe,input,textarea,select,button') && !useful(root)) root.remove();
    }
    removed = true;
    document.dispatchEvent(new CustomEvent('astrablocker', { detail: 'popup' }));
    document.dispatchEvent(new CustomEvent('astrablocker-libre')); // garde.js : les champs de la page sont rendus
    unlock();
  };
  const unlock = () => {
    if (!removed) return;
    for (const el of [document.documentElement, document.body]) {
      if (!el) continue;
      const cs = getComputedStyle(el);
      if (cs.overflow === 'hidden' || cs.overflowY === 'hidden') el.style.setProperty('overflow', 'auto', 'important');
    }
    // Texte de la page laissé flou ou impossible à toucher derrière la fenêtre : rendu lisible.
    let rang = document.body ? [document.body] : [], n = 0;
    for (let i = 0; i < 5 && rang.length; i++) {
      const suite = [];
      for (const el of rang) {
        if (++n > 400) return;
        const cs = getComputedStyle(el);
        if (/blur\(/.test(cs.filter) && covers(el, 0.2) && (el.textContent || '').length > 200) {
          for (const [p, v] of [['filter', 'none'], ['user-select', 'auto'], ['pointer-events', 'auto']]) el.style.setProperty(p, v, 'important');
        }
        suite.push(...el.children);
      }
      rang = suite;
    }
  };

  // Onglet caché : rien à y voir, le tour est fait dès qu'il est regardé. Page lourde : tours espacés selon ce qu'ils coûtent.
  let queued = false, du = false, pause = 800;
  const tour = () => {
    if (document.hidden) { du = true; return; }
    const t = performance.now();
    try { scan(); unlock(); } catch (_) { /* rien */ }
    pause = Math.min(3000, Math.max(800, (performance.now() - t) * 100));
  };
  // Juste après un affichage : la page vient d'être calculée, savoir ce qui est au centre de l'écran ne coûte presque rien.
  const ensuite = window.scheduler && scheduler.postTask ? (f) => { scheduler.postTask(f, { priority: 'user-blocking' }).catch(() => {}); } : (f) => setTimeout(f, 0);
  const later = () => {
    if (queued || du) return;
    queued = true;
    setTimeout(() => {
      let fait = false;
      const go = () => { if (fait) return; fait = true; queued = false; tour(); };
      requestAnimationFrame(() => ensuite(go));
      setTimeout(go, 500);
    }, pause);
  };
  document.addEventListener('visibilitychange', () => { if (du && !document.hidden) { du = false; tour(); } });
  const start = () => {
    later();
    new MutationObserver(later).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['class', 'style', 'open'] });
  };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, { once: true });
  else start();
})();
