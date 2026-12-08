// AstraBlocker — bandeaux de cookies refusés tout seuls (monde isolé de l'extension, chaque cadre).
// Clique le bouton « Tout refuser » (ou « Continuer sans accepter ») des gestionnaires de consentement courants :
// OneTrust, Didomi, Cookiebot, Sourcepoint, Quantcast, Usercentrics, Axeptio, tarteaucitron, consentmanager,
// Commanders Act, Sirdata, TrustArc, CookieYes, Complianz, Osano, iubenda, Termly, Google… Jamais « Accepter » :
// sans bouton de refus visible, le bandeau reste là et l'utilisateur choisit. Rien n'est envoyé nulle part.
(() => {
  'use strict';
  if (window.__astraCookies) return;
  window.__astraCookies = true;

  // Boutons de refus propres à chaque gestionnaire (noms exacts, jamais ceux d'un site).
  const REJECT = [
    '#onetrust-reject-all-handler',
    '#didomi-notice-disagree-button',
    '.didomi-continue-without-agreeing',
    '#CybotCookiebotDialogBodyButtonDecline',
    '#CybotCookiebotDialogBodyLevelButtonLevelOptinDeclineAll',
    'button.sp_choice_type_13',
    '#axeptio_btn_dismiss',
    '#tarteaucitronAllDenied2',
    '.cmpboxbtnno',
    '#truste-consent-required',
    '.cky-btn-reject',
    '.cmplz-btn.cmplz-deny',
    '.osano-cm-denyAll',
    '.iubenda-cs-reject-btn',
    '[data-tid="banner-decline"]',
    '#cookie_action_close_header_reject',
    '.fc-cta-do-not-consent',
    'button[data-testid="uc-deny-all-button"]',
  ].join(',');
  // Gestionnaires sans identifiant fixe pour le refus : on lit le texte des boutons, dans leur bandeau seulement.
  const BOXES = [
    '.qc-cmp2-container', '#qc-cmp2-container', '#sd-cmp', '#footer_tc_privacy', '#popin_tc_privacy', '.klaro',
    'ytd-consent-bump-v2-lightbox', 'tp-yt-paper-dialog.ytd-consent-bump-v2-lightbox',
  ].join(',');
  const SAYS_NO = /^(tout refuser|refuser tout|tout rejeter|rejeter tout|je refuse|refuser|refuser et fermer|continuer sans accepter|ne pas autoriser|reject all|reject|decline all|decline|i disagree|disagree|do not consent|alle ablehnen|ablehnen|rechazar todo|rifiuta tutto)$/i;
  // Page de consentement de Google et YouTube (consent.google.*, consent.youtube.com) : tout le document compte.
  const GOOGLE = /^consent\.(google\.[a-z.]+|youtube\.com)$/.test(location.hostname);
  const SHADOW_HOSTS = '#usercentrics-root,#usercentrics-cmp-ui';

  const visible = (el) => el && !el.disabled && el.getClientRects().length > 0 && getComputedStyle(el).visibility !== 'hidden';
  const norm = (s) => String(s || '').replace(/\s+/g, ' ').trim();
  const saysNo = (el) => [el.textContent, el.getAttribute('aria-label')].some((s) => { const t = norm(s); return t.length < 40 && SAYS_NO.test(t); });
  const rootOf = (host) => {
    try { return chrome.dom && chrome.dom.openOrClosedShadowRoot ? chrome.dom.openOrClosedShadowRoot(host) : host.shadowRoot; } catch (_) { return null; }
  };

  const byText = (root) => {
    for (const b of root.querySelectorAll('button,[role="button"],a[href="#"],a:not([href])')) if (saysNo(b) && visible(b)) return b;
    return null;
  };

  // Seuls les éléments ajoutés à la page sont examinés (une page qui bouge sans arrêt ne coûte presque rien) ;
  // un bandeau repéré est surveillé jusqu'à ce que son bouton de refus soit visible.
  const ANY = [REJECT, BOXES, SHADOW_HOSTS].join(',');
  const DENY_UC = 'button[data-testid="uc-deny-all-button"]';
  const seen = new Set();
  const consider = (el) => {
    if (el.nodeType !== 1) return;
    if (el.matches(ANY)) seen.add(el);
    if (el.firstElementChild) for (const x of el.querySelectorAll(ANY)) seen.add(x);
  };
  const scanAll = () => { if (document.documentElement) consider(document.documentElement); };
  const find = () => {
    for (const el of seen) {
      if (!el.isConnected) { seen.delete(el); continue; }
      let b = null;
      if (el.matches(REJECT)) b = el;
      else if (el.matches(SHADOW_HOSTS)) { const r = rootOf(el); b = r && r.querySelector(DENY_UC); }
      else b = byText(el);
      if (visible(b)) return b;
    }
    if (GOOGLE && document.body) return byText(document.body);
    return null;
  };

  let done = false;
  let timer = 0;
  let poll = 0;
  const stop = () => { done = true; mo.disconnect(); clearTimeout(timer); clearInterval(poll); seen.clear(); };
  const check = () => {
    timer = 0;
    if (done) return;
    const b = find();
    if (!b) {
      // Bandeau présent mais bouton pas encore affiché (animation, chargement) : nouvel essai toutes les 500 ms.
      if ((seen.size || GOOGLE) && !poll) poll = setInterval(check, 500);
      return;
    }
    stop();
    b.click();
    try { chrome.runtime.sendMessage({ compte: { cookie: 1 } }).catch(() => {}); } catch (_) { /* extension rechargée */ }
  };
  const soon = () => { if (!timer && !done) timer = setTimeout(check, 200); };
  const mo = new MutationObserver((records) => {
    const before = seen.size;
    for (const r of records) for (const n of r.addedNodes) consider(n);
    if (seen.size !== before || GOOGLE) soon();
  });
  const watch = () => {
    if (!document.documentElement) return void setTimeout(watch, 10);
    mo.observe(document.documentElement, { childList: true, subtree: true });
    scanAll();
    soon();
  };
  watch();
  // Bandeaux déjà présents dans le code de la page : relus quand elle est prête.
  document.addEventListener('DOMContentLoaded', () => { scanAll(); soon(); }, { once: true });
  window.addEventListener('load', () => { scanAll(); soon(); }, { once: true });
  // Le bandeau arrive dans les premières secondes : au-delà, on ne surveille plus la page.
  setTimeout(() => { if (!done) { scanAll(); check(); stop(); } }, 30000);
})();
