// AstraBlocker — anti-cookie (monde isolé de l'extension, chaque cadre).
// Refuse tout seul les bandeaux de cookies, sur tous les sites :
// 1. gestionnaires connus (OneTrust, Didomi, Cookiebot, Sourcepoint, Quantcast, Usercentrics, Axeptio, tarteaucitron…) ;
// 2. tout autre bandeau qui parle de cookies ou de consentement : son bouton « Tout refuser », « Continuer sans
//    accepter », « Cookies nécessaires uniquement »… est cherché par son texte (français, anglais, allemand, espagnol,
//    italien, néerlandais, portugais), y compris dans les racines fantômes et les cadres du site ;
// 3. sans refus visible : « Paramètres » / « Personnaliser » est ouvert, puis « Tout refuser », ou les cases sont
//    décochées et « Enregistrer mes choix » cliqué ;
// 4. sans aucun moyen de refuser (« Accepter ou s'abonner ») : le bandeau est masqué. Rien n'est accepté : pour le
//    site, c'est comme si on n'avait pas répondu.
// Ensuite, si le bandeau avait figé la page : défilement rendu, flou et voile retirés, clics rendus.
// Jamais « Accepter », jamais « Refuser et s'abonner ». Rien n'est envoyé nulle part.
(() => {
  'use strict';
  if (window.__astraCookies) return;
  window.__astraCookies = true;
  const TOP = window.top === window;

  // ───────── Reconnaître ─────────
  // Boutons de refus propres à chaque gestionnaire.
  const REJECT = [
    '#onetrust-reject-all-handler', '.ot-pc-refuse-all-handler', '#didomi-notice-disagree-button', '.didomi-continue-without-agreeing',
    '#CybotCookiebotDialogBodyButtonDecline', '#CybotCookiebotDialogBodyLevelButtonLevelOptinDeclineAll', 'button.sp_choice_type_13',
    '#axeptio_btn_dismiss', '#tarteaucitronAllDenied2', '.cmpboxbtnno', '.cmpboxbtnreject', '#truste-consent-required', '.cky-btn-reject',
    '.cmplz-btn.cmplz-deny', '.osano-cm-denyAll', '.iubenda-cs-reject-btn', '[data-tid="banner-decline"]',
    '#cookie_action_close_header_reject', '.fc-cta-do-not-consent', 'button[data-testid="uc-deny-all-button"]',
    'button.uc-deny-button', 'button[data-action-type="deny"]',
  ].join(',');
  // Bandeaux des gestionnaires courants (reconnus sans lire leur texte).
  const KNOWN = [
    '#onetrust-banner-sdk', '#onetrust-consent-sdk', '#CybotCookiebotDialog', '#didomi-host', '#didomi-popup', '.qc-cmp2-container',
    '#qc-cmp2-container', '#usercentrics-root', '#usercentrics-cmp-ui', '#axeptio_overlay', '#tarteaucitronRoot', '#cmpbox',
    '#truste-consent-track', '.cky-consent-container', '.cmplz-cookiebanner', '.osano-cm-window', '#iubenda-cs-banner', '#sd-cmp',
    '#footer_tc_privacy', '#popin_tc_privacy', '.klaro', '.fc-consent-root', 'ytd-consent-bump-v2-lightbox',
    'tp-yt-paper-dialog.ytd-consent-bump-v2-lightbox', '.termly-styles-root', '#cookiescript_injected', '#CookieConsent',
  ].join(',');
  // Éléments dont le nom fait penser à un bandeau de cookies, et boîtes de dialogue : leur texte décide ensuite.
  const NOMS = ['cookie', 'consent', 'gdpr', 'rgpd', 'cmp', 'privacy'];
  const NAMED = NOMS.map((w) => `[id*="${w}" i],[class*="${w}" i]`).join(',');
  const DIRECTS = [KNOWN, '[role="dialog"]', '[role="alertdialog"]', 'dialog', '[aria-modal="true"]'].join(',');
  const BOXES = [DIRECTS, NAMED].join(',');
  // Même réponse que matches(NAMED), sans faire comparer douze motifs à chaque élément : une suite de classes n'est lue qu'une fois.
  const NOMME = new RegExp(NOMS.join('|'), 'i');
  const suites = new Map();
  const nomme = (e) => {
    const c = e.getAttribute('class');
    if (c) {
      let v = suites.get(c);
      if (v === undefined) { v = NOMME.test(c); if (suites.size < 20000) suites.set(c, v); }
      if (v) return true;
    }
    const id = e.getAttribute('id');
    return !!id && NOMME.test(id);
  };
  const SETTINGS_SEL = '#didomi-notice-learn-more-button,#onetrust-pc-btn-handler';
  // Cadres de gestionnaire (Sourcepoint, TrustArc…) posés sur la page.
  const CMP_FRAME = /sp_message|consent|privacy|cmp|cookie|gdpr|didomi|usercentrics|onetrust|trustarc|truste|quantcast|sourcepoint|privacy-mgmt|consensu|cookiebot/i;
  const CLICKABLE = 'button,[role="button"],a,input[type="button"],input[type="submit"],[tabindex="0"],[onclick],[class*="btn" i],[class*="button" i]';
  const TOGGLES = 'input[type="checkbox"]:checked:not(:disabled),[role="switch"][aria-checked="true"]:not([aria-disabled="true"]),[role="checkbox"][aria-checked="true"]:not([aria-disabled="true"])';
  const PAGE = 'main,[role="main"],nav';

  // Texte d'un bandeau de cookies.
  const COOKIE = /cookie|traceurs?\b|rgpd|gdpr|dsgvo|\btcf\b/i;
  const CONSENT = /consent|einwillig|toestemming|consenso/i;
  const PARTNERS = /partenaire|partner|finalit|purpose|fournisseur|vendor|publicit|advertis|mesure d'audience|stocker|store and\/or access/i;
  const CONTEXT = /accept|refus|reject|agree|settings|einstellung|zustimm|akzept|acept|accett|consent|paramètr|préférenc|partenaire|partner|traceur|tracker|publicit|advertis|statisti|mesure d'audience|analytics|données personnelles|personal data|vie privée|privacy|confidentialit|datenschutz|rgpd|gdpr|finalit|purpose/i;
  // Les cookies qui se mangent (recette, panier, boutique) : aucun mot de vie privée autour, ce n'est pas un bandeau.
  const FOOD = /chocolat|recette|recipe|biscuit|pâtiss|panier|gourmand|farine|\bbak(e|ed|ing)\b|\bcart\b|au four|\boven\b|douzaine|dozen/i;
  const PRIVATE = /partenaire|partner|traceur|tracker|publicit|advertis|audience|analy|statisti|donnée|personal|vie privée|privacy|confidential|rgpd|gdpr|finalit|purpose|consent|navigation|website|(ce|notre|le) site|this site|our site|expérience|experience/i;
  const aboutCookies = (t) => !(FOOD.test(t) && !PRIVATE.test(t)) && (COOKIE.test(t) || (CONSENT.test(t) && PARTNERS.test(t))) && CONTEXT.test(t);
  // Refus, du plus franc au plus faible (le premier trouvé l'emporte).
  const NO = [
    /^((tout|tous) (refuser|rejeter)|(refuser|rejeter) (tout|tous|l'ensemble|tous les cookies|les cookies|tout et fermer)|(reject|decline|deny|refuse) all( cookies)?|alles? ablehnen|rechazar tod[oa]s?|rifiuta tutt[oi]|alles? weigeren|(rejeitar|recusar) tudo|odrzuć wszystkie)$/i,
    /^((je )?(refuse|refuser|rejeter|décliner)( et fermer| et continuer)?|(i )?(reject|decline|refuse|deny)|(i )?disagree( and close)?|(i )?(do not|don't) (accept|agree|consent)|ablehnen|rechazar|rifiuta|weigeren|recusar|rejeitar|non,? merci|no,? thanks)$/i,
    /^(continuer|poursuivre|naviguer|continue|weiter|continuar|continua|doorgaan)\b.{0,12}\b(sans|without|ohne|sin|senza|sem|zonder)\b.{0,16}(accept|agree|consent|zustimm|akzept|einwillig|acept|accett|aceit)/i,
    /^(je n'accepte (rien|pas)|ne (rien|pas) (accepter|autoriser|consentir)|n'accepter que les cookies (strictement )?(nécessaires|essentiels))$/i,
    /(uniquement|seulement|only|nur|solo|solamente|apenas|alleen|strictement)\b.{0,40}\b(n[ée]cessaires?|essentiels?|essential|necessary|required|notwendig\w*|erforderlich\w*|necesari\w*|necessari\w*|essenziali|noodzakelijk\w*|fonctionnels?|functional)/i,
    /\b(n[ée]cessaires?|essentiels?|essential|necessary|required|notwendige?n?|erforderliche?n?)\b.{0,14}\b(uniquement|seulement|only|nur)\b/i,
    /^(refuser|rejeter|reject|decline|deny|ablehnen|rechazar|rifiuta)\b.{0,30}\b(cookies?|traceurs|optionnels|non essentiels|non-essential|optional|additional|facultatifs|zusätzliche)/i,
  ];
  // Jamais cliqués : accepter (sauf « sans accepter », « n'accepter que les nécessaires »), et ce qui mène à un abonnement payant.
  const ACCEPT = /accept|akzept|zustimm|einverstanden|acept|accett|aceit|accepteer|akkoord|autoris|allow|erlaub|zulass|agree|d'accord|compris|got it|^ok\b|^okay|^oui\b|^yes\b|^ja\b|^sí\b|j'y consens|^consent(ir)?$/i;
  const NEG = /\b(ne|pas|rien|not|no|nicht|keine?|sans|without|ohne|sin|senza|sem|zonder|uniquement|seulement|only|nur|solo|solamente|apenas|alleen)\b|\bn'|\bdon't/i;
  const ALL = /\b(tout|tous|toutes|all|alle|alles|todos?|todas?|tutti|tudo)\b/i;
  const WITHOUT = /\b(sans|without|ohne|sin|senza|sem|zonder)\b/i;
  const isAccept = (t) => ACCEPT.test(t) && (!NEG.test(t) || (ALL.test(t) && !WITHOUT.test(t)));
  const PAID = /abonn|subscri|\babo\b|pur\s?abo|payer|paiement|\bpay\b|bezahl|kaufen|suscrib|abbonati|premium|sans pub|ohne werbung/i;
  const SETTINGS = /^((les |mes )?paramètres( des cookies| de cookies| de confidentialité)?|paramétrer( (les|mes|vos) (cookies|choix|préférences)| mon consentement)?|personnaliser( (mes|les|vos) (choix|cookies|préférences))?|gérer( (mes|les|vos) (choix|préférences|options|cookies|paramètres))?|(mes )?préférences|plus d'options|options|réglages|choisir|customi[sz]e( (settings|choices|cookies))?|manage( (my )?(options|preferences|settings|cookies|choices|cookie preferences))?|(cookie |privacy )?settings|(cookie )?preferences|more options|set preferences|(cookie-)?einstellungen( anpassen| verwalten)?|anpassen|mehr optionen|optionen verwalten|individuelle einstellungen|configurar|configuración|personalizar|gestionar( opciones| preferencias)?|más opciones|impostazioni|personalizza|gestisci( (le )?preferenze| opzioni)?|più opzioni|instellingen|aanpassen|voorkeuren|meer opties|definições|gerir preferências|mais opções)$/i;
  const SAVE = /^((enregistrer|sauvegarder|valider|confirmer)( (et|&) (fermer|quitter|continuer))?( (mes|les|vos|ma))?( (choix|préférences|paramètres|sélection|réglages))?( (et|&) (fermer|quitter|continuer))?|(save|confirm|submit)( (my|your))?( (choices|preferences|settings|selection))?( (and|&) (exit|close|continue))?|(auswahl |einstellungen )?(speichern|bestätigen)( (und|&) (schließen|beenden))?|guardar( (y salir|configuración|preferencias|selección))?|(salva|conferma)( (e esci|le preferenze|impostazioni|scelte))?|(voorkeuren |instellingen |keuze )?opslaan|confirmar( (as )?(escolhas|preferências|seleção))?)$/i;
  // Pages de consentement de Google et YouTube : tout le document est le bandeau (refus seulement).
  const GOOGLE = /^consent\.(google\.[a-z.]+|youtube\.com)$/.test(location.hostname);
  // Textes qui parlent de cookies, pour trouver un bandeau sans nom (XPath : rapide, sans parcourir les styles).
  const MOTS = /cookie|consen[ts]|traceurs|rgpd|gdpr|einwillig/i;
  const MUETS = /^(script|style|noscript|template)$/i;
  const WORDS = /cookie|consen|traceurs|rgpd|gdpr|einwillig/i;

  const norm = (s) => String(s || '').replace(/\s+/g, ' ').trim();
  const labelOf = (el) => (norm(el.innerText || el.textContent || el.value || '') || norm(el.getAttribute('aria-label') || el.getAttribute('title') || ''))
    .replace(/^[\s→›>»✕×✓+✔]+|[\s→›>»✕×✓+✔]+$/g, '');
  // Seuls ces éléments, et ceux inventés par le site (nom avec un tiret), peuvent porter une racine fantôme : les autres ne sont pas interrogés.
  const PORTEUSES = new Set(['article', 'aside', 'blockquote', 'body', 'div', 'footer', 'h1', 'h2', 'h3', 'h4', 'h5', 'h6', 'header', 'main', 'nav', 'p', 'section', 'span']);
  const ouvre = chrome.dom?.openOrClosedShadowRoot ? (el) => chrome.dom.openOrClosedShadowRoot(el) : (el) => el.shadowRoot;
  const shadowOf = (el) => {
    const n = el.localName;
    if (!n || (!PORTEUSES.has(n) && !n.includes('-'))) return null;
    try { return ouvre(el); } catch (_) { return null; }
  };
  const css = (el) => getComputedStyle(el);
  const shown = (el) => {
    if (!el || el.disabled || !el.getClientRects().length) return false;
    const s = css(el);
    return s.visibility !== 'hidden' && s.opacity !== '0';
  };
  // Un lien vers une autre page n'est jamais suivi (règlement, page d'abonnement…).
  const leaves = (el) => {
    if (el.tagName !== 'A') return false;
    const h = (el.getAttribute('href') || '').trim();
    return !!h && !h.startsWith('#') && !/^javascript:/i.test(h);
  };
  const clicked = new WeakSet();
  const usable = (b) => b && !clicked.has(b) && shown(b) && !leaves(b);

  // Racines à fouiller : l'élément (ou le document d'un cadre du site) et les racines fantômes qu'il contient.
  const rootsOf = (el) => {
    let base = el;
    if (el.tagName === 'IFRAME') {
      try { base = el.contentDocument && el.contentDocument.body; } catch (_) { base = null; }
      if (!base) return [];
    }
    const out = [base];
    const own = shadowOf(base);
    if (own) out.push(own);
    const all = base.querySelectorAll('*');
    if (all.length < 5000) {
      for (const x of all) {
        const sr = shadowOf(x);
        if (!sr) continue;
        out.push(sr);
        for (const y of sr.querySelectorAll('*')) { const s2 = shadowOf(y); if (s2) out.push(s2); }
        if (out.length > 24) break;
      }
    }
    return out;
  };
  // Les feuilles de style posées dans une racine fantôme ne sont pas du texte : comptées, celles de consentmanager (70 000 caractères,
  // G2A) faisaient passer le bandeau pour une page entière, et il était laissé là.
  const SANS_TEXTE = /^(style|script|template|noscript|link)$/i;
  const textOf = (roots) => {
    let t = '';
    for (const r of roots) {
      t += ' ' + (r.nodeType === 11 ? [...r.children].map((c) => (SANS_TEXTE.test(c.tagName) ? '' : c.innerText || c.textContent || '')).join(' ') : (r.innerText || ''));
      if (t.length > 30000) break;
    }
    return norm(t);
  };
  const each = function* (roots, sel) { for (const r of roots) for (const b of r.querySelectorAll(sel)) yield b; };

  // « Accepter ou s'abonner » : le bandeau lui-même vend un abonnement. « Paramètres » puis « Tout refuser » y mènerait à la page
  // de paiement (20 Minutes) : seul un refus gratuit et direct y est cliqué, sinon le bandeau est masqué.
  const payant = (roots) => {
    for (const b of each(roots, CLICKABLE)) { const t = labelOf(b); if (t && t.length <= 70 && PAID.test(t) && b.getClientRects().length) return true; }
    return false;
  };
  const bestNo = (roots) => {
    // Dans un mur « accepter ou s'abonner », le bouton de refus du gestionnaire peut être sans texte (Prisma) : il mène au paiement.
    let vend = null; // regardé seulement si un bouton de refus est trouvé
    for (const b of each(roots, REJECT)) { const t = labelOf(b); if (usable(b) && !PAID.test(t) && (NO.some((rx) => rx.test(t)) || !(vend ??= payant(roots)))) return b; }
    let best = null, rank = NO.length;
    for (const b of each(roots, CLICKABLE)) {
      const t = labelOf(b);
      if (!t || t.length > 70 || PAID.test(t) || isAccept(t)) continue;
      const i = NO.findIndex((rx) => rx.test(t));
      if (i < 0 || i > rank || (i === rank && !best.contains(b)) || !usable(b)) continue;
      best = b; rank = i;
      if (i === 0) break;
    }
    return best;
  };
  const firstBy = (roots, rx, sel) => {
    if (sel) for (const b of each(roots, sel)) if (usable(b)) return b;
    for (const b of each(roots, CLICKABLE)) {
      const t = labelOf(b);
      if (t && t.length <= 60 && rx.test(t) && !isAccept(t) && !PAID.test(t) && usable(b)) return b;
    }
    return null;
  };
  const acceptIn = (roots) => {
    for (const b of each(roots, CLICKABLE)) { const t = labelOf(b); if (t && t.length <= 60 && isAccept(t) && b.getClientRects().length) return true; }
    return false;
  };
  let mur = false;
  const answerable = (roots) => acceptIn(roots) || !!bestNo(roots) || !!firstBy(roots, SETTINGS, SETTINGS_SEL);

  // Pendant une même lecture, rien ne change dans la page : la position d'un élément n'est demandée qu'une fois.
  let positions = null;
  const lireDUnTrait = (f) => {
    const avant = positions;
    positions = avant || new Map();
    try { return f(); } finally { positions = avant; }
  };
  const position = (e) => {
    let p = positions && positions.get(e);
    if (!p) { p = css(e).position; if (positions) positions.set(e, p); }
    return p;
  };

  // Élément flottant qui porte le bandeau (fixé à l'écran, collé, ou boîte de dialogue ouverte).
  // wrap : un conteneur de gestionnaire dont le contenu est fixé à l'écran compte comme le bandeau entier.
  const floatingOf = (el, wrap) => {
    for (let e = el, i = 0; e && e.nodeType === 1 && i < 25; i++) {
      if (e === document.body || e === document.documentElement) break;
      const p = position(e);
      if (p === 'fixed' || p === 'sticky' || e.matches('dialog[open],[aria-modal="true"]')) return e;
      e = e.parentElement || (e.getRootNode() instanceof ShadowRoot ? e.getRootNode().host : null);
    }
    if (!wrap) return null;
    const sr = shadowOf(el);
    for (const k of [...el.children, ...(sr ? sr.children : [])].slice(0, 12)) {
      const p = position(k);
      if (p === 'fixed' || p === 'sticky' || k.matches('dialog[open],[aria-modal="true"]')) return el;
      for (const g of [...k.children].slice(0, 8)) { const q = position(g); if (q === 'fixed' || q === 'sticky') return el; }
    }
    return null;
  };
  // Ce qu'on masque : l'élément, ou l'hôte fantôme qui le contient.
  const outerOf = (el) => {
    let t = el;
    while (t.getRootNode() instanceof ShadowRoot) t = t.getRootNode().host;
    return t;
  };

  // ───────── Candidats ─────────
  const pending = new Set();
  const tries = new WeakMap();
  const firstSeen = new WeakMap();
  const JAMAIS = /^(head|script|style|link|meta|title|noscript|template|base)$/i; // ne s'affichent pas : jamais un bandeau
  // Plus de « max » caractères de texte ? Compté sans rien recopier, arrêté dès que c'est sûr : certaines pages portent 2 Mo de données
  // dans leurs scripts, et les recopier pour les mesurer coûtait plus que tout le reste.
  const depasse = (el, max) => {
    const marche = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
    for (let n = 0, x; (x = marche.nextNode());) if ((n += x.length) > max) return true;
    return false;
  };
  const add = (el) => { if (el && !pending.has(el) && !JAMAIS.test(el.tagName)) { pending.add(el); tries.delete(el); } };
  const drop = (el) => { pending.delete(el); return null; };
  const consider = (n) => {
    if (!n || n.nodeType !== 1) return;
    if (n.matches(BOXES)) add(n);
    if (n.firstElementChild) {
      const tous = n.querySelectorAll('*');
      if (tous.length < 40) for (const x of n.querySelectorAll(BOXES)) add(x);
      else { const vite = new Set(n.querySelectorAll(DIRECTS)); for (const x of tous) if (vite.has(x) || nomme(x)) add(x); }
    }
    const p = n.parentNode;
    if (p === document.body || p === document.documentElement || shadowOf(n)) add(n);
    if (n.tagName === 'IFRAME') add(n);
    else if (n.firstElementChild) for (const f of n.querySelectorAll('iframe')) add(f);
  };
  // Bandeau sans nom connu : un texte parle de cookies, l'élément fixé à l'écran qui le contient est examiné.
  const deep = (ctx) => {
    // Textes lus un par un, sans entrer dans les scripts et les styles : dix fois plus rapide qu'une requête XPath sur une grande page.
    if (ctx.closest('script,style,noscript,template')) return;
    const marche = document.createTreeWalker(ctx, NodeFilter.SHOW_TEXT);
    const seen = new Set();
    for (let x; seen.size < 150 && (x = marche.nextNode());) {
      if (x.length > 5000 && x.parentElement && MUETS.test(x.parentElement.tagName)) continue; // données d'un script : rien à y lire
      if (!MOTS.test(x.data)) continue;
      const el = x.parentElement;
      if (!el || seen.has(el) || MUETS.test(el.tagName) || el.closest('noscript,template')) continue;
      seen.add(el);
      add(floatingOf(el));
      add(el.closest(BOXES));
    }
  };
  const scanAll = () => lireDUnTrait(() => {
    if (!document.documentElement) return;
    fantomes(); // toute la page est relue ici : les arrivées en attente n'ont plus à l'être
    consider(document.documentElement);
    if (!document.body) return;
    for (const c of document.body.children) add(c); // le reste vient d'être cherché dans toute la page
    deep(document.body);
  });

  // Un candidat retenu : { el, roots, float, text, known } ; null sinon.
  const judge = (el) => {
    if (!el.isConnected || el === document.body || el === document.documentElement) return drop(el);
    if (el.tagName === 'IFRAME') return judgeFrame(el);
    const n = tries.get(el) || 0;
    const sr = shadowOf(el);
    if (!el.getClientRects().length && !(sr && [...sr.children].some((c) => c.getClientRects().length))) return null;
    const known = el.matches(KNOWN) || el.matches(REJECT);
    if (!known) {
      const max = el.matches(NAMED) ? 1000000 : 60000;
      if (depasse(el, max) || (sr && depasse(sr, max))) return drop(el);
      const raw = (el.textContent || '') + (sr ? ' ' + sr.textContent : '');
      // Racine fantôme d'un gestionnaire : posée vide, remplie quand le bandeau arrive. Rien ne signale ce moment : elle est suivie.
      if (!COOKIE.test(raw) && !CONSENT.test(raw)) return n > (sr && el.matches(NAMED) ? 60 : 6) ? drop(el) : null;
    }
    const named = known || el.matches(NAMED);
    let float = floatingOf(el, named || !!sr) || (sr ? el : null);
    if (!named && !float && !el.matches(BOXES)) return n > 6 ? drop(el) : null;
    const roots = rootsOf(el);
    const text = textOf(roots);
    if (!known) {
      // Panneau de choix ouvert (nommé, fixé à l'écran) : la liste des partenaires peut être très longue.
      if (text.length > (named && float ? (settingsAt ? 1000000 : 60000) : 8000) || el.querySelector(PAGE)) return drop(el);
      if (text.length < 15 || !aboutCookies(text) || !answerable(roots)) return n > 10 ? drop(el) : null;
    }
    // Ancêtre fixé qui porte aussi la page (en-tête collé, mise en page) : seul le bandeau est concerné.
    if (float && float !== el && float.contains(el) && (float.querySelector(PAGE) || norm(float.innerText).length > text.length * 1.5 + 300)) float = el;
    // Bandeau dans le cours de la page : seulement s'il porte un nom de bandeau, hors du contenu (page de règlement…).
    const loose = named && !float && text.length < 2500 && !el.closest('main,article,[role="main"],form,section');
    return { el, roots, float, text, known, named: known || loose };
  };
  // Cadre posé sur la page. Du même site sans adresse (about:blank) : fouillé d'ici. Avec une adresse : son propre
  // anti-cookie s'en charge ; d'un gestionnaire et resté en travers de la page : masqué ici en dernier recours.
  const judgeFrame = (el) => {
    // Nom et contenu d'abord : mesurer chaque cadre de pub de la page coûtait un calcul de mise en page pour rien.
    const src = el.getAttribute('src') || '';
    const blank = !src || /^(about:|javascript:)/i.test(src) || el.hasAttribute('srcdoc');
    if (!blank && !CMP_FRAME.test([el.id, el.name, el.title, src].join(' '))) return null;
    if (blank) { let b = null; try { b = el.contentDocument && el.contentDocument.body; } catch (_) { /* cadre fermé */ } if (!b || (!b.firstElementChild && !shadowOf(b))) return null; }
    const r = el.getBoundingClientRect();
    if (r.width < 200 || r.height < 80 || !shown(el)) return null;
    if (blank) {
      const roots = rootsOf(el);
      if (!roots.length) return null;
      const text = textOf(roots);
      const known = !!roots[0].querySelector(REJECT) || !!roots[0].querySelector(KNOWN);
      if (!known && (text.length < 15 || text.length > 8000 || !aboutCookies(text) || !answerable(roots))) return null;
      return { el, roots, float: floatingOf(el), text, known, named: true };
    }
    const f = floatingOf(el);
    if (!f) return null;
    if (r.width * r.height < innerWidth * innerHeight * 0.3) return null; // petit bandeau en bas : il ne bloque rien
    return { el, roots: [], float: f, text: '', frame: true };
  };
  // Dans un cadre (Sourcepoint, TrustArc…), le bandeau est souvent tout le document.
  const judgeFrameDoc = () => {
    const b = document.body;
    if (TOP || !b || !b.getClientRects().length) return null;
    const raw = b.innerText || '';
    const known = !!b.querySelector(REJECT) || !!b.querySelector(KNOWN);
    if (raw.length > 20000 || (!known && !(COOKIE.test(raw) || CONSENT.test(raw)))) return null;
    const roots = rootsOf(b);
    const text = textOf(roots);
    if (!known && (!aboutCookies(text) || !answerable(roots))) return null;
    return { el: b, roots, float: null, text, known, named: true, doc: true };
  };

  // ───────── Agir ─────────
  let done = false, acted = 0, settingsAt = 0, clicks = 0, lastClick = -1e9, toggled = false;
  const hiddenEls = new WeakSet(), vrais = new WeakSet();
  // Ce qui s'est vraiment passé, dit une fois par page (le meilleur constat remplace l'attente) :
  // cookie : refus cliqué, et le site a fermé lui-même son bandeau ; cookieAttente : refus cliqué, mais le bandeau est resté (il a été
  // masqué ensuite) ou la page a changé avant ; cookieMasque : aucun refus possible, bandeau masqué, rien accepté ; cookieEchec : resté là.
  let dit = '', bandeauVu = 0;
  const count = (quoi) => {
    if (dit) return;
    dit = quoi;
    try { chrome.runtime.sendMessage({ compte: { [quoi]: 1 } }).catch(() => {}); } catch (_) { /* extension rechargée */ }
  };
  let suivi = null;
  const parti = (el) => !el.isConnected || !shown(el) || (() => { const r = el.getBoundingClientRect(); return r.width < 2 || r.height < 2 || r.bottom <= 0 || r.right <= 0 || r.top >= innerHeight || r.left >= innerWidth; })();
  const suivre = (el) => { // le bandeau se ferme-t-il de lui-même après le refus ?
    if (dit) return;
    if (suivi) { suivi.el = el; return; }
    suivi = { el, t: performance.now(), n: 0 };
    const voir = () => {
      if (dit) return;
      const t = performance.now();
      if (hiddenEls.has(suivi.el) || hiddenEls.has(outerOf(suivi.el))) return count('cookieAttente'); // fermé par AstraBlocker, pas par le site
      suivi.n = parti(suivi.el) && t - bandeauVu > 600 ? suivi.n + 1 : 0;
      if (suivi.n >= 2) return count('cookie');
      if (t - suivi.t > 6000) return count('cookieAttente');
      setTimeout(voir, 400);
    };
    setTimeout(voir, 400);
  };
  // La page se recharge ou change juste après le refus : sur les pages de Google c'est leur réponse normale, ailleurs on ne sait pas.
  window.addEventListener('pagehide', () => { if (suivi && !dit) count(GOOGLE || parti(suivi.el) ? 'cookie' : 'cookieAttente'); });
  const tellParent = (what) => { if (!TOP) try { window.parent.postMessage({ astraCookies: what }, '*'); } catch (_) { /* rien */ } };
  // Le bandeau reprend parfois le clavier en se fermant : rendu au champ où l'on était déjà en train d'écrire.
  const keepField = () => {
    const a = document.activeElement;
    if (!a || !a.matches('input,textarea')) return;
    setTimeout(() => {
      const n = document.activeElement;
      if (a.isConnected && n !== a && (!n || !n.matches('input,textarea,select,[contenteditable="true"]'))) a.focus({ preventScroll: true });
    }, 60);
  };
  const click = (b) => {
    keepField();
    clicked.add(b);
    const t = labelOf(b);
    for (const x of b.querySelectorAll('button,[role="button"],a,input')) if (labelOf(x) === t && !leaves(x)) { b = x; clicked.add(x); break; }
    clicks++;
    lastClick = performance.now();
    b.click();
  };
  const hide = (el) => {
    const t = outerOf(el);
    if (hiddenEls.has(t)) return;
    hiddenEls.add(t);
    t.style.setProperty('display', 'none', 'important');
    t.setAttribute('data-astra-cookies', '');
    // Fenêtre modale : même invisible, elle garderait toute la page inerte (ni clic, ni saisie). Elle est fermée.
    const modales = [t, el];
    for (const r of rootsOf(t)) modales.push(...r.querySelectorAll('dialog[open]'));
    for (const d of modales) if (d.tagName === 'DIALOG' && d.open) { try { d.close(); } catch (_) { /* rien */ } }
    document.dispatchEvent(new CustomEvent('astrablocker-libre')); // garde.js : les champs de la page sont rendus
  };
  // Dans un cadre de gestionnaire, c'est la page qui voit le cadre se fermer : elle fait le constat.
  const refused = (c) => { acted = performance.now(); if (TOP) suivre(c.float || c.el); else tellParent('refus'); unlockSoon(); };

  const check = () => {
    timer = 0;
    if (done) return;
    const now = performance.now();
    const cands = [];
    lireDUnTrait(() => { for (const el of pending) {
      const n = (tries.get(el) || 0) + 1;
      tries.set(el, n);
      if (n > 80) {
        pending.delete(el);
        if (vrais.has(el) && !acted && !parti(el)) count('cookieEchec');
        continue;
      }
      const c = judge(el);
      if (c) cands.push(c);
    } });
    if (GOOGLE) { if (document.body) cands.push({ el: document.body, roots: [document.body], float: null, text: '', google: true }); }
    else { const d = judgeFrameDoc(); if (d) cands.push(d); }
    // Le plus grand bandeau l'emporte sur ses morceaux.
    const list = cands.filter((c) => !cands.some((o) => o.el !== c.el && !o.frame && (o.float || o.doc || o.known) && o.el.contains(c.el)));
    for (const c of list) if (!firstSeen.has(c.el)) firstSeen.set(c.el, now);
    const real = (c) => !c.frame && !c.google && (c.float || c.doc || c.known);
    for (const c of list) if (real(c) && c.float && !hiddenEls.has(outerOf(c.float)) && acceptIn(c.roots)) { bandeauVu = now; vrais.add(c.el); }

    // 1. Un refus.
    for (const c of list) {
      if (c.frame || clicks >= 10 || !(c.float || c.doc || c.named || c.google)) continue;
      const b = bestNo(c.roots);
      if (b) { click(b); refused(c); return later(400); }
    }
    if (!mur && list.some((c) => real(c) && acceptIn(c.roots) && payant(c.roots))) mur = true;
    // 2. Cases décochées puis « Enregistrer » (bandeau à choix, ou panneau ouvert par « Paramètres »).
    for (const c of list) {
      if (mur || !real(c) || clicks >= 10) continue;
      const save = firstBy(c.roots, SAVE);
      if (!save) continue;
      const toggles = [...each(c.roots, TOGGLES)];
      if (!toggles.length && !settingsAt && !toggled) continue;
      toggled = toggled || toggles.length > 0;
      for (const t of toggles) { try { t.click(); } catch (_) { /* rien */ } }
      setTimeout(() => { if (usable(save)) { click(save); refused(c); } }, 250);
      return later(900);
    }
    // 3. « Paramètres » : une seule fois, sur un vrai bandeau.
    if (!mur && !settingsAt && !acted && clicks < 10) {
      for (const c of list) {
        if (!real(c) || (!c.known && c.text.length < 60) || now - firstSeen.get(c.el) < 600) continue;
        const s = firstBy(c.roots, SETTINGS, SETTINGS_SEL);
        if (!s) continue;
        click(s);
        settingsAt = now;
        return later(700);
      }
    }
    // 4. Aucun refus possible : bandeau masqué sans rien accepter (après un court délai, le temps qu'il s'affiche
    //    en entier ; plus long si « Paramètres » vient d'être ouvert).
    for (const c of list) {
      if (c.google || now - lastClick < 1500 || (!c.frame && !c.known && c.text.length < 60)) continue; // petit bouton « cookies » : il ne gêne pas
      if (c.frame ? !c.float : !(c.float || c.doc)) continue; // bandeau dans le cours de la page : il ne gêne pas
      if (c.float && hiddenEls.has(outerOf(c.float))) continue;
      if (!c.frame && acted && !acceptIn(c.roots)) continue;
      const wait = c.frame ? 6000 : settingsAt ? Math.max(1800, 4500 - (now - settingsAt)) : 1800;
      if (now - firstSeen.get(c.el) < wait) continue;
      if (c.doc) { tellParent('mur'); stop(); return; }
      hide(c.float);
      acted = now; if (!suivi) count('cookieMasque'); unlockSoon();
    }
    if (list.length || pending.size) later(500);
  };

  // ───────── Débloquer la page ─────────
  // Seulement après un bandeau traité ici (ou dans un cadre de gestionnaire de cette page).
  const unlock = () => {
    const de = document.documentElement, body = document.body;
    if (!body) return;
    const set = (el, p, v) => el.style.setProperty(p, v, 'important');
    // Défilement coupé : corps fixé (avec le décalage de la page), ou overflow hidden.
    const bs = css(body);
    if (bs.position === 'fixed') {
      const y = -parseFloat(bs.top) || 0;
      set(body, 'position', 'static'); set(body, 'top', 'auto');
      if (y > 0) scrollTo(0, y);
    }
    const tall = Math.max(de.scrollHeight, body.scrollHeight) > innerHeight + 40;
    for (const el of [de, body]) {
      const s = css(el);
      if (tall && /hidden|clip/.test(s.overflowY)) set(el, 'overflow-y', 'auto');
      if (s.pointerEvents === 'none') set(el, 'pointer-events', 'auto');
      if (/blur/.test(s.filter)) set(el, 'filter', 'none');
      if (el.hasAttribute('inert')) el.removeAttribute('inert');
    }
    // Contenu flouté, rendu inerte ou sans clics (deux premiers niveaux, et le contenu principal).
    const kids = [...body.children];
    const layer = new Set(kids.concat(...kids.map((k) => [...k.children])).slice(0, 600));
    for (const m of document.querySelectorAll('main,[role="main"],#main,#content,#app,#root,#__next,#page,#wrapper')) layer.add(m);
    for (const el of layer) {
      if (hiddenEls.has(el) || el.closest('[data-astra-cookies]')) continue;
      if (el.hasAttribute('inert')) el.removeAttribute('inert');
      const s = css(el);
      const inFlow = s.position !== 'fixed' && s.position !== 'absolute';
      if (!inFlow) continue;
      const r = el.getBoundingClientRect();
      const big = r.width > innerWidth * 0.5 && r.height > innerHeight * 0.4;
      if (big && /blur/.test(s.filter)) set(el, 'filter', 'none');
      if (big && s.pointerEvents === 'none') set(el, 'pointer-events', 'auto');
    }
    // Page rendue inerte plus bas dans sa structure : une grande zone visible, ou celle qui porte la recherche. Les petits
    // blocs inertes (menus fermés, diapositives cachées) sont ceux du site : laissés tels quels.
    for (const el of document.querySelectorAll('[inert]')) {
      if (el.closest('[data-astra-cookies]')) continue;
      const r = el.getBoundingClientRect();
      if (r.right <= 0 || r.left >= innerWidth || r.width < innerWidth * 0.5 || !shown(el)) continue;
      if (r.height > innerHeight * 0.4 || el.querySelector('input[type="search"],[role="search"],main,[role="main"]')) el.removeAttribute('inert');
    }
    // Voile plein écran resté seul (sans texte, image ni vidéo) : au centre de l'écran, ou posé par-dessus la page.
    const veil = (el) => {
      if (!el || el === body || el === de || hiddenEls.has(el)) return false;
      const s = css(el);
      if ((s.position !== 'fixed' && s.position !== 'absolute') || s.display === 'none' || s.visibility === 'hidden') return false;
      const r = el.getBoundingClientRect();
      if (r.width < innerWidth * 0.85 || r.height < innerHeight * 0.85) return false;
      return norm(el.innerText).length <= 30 && !el.querySelector('img,video,canvas,iframe,input,textarea,select,svg,object,embed');
    };
    for (let k = 0; k < 4; k++) {
      let found = null;
      for (let e = document.elementFromPoint(innerWidth / 2, innerHeight / 2), i = 0; e && e !== body && i < 8; e = e.parentElement, i++) {
        if (veil(e)) { found = e; break; }
      }
      if (!found) break;
      hide(found);
    }
    for (const el of kids) {
      if (!veil(el)) continue;
      const s = css(el);
      const tint = /blur/.test(s.backdropFilter || '') || /rgba?\([^)]*\)/.test(s.backgroundColor) && !/rgba\([^)]*,\s*0(\.0+)?\)$/.test(s.backgroundColor) && s.backgroundColor !== 'transparent';
      if (tint && (parseInt(s.zIndex, 10) || 0) >= 10) hide(el);
    }
  };
  let unlocks = [];
  const unlockSoon = () => {
    unlocks.forEach(clearTimeout);
    unlocks = [300, 1000, 2000, 3500, 6000].map((ms) => setTimeout(() => auCalme(unlock), ms)); // auCalme : jamais bloquant
  };

  // Cadre de gestionnaire de cette page : refusé dedans (« refus »), ou sans refus possible (« mur ») : masqué ici.
  window.addEventListener('message', (e) => {
    const d = e.data;
    if (!d || typeof d !== 'object' || (d.astraCookies !== 'mur' && d.astraCookies !== 'refus') || !e.source) return;
    const f = [...document.querySelectorAll('iframe')].find((x) => { try { return x.contentWindow === e.source; } catch (_) { return false; } });
    const fl = f && floatingOf(f);
    if (d.astraCookies === 'refus' && f) { if (TOP) suivre(fl || f); else tellParent('refus'); }
    if (!fl) return;
    if (d.astraCookies === 'mur') {
      hide(fl === f || norm(fl.innerText).length <= 400 ? fl : f);
      if (TOP) count('cookieMasque');
    }
    acted = performance.now();
    unlockSoon();
  });

  // ───────── Surveiller ─────────
  // Seuls les éléments ajoutés à la page sont examinés ; un bandeau repéré est suivi jusqu'à sa réponse.
  // Juste après un affichage, la mise en page est à jour : la consulter ne coûte presque rien. Onglet caché : au plus tard une demi-seconde après.
  // Avant le tout premier affichage, il n'y a pas de bandeau à voir : interroger la page l'obligerait à se calculer deux fois.
  const ensuite = window.scheduler && scheduler.postTask ? (f) => { scheduler.postTask(f, { priority: 'user-blocking' }).catch(() => {}); } : (f) => setTimeout(f, 0);
  const auCalme = (f) => {
    let fait = false;
    const go = () => { if (fait) return; fait = true; try { f(); } catch (_) { /* jamais bloquant */ } };
    requestAnimationFrame(() => ensuite(go));
    setTimeout(go, TOP && !document.hidden ? 1200 : 500);
  };
  let timer = 0;
  const later = (ms) => { if (!timer && !done) timer = setTimeout(() => auCalme(check), ms); };
  // Pendant le chargement, la page arrive en dizaines de morceaux. Les lire chacun à leur arrivée obligeait le navigateur à recalculer
  // toute la mise en page à chaque fois (jusqu'à 0,2 s de calcul sur une grosse page) : ils sont notés, puis lus ensemble.
  const arrives = new Set();
  let lecture = 0;
  // Élément posé vide (ou inventé par le site) : seul cas où une racine fantôme peut y porter tout un bandeau.
  const creux = (n) => { const c = n.firstChild; return !c || n.localName.includes('-') || (c === n.lastChild && c.nodeType === 3 && !c.data.trim()); };
  const fantomes = () => { for (const n of arrives) if (n.isConnected && creux(n) && shadowOf(n)) add(n); arrives.clear(); };
  const lireArrives = () => lireDUnTrait(() => {
    lecture = 0;
    if (done) return;
    const before = pending.size;
    const neufs = new Set();
    for (const n of arrives) if (n.isConnected && !JAMAIS.test(n.localName)) neufs.add(n);
    arrives.clear();
    const courts = new Map();
    const court = (n) => { let v = courts.get(n); if (v === undefined) courts.set(n, v = !depasse(n, 200000)); return v; };
    // Un élément ajouté dans un autre, ajouté lui aussi, est déjà fouillé avec lui : il n'est pas relu (sauf dans un bloc énorme).
    const couverts = new Map(), hauts = new Set(); // hauts : ceux que rien d'ajouté ne contient, fouillés en entier
    const couvert = (n) => {
      let v = couverts.get(n);
      if (v !== undefined) return v;
      const chemin = [];
      for (let d = n; ;) {
        chemin.push(d);
        let p = d.parentNode;
        while (p && !neufs.has(p)) p = p.parentNode;
        if (!p) { v = false; hauts.add(d); break; }
        const w = couverts.get(p);
        if (w !== undefined) { v = w || court(p); break; }
        d = p;
      }
      // Du plus haut vers le plus bas.
      for (let k = chemin.length - 1; k >= 0; k--) {
        if (k < chemin.length - 1) v = v || court(chemin[k + 1]);
        couverts.set(chemin[k], v);
      }
      return v;
    };
    for (const n of neufs) {
      const c = couvert(n);
      if (hauts.has(n)) consider(n);
      else if (n.parentNode === document.body || (creux(n) && shadowOf(n))) add(n);
      if (c) continue;
      if (court(n) && WORDS.test(n.textContent)) deep(n);
    }
    if (pending.size !== before) later(100);
  });
  const mo = new MutationObserver((records) => {
    for (const r of records) { const l = r.addedNodes; for (let i = 0; i < l.length; i++) if (l[i].nodeType === 1) arrives.add(l[i]); }
    if (arrives.size && !lecture) lecture = setTimeout(() => auCalme(lireArrives), 80);
  });
  const stop = () => { done = true; mo.disconnect(); clearTimeout(timer); clearTimeout(lecture); pending.clear(); arrives.clear(); };
  const watch = () => {
    if (!document.documentElement) return void setTimeout(watch, 10);
    mo.observe(document.documentElement, { childList: true, subtree: true });
    scanAll();
    later(200);
  };
  // Toute la page relue : après un affichage, pas juste avant.
  const rescan = () => auCalme(() => { if (!done) { scanAll(); later(100); } });
  const surveiller = () => {
    watch();
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', rescan, { once: true });
    if (document.readyState !== 'complete') window.addEventListener('load', () => { rescan(); setTimeout(rescan, 3000); }, { once: true });
    // Le bandeau arrive dans les premières secondes : au-delà de 30 s (ou 8 s après une réponse), on ne surveille plus.
    const end = setInterval(() => {
      const t = performance.now();
      if (done || (t > 30000 && (!acted || t - acted > 8000))) { clearInterval(end); stop(); }
    }, 1000);
  };
  // Cadre intégré à la page (vidéo, message, carte) : il n'y a presque jamais de bandeau dedans, et une page en porte souvent plusieurs.
  // Tant que rien n'y parle de cookies, un simple coup d'œil deux fois par seconde au plus, et seulement s'il a changé. Le cadre d'un
  // gestionnaire est surveillé tout de suite.
  const isoles = new Set(); // composants isolés du cadre : rien ne signale leur arrivée ni ce qu'ils reçoivent, leur texte est donc relu
  const isoleParle = (tout) => {
    const l = document.body.children;
    for (let i = 0; i < l.length && i < 60; i++) { const s = shadowOf(l[i]); if (s) isoles.add(s); }
    if (tout) for (const e of document.body.getElementsByTagName('*')) if (creux(e)) { const s = shadowOf(e); if (s) isoles.add(s); }
    for (const s of isoles) if (MOTS.test(s.textContent)) return true;
    return false;
  };
  const parleDeCookies = () => {
    const b = document.body;
    if (b.querySelector(KNOWN) || b.querySelector(REJECT)) return true;
    const marche = document.createTreeWalker(b, NodeFilter.SHOW_TEXT);
    for (let x; (x = marche.nextNode());) if (MOTS.test(x.data) && x.parentElement && !MUETS.test(x.parentElement.tagName)) return true;
    return false;
  };
  if (TOP || GOOGLE || CMP_FRAME.test(location.href + ' ' + window.name)) surveiller();
  else {
    let change = true;
    const guet = new MutationObserver(() => { change = true; });
    guet.observe(document, { childList: true, subtree: true, characterData: true });
    const regard = () => {
      if (document.readyState === 'loading' || !document.body || innerWidth < 100 || innerHeight < 40) return; // pas encore là, ou invisible
      const avant = change;
      change = false;
      if (!isoleParle(avant) && !(avant && parleDeCookies())) return;
      fin();
      surveiller();
    };
    const tic = setInterval(() => { regard(); if (performance.now() > 30000) fin(); }, 500);
    const fin = () => { clearInterval(tic); guet.disconnect(); };
    document.addEventListener('DOMContentLoaded', () => setTimeout(regard, 50), { once: true });
  }
})();
