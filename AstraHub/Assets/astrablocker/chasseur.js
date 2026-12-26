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

  const siteOf = (host) => {
    host = String(host || '').toLowerCase().replace(/\.$/, '');
    if (!host || /^[\d.]+$/.test(host) || host.includes(':')) return host;
    const p = host.split('.');
    if (p.length <= 2) return host;
    const n = p[p.length - 2].length <= 3 && p[p.length - 1].length <= 2 ? 3 : 2;
    return p.slice(-n).join('.');
  };
  const urlOf = (u) => { try { return new URL(String(u), location.href); } catch (_) { return null; } };
  const hostOf = (u) => { if (!u) return ''; const x = urlOf(u); return x && /^https?:$/.test(x.protocol) ? x.hostname.toLowerCase() : ''; }; // adresse vide : aucune (pas la page)
  const myHost = (() => { try { return new URL(self.origin).hostname; } catch (_) { return location.hostname; } })();
  const mySite = siteOf(myHost);
  const top = window.top === window;
  const topSite = (() => {
    if (top) return mySite;
    try { const o = location.ancestorOrigins; return o.length ? siteOf(new URL(o[o.length - 1]).hostname) : ''; } catch (_) { return ''; }
  })();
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
  const isContent = (host) => { const s = siteOf(host); return CONTENT.has(s) || /^google\.[a-z.]+$/.test(s); };
  // Fenêtres flottantes légitimes : discussion avec le support, consentement aux cookies, lecteurs vidéo.
  const WIDGET = new Set(['intercom.io', 'intercomcdn.com', 'crisp.chat', 'tawk.to', 'zendesk.com', 'zdassets.com', 'zopim.com',
    'drift.com', 'driftt.com', 'hubspot.com', 'hs-scripts.com', 'hsforms.net', 'hscollectedforms.net', 'livechatinc.com',
    'livechat.com', 'olark.com', 'freshchat.com', 'freshworks.com', 'tidio.co', 'tidiochat.com', 'smartsupp.com', 'userlike.com',
    'chatra.io', 'gorgias.chat', 'gorgias.io', 'helpscout.net', 'onetrust.com', 'cookielaw.org', 'cookiebot.com', 'didomi.io',
    'privacy-center.org', 'quantcast.com', 'consensu.org', 'trustarc.com', 'usercentrics.eu', 'axeptio.eu', 'iubenda.com',
    'termly.io', 'osano.com', 'sirdata.com', 'sp-prod.net', 'privacymanager.io', 'cookieyes.com', 'trustpilot.com',
    'jwplayer.com', 'jwpcdn.com', 'jwplatform.com', 'brightcove.net', 'brightcove.com', 'kaltura.com', 'wistia.com', 'wistia.net',
    'vidyard.com', 'dmcdn.net', 'rumble.com', 'ok.ru', 'vk.com', 'zoom.us', 'calendly.com', 'typeform.com']);
  const safe = (host) => !host || isContent(host) || WIDGET.has(siteOf(host));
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

  // Régies apprises (pour ce site et partout), éléments bloqués à la main.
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
  let style = null;
  const load = async () => {
    try {
      const { appris = {}, caches = {} } = await chrome.storage.local.get(['appris', 'caches']);
      known = new Set(Object.entries(appris).filter(([, v]) => v.f || v.s.length >= 2 || v.s.includes(topSite)).map(([h]) => h));
      settled = new WeakSet(); // nouvelles régies connues : tous les liens sont rejugés
      if (top) {
        const sel = (caches[topSite] || []).filter((s) => { try { document.createDocumentFragment().querySelector(s); return true; } catch (_) { return false; } });
        // Rien n'est ajouté à la page tant qu'aucun élément n'y a été bloqué à la main (le reste est dans cosmetique.css).
        if (!style && sel.length) { style = document.createElement('style'); (document.head || document.documentElement).appendChild(style); }
        if (style) style.textContent = sel.length ? sel.join(',\n') + ' { display: none !important; }' : '';
      }
      later();
    } catch (_) { /* extension rechargée */ }
  };
  load();
  try { chrome.storage.onChanged.addListener((c, area) => { if (area === 'local' && (c.appris || c.caches)) load(); }); } catch (_) { /* rien */ }

  const learn = (host) => {
    if (!host || siteOf(host) === topSite || siteOf(host) === mySite || safe(host) || partner(host)) return;
    tell('appris:' + host);
  };

  // ───────── Masquage ─────────
  const hidden = new WeakSet();
  const hide = (el) => {
    if (hidden.has(el)) return;
    hidden.add(el);
    el.style.setProperty('display', 'none', 'important');
    el.setAttribute('data-astra-cache', ''); // tient même si la régie réécrit le style de l'élément
    tell('pub');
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
    for (let e = f, i = 0; e && e !== document.body && e !== document.documentElement && i < 6; e = e.parentElement, i++) {
      if (WNAME.test(named(e))) return false;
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
  const quick = (records) => {
    if (!top) return;
    for (const m of records) {
      for (const n of m.addedNodes) {
        if (n.nodeType !== 1) continue;
        const frames = n.tagName === 'IFRAME' ? [n] : n.querySelector('iframe') ? n.querySelectorAll('iframe') : [];
        for (const f of frames) if (!hidden.has(f) && !by(f) && blankShape(f)) veil(f);
      }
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
  const sigOf = (el) => el.getElementsByTagName('*').length + ':' + el.textContent.length;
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
  const LOW = "translate(., 'ABCDEFGHIJKLMNOPQRSTUVWXYZÉ', 'abcdefghijklmnopqrstuvwxyzé')";
  const XE = `.//text()[string-length(.) < 60][${['sponsor', 'publi', 'promoted', 'advert', 'anzeige', 'patrocinado'].map((w) => `contains(${LOW}, '${w}')`).join(' or ')}]`;
  const MOT = /sponsor|publi|promoted|advert|anzeige|patrocinado/i;
  const cartes = new Set();
  const PIED = 'footer,nav,header,form,[role="navigation"],[role="contentinfo"],[contenteditable],[class*="footer" i],[id*="footer" i],[class*="menu" i],[class*="breadcrumb" i],[class*="cookie" i],[class*="consent" i]';
  const etiquettes = (root) => {
    if (!top || cartes.size > 200 || !MOT.test(root.textContent || '')) return;
    let l;
    try { l = document.evaluate(XE, root, null, XPathResult.ORDERED_NODE_SNAPSHOT_TYPE, null); } catch (_) { return; }
    for (let i = 0; i < l.snapshotLength && i < 200; i++) {
      const n = l.snapshotItem(i), e = n.parentElement;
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
      if (texte >= 12 && texte <= 900 && (c.querySelector('img,picture,a[href]') || c.closest('a[href]'))) return c;
      if (c.querySelector('img,picture')) liste = true; // la carte s'arrête ici : son titre est l'étiquette elle-même
    }
    return nom;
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
        tell('pub');
        tell('appris:' + myHost);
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
  const later = () => {
    if (queued || du) return;
    queued = true;
    setTimeout(() => { queued = false; tour(); }, 300);
  };
  document.addEventListener('visibilitychange', () => { if (du && !document.hidden) { du = false; tour(); } });
  // Surveillance dès le début du chargement : les cadres suspects sont voilés avant même d'être affichés.
  let started = false, watching = false;
  const mo = new MutationObserver((records) => {
    try { quick(records); } catch (_) { /* jamais bloquant */ }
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
