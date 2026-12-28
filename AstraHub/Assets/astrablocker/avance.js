// AstraBlocker — la page suivante, préparée (accélérateur).
// La souris s'arrête sur un lien du même site, ou le bouton s'enfonce : le navigateur demande déjà la page (« speculation rules »). Au
// clic, elle est là. Seul son texte est demandé : rien n'y tourne avant le clic. Un seul lien est regardé, celui sous la souris.
// Le site voit cette demande comme une visite : jamais de lien qui agit (déconnexion, panier, suppression…), ni de banque, d'impôts,
// de messagerie, de box ou de page de connexion. Dans le doute, on ne prépare pas : on n'y perd que du temps.
const preparable = (() => {
  'use strict';
  // Sites qui changent de page sans en charger une (préparer n'y sert à rien), ou trop personnels.
  const EXCLUS = /(^|\.)(youtube(-nocookie)?|twitch|facebook|messenger|instagram|threads|x|twitter|tiktok|reddit|linkedin|pinterest|whatsapp|telegram|discord|spotify|deezer|netflix|disneyplus|primevideo|canalplus|github|notion|figma|claude|chatgpt|openai|office|live|microsoft|microsoftonline|apple|icloud|google)\.[a-z.]{2,6}$/;
  const SENSIBLE = /bank|banq|banc(a|o)|credit|epargne|\bpay(?!s)|pay(pal|ment|lib|plug)|wallet|bourse|crypto|gouv|\bgov\b|impot|ameli|\bcaf\.|mutuel|assur|sante|health|doctolib|login|signin|oauth|\bauth(?!or|en)|\bsso\b|account|compte|secure|\badmin|(?<!daily)mail|intranet/;
  const MAISON = /^[\d.]+$|^\[|^[^.]+$|\.(local|lan|home|internal|box)$/;
  // Lien qui agit : ces mots n'importe où…
  const PARTOUT = /log-?(out|off)|sign-?(out|off)|deconn|disconnect|delete|supprim|desinscri|desabonn|unsubscri|checkout|add-?_?to-|panier|token|nonce|csrf|passw|[?&](action|do|cmd|act|op|task|goto)=|\.(zip|rar|7z|exe|msi|apk|dmg|iso|pdf|docx?|xlsx?|mp[34]|mkv|torrent)$/;
  // … et ces verbes au début ou à la fin d'un morceau de l'adresse : /vote/3 agit, pas /reportages ni /pays/france.
  const VERBES = '(log-?in|sign-?(in|up)|register|connexion|inscription|o?auth\\d?|authori[sz]e|authenticate|remove|suppr|retirer|add|ajout(er)?|cart|basket|wishlist|orders?|commander?|pay|payer|payment|paiement|buy|acheter|achat|subscribe|abonner|abonnement|confirm(er|ation)?|valid(er|ate|ation)|verif(y|ier|ication)|activ(er|ate|ation)|cancel|annuler|annulation|(up|down)?vote[rs]?|like|unlike|follow|unfollow|suivre|report|signaler|accept(er)?|refuse[rd]?|decline|download|telecharger|telechargement|export|invite|reset|(wp-)?admin|go|out|exit|redir(ect)?|set|switch|toggle|clear|vider|mark|send|envoyer|save|enregistrer|publish|publier|update|enable|disable|block|bloquer|renew|claim|redeem|join|rejoindre|leave|quit|quitter|stop|start|restart|reboot|run|hide|unhide|masquer|fav(ou?rite)?|favoris|flag|spam|ban|kick|mute|trash|undo|restore|(un)?install|submit|dismiss|close|(un)?lock)';
  const VERBE = new RegExp(`[/?&]${VERBES}([-_/?&=.]|$)|[-_=]${VERBES}([/?&.]|$)`);
  const NON = '[download],[onclick],[role="button"],[data-method],[data-confirm],[data-remote],[data-turbo-method],[rel~="nofollow" i],[rel~="sponsored" i]';
  const site = (h) => { h = h.toLowerCase(); return !EXCLUS.test(h) && !SENSIBLE.test(h) && !MAISON.test(h); };
  // « ici » : l'adresse de la page (location).
  const lien = (a, ici) => {
    let u;
    try { u = new URL(a.href); } catch (_) { return ''; }
    if (u.origin !== ici.origin || (u.pathname === ici.pathname && u.search === ici.search) || (a.target && a.target !== '_self')) return '';
    let texte = u.pathname + u.search;
    try { texte = decodeURIComponent(texte); } catch (_) {}
    texte = texte.replace(/([a-z])([A-Z])/g, '$1-$2').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase(); // addToCart → add-to-cart
    if (PARTOUT.test(texte) || VERBE.test(texte) || a.matches(NON)) return '';
    u.hash = '';
    return u.href;
  };
  return { site, lien };
})();
if (typeof module === 'object') module.exports = preparable;
else if (window === window.top && isSecureContext && preparable.site(location.hostname)) (() => {
  'use strict';
  const ATTENTE = 90, MAX = 20; // ms de pause sur le lien ; pages préparées au plus depuis une même page
  const faits = new Set(), posees = [];
  let minuterie = 0, visee = null, nombre = 0;
  // Interrupteur du panneau, et sites laissés tranquilles : relus à chaque lien, car ils changent aussi pendant que la page est ouverte.
  // Le service de fond n'est pas réveillé.
  const autorise = async () => {
    try {
      const { vite = {} } = await chrome.storage.local.get('vite');
      const h = location.hostname, t = vite.evite || {};
      return !vite.coupe && !Object.keys(t).some((s) => (h === s || h.endsWith('.' + s)) && Date.now() - t[s] < 7 * 86400000);
    } catch (_) { return false; } // extension rechargée ou retirée : cette page n'a plus rien à demander
  };
  const preparer = async (a) => {
    const url = preparable.lien(a, location);
    if (!url || faits.has(url) || nombre >= MAX) return;
    faits.add(url);
    if (!(await autorise()) || nombre >= MAX) { faits.delete(url); return; }
    nombre++;
    const s = document.createElement('script');
    s.type = 'speculationrules';
    s.textContent = JSON.stringify({ prefetch: [{ source: 'list', urls: [url], eagerness: 'immediate' }] });
    (document.head || document.documentElement).appendChild(s);
    posees.push([s, url]);
    if (posees.length > 4) { const [vieux, u] = posees.shift(); vieux.remove(); faits.delete(u); }
  };
  const lienDe = (ev) => (ev.isTrusted && ev.target.closest ? ev.target.closest('a[href]') : null);
  addEventListener('mouseover', (ev) => {
    const a = lienDe(ev);
    if (a === visee) return;
    clearTimeout(minuterie);
    visee = a;
    if (a) minuterie = setTimeout(preparer, ATTENTE, a);
  }, { capture: true, passive: true });
  addEventListener('pointerdown', (ev) => { const a = ev.button === 0 && lienDe(ev); if (a) { clearTimeout(minuterie); preparer(a); } }, { capture: true, passive: true });
})();
