// AstraBlocker — fausses alertes Windows (dans la page).
// « Votre ordinateur est bloqué, appelez Microsoft », faux antivirus qui trouve cinq virus, fausse vérification « Je ne suis pas un
// robot » qui fait coller une commande dans Windows : ces pages changent d'adresse plusieurs fois par jour, aucune liste ne les suit.
// Elles sont donc reconnues à ce qu'elles disent et font. Aucun site ne peut examiner ni bloquer un ordinateur.
// La page n'est lue que si elle est petite, si son titre fait peur ou si elle force le plein écran ou une boîte d'alerte : une vraie
// page fournie n'est jamais lue. Un article qui explique l'arnaque a des liens et la nomme : il est laissé tranquille.
(() => {
  'use strict';
  if (window.__astraAlertes) return;
  window.__astraAlertes = true;
  const cadre = window !== window.top;
  const sain = (t) => t.normalize('NFKD').replace(/[\u0300-\u036f\u200b-\u200f\u2060\ufeff\u00ad]/g, '').replace(/[’‘`]/g, '\'').replace(/\s+/g, ' ').toLowerCase();
  const TITRE = /defender|windows|microsoft|securi|virus|alert|warning|avertissement|error|erreur|infect|bloque|blocked|locked|support|verif|robot|human|just a moment|instant|0x[0-9a-f]{3}/;
  const MARQUE = /\b(?:windows|microsoft|defender|mcafee|norton|avast|kaspersky|bitdefender|macos|apple (?:support|security|care))\b/;
  const MENACE = new RegExp(['trojan', 'cheval de troie', 'chevaux de troie', 'spyware', 'logiciels? (?:espions?|malveillants?)', 'malware', 'ransomware', 'pornograph', 'zeus',
    '(?:ordinateur|pc|appareil|systeme|windows|acces|computer|system|device|access|toegang|rechner|zugriff|equipo)[^.!?]{0,60}(?:bloque|verrouille|infecte|pirate|compromis|suspendu|en danger|blocked|locked|infected|hacked|compromised|disabled|suspended|at risk|geblokkeerd|besmet|gesperrt|infiziert|bloqueado|infectado)',
    '(?:virus|menaces?|threats?|bedreigingen|viren)[^.!?]{0,40}(?:detecte|trouve|detected|found|gevonden|gefunden)', '(?:error|erreur|fehler)[^.!?]{0,20}(?:0x|#|code)'].join('|'));
  // « Ne fermez pas cette page », et l'ordre d'appeler.
  const RESTER = new RegExp(['n\'?(?:eteignez|arretez|fermez|redemarrez|ignorez) pas', 'ne pas (?:eteindre|fermer|redemarrer|ignorer|arreter)', 'ne (?:fermez|redemarrez) pas',
    '(?:do not|don\'t) (?:close|shut|restart|ignore|turn off|power|use)', 'sluit (?:dit|deze|uw)[^.!?]{0,30} niet', '(?:schalten|schliessen|starten) sie[^.!?]{0,40}nicht', 'no (?:apague|cierre|reinicie)'].join('|'));
  const APPELER = new RegExp(['(?:appelez|contactez|telephonez|joignez)[^.!?]{0,60}(?:support|assistance|technicien|microsoft|windows|immediatement|numero|maintenant|urgence)',
    '(?:call|contact)[^.!?]{0,60}(?:support|technician|microsoft|windows|immediately|now|toll|helpline)', 'bel (?:nu|direct|onmiddellijk|microsoft)', 'rufen sie', 'llame'].join('|'));
  // Affirmé, pas demandé : « Votre PC est bloqué ? » est l'accroche d'un vrai dépanneur.
  const BLOQUE = /(?:ordinateur|pc|acces|computer|access|windows|systeme|system)[^.!?]{0,60}(?:a ete|est|has been|is|was) (?:temporairement |temporarily )?(?:bloque|verrouille|suspendu|desactive|blocked|locked|suspended|disabled)(?![^.!]{0,30}\?)/;
  const NUMERO = /(?:\+|\(|\b)\d{1,4}\)?(?:[ .\-/()\u00a0]{0,3}\d{1,4}){2,6}(?!\d)/g;
  const PARLE = /arnaque|escroc|escroquerie|fausses? (?:alerte|page|fenetre)|faux (?:support|message|technicien)|\bscams?\b|scammer|fake (?:alert|virus|pop|page|warning|captcha|support)|clickfix|oplichting|nepmelding|betrug|estafa|astrablocker/;
  const PC = /\b(?:votre|vos|your|uw|je|ihr|su|this|cet?) (?:pc|ordinateur|appareil|systeme|windows|computer|system|device|abonnement|subscription|licence|license|antivirus|rechner|equipo)\b/;
  const COMPTE = /(?:\b\d{1,3}|\b(?:un|deux|trois|quatre|cinq|plusieurs|two|three|four|five|several|multiple))\)? (?:virus|menaces|threats|trojans?|malwares?|viruses|logiciels malveillants|infections?|problemes?|bedreigingen)\b[^.!?]{0,40}(?:detecte|trouve|detected|found|gevonden)|(?:detecte|trouve|detected|found)[^.!?]{0,20}(?:\b\d{1,3}|\b(?:cinq|five|trois|three|plusieurs|multiple|several)) (?:virus|menaces|threats|trojans?|viruses|malwares?|infections?)\b/;
  const NETTOYER = /\b(?:nettoyer|supprimer|reparer|analyser|renouveler|telecharger|proteger|scanner|clean|remove|repair|scan|renew|fix|download|protect|update)\b/;
  const EXECUTER = /(?:\bwin(?:dows)?\b|⊞|\bwin key\b)(?: (?:key|button|logo))?(?: ?\+ ?| et (?:la touche )?| and (?:the )?| )["'«“ ]*r\b|touche windows[^.!?]{0,20}\br\b|windows (?:key|button)[^.!?]{0,20}\br\b|(?:ouvrez|open|lancez|launch)[^.!?]{0,30}(?:powershell|terminal|\bcmd\b|invite de commandes|command prompt|run dialog|fenetre executer)/;
  const COLLER = /ctrl ?\+? ?v\b|\bcmd ?\+? ?v\b|\bcollez?\b|\bpaste\b|\bplakken\b/;
  const ROBOT = /\brobot|captcha|\bhuman\b|\bhumain|cloudflare|verification (?:steps|humaine)|etapes? de verification/;
  const VRAIS = /(?:^|\.)(?:microsoft\.com|windows\.com|office\.com|live\.com|microsoftonline\.com|apple\.com|mcafee\.com|norton\.com|avast\.com|avg\.com|kaspersky\.[a-z]+|bitdefender\.[a-z]+|eset\.com|malwarebytes\.com|google\.[a-z.]+|bing\.com|youtube\.com|facebook\.com|reddit\.com|x\.com|twitter\.com|github\.com)$/;
  if (VRAIS.test(location.hostname)) return;

  // null, ou « appel » (faux support), « virus » (faux antivirus), « commande » (commande à coller). « force » : la page a forcé le plein
  // écran ou une boîte d'alerte, ce qu'un article ne fait pas.
  const juger = (texte, titre, liens, tel, force) => {
    const t = sain(titre + ' . ' + texte);
    if ((PARLE.test(t) && !force) || liens >= (force ? 40 : 14)) return null;
    if (EXECUTER.test(t) && COLLER.test(t) && ROBOT.test(t) && t.length < 6000) return 'commande';
    if (!MARQUE.test(t) || !MENACE.test(t)) return null;
    const numero = tel || (t.match(NUMERO) || []).some((n) => { const c = n.replace(/\D/g, ''); return c.length > 8 && c.length < 16; });
    const rester = RESTER.test(t), appeler = APPELER.test(t);
    if (t.length < 15000 && (force ? rester || appeler : numero && appeler && (rester || BLOQUE.test(t)))) return 'appel';
    if (COMPTE.test(t) && PC.test(t) && NETTOYER.test(t) && t.length < 5000) return 'virus';
    return null;
  };

  let fini = false, laisse = false, force = false, dernier = '', essais = 0;
  const liensVrais = () => {
    const vus = new Set();
    for (const a of document.links) { const h = a.getAttribute('href') || ''; if (h && !/^(?:#|javascript:|tel:|mailto:)/i.test(h)) vus.add(a.href.split('#')[0]); if (vus.size > 40) break; }
    vus.delete(location.href.split('#')[0]);
    return vus.size;
  };
  // Lecture bornée : au-delà de 2 500 éléments ce n'est plus une page d'alerte, sauf si elle s'est trahie autrement.
  const regarder = (enPlus = '') => {
    if (fini || laisse || document.hidden || !document.body) return false;
    const n = document.getElementsByTagName('*').length, titre = document.title || '';
    if (n > (force || enPlus || TITRE.test(sain(titre)) ? 12000 : 2500)) return false;
    const etat = n + ' ' + document.body.textContent.length + titre;
    if (!force && !enPlus && etat === dernier) return false;
    dernier = etat;
    if (cadre && (innerWidth < 500 || innerHeight < 320)) return false;
    const quoi = juger((document.body.innerText || '').slice(0, 20000) + ' . ' + enPlus, titre, liensVrais(), !!document.querySelector('a[href^="tel:"]'), force || (!!enPlus && [MENACE, RESTER, APPELER].some((x) => x.test(sain(enPlus)))));
    if (!quoi) return false;
    fini = true;
    const dire = (pret) => chrome.runtime.sendMessage({ fausseAlerte: quoi, pret, l: innerWidth, h: innerHeight, d: cadre ? '' : document.referrer }).then((r) => {
      if (r === 'vider') location.replace('about:blank');
      else if (r === 'laisser') { laisse = true; fini = false; }
      // La page est quittée sans son « Voulez-vous vraiment quitter ? » (garde.js).
      else if (r === 'quitter') { document.dispatchEvent(new CustomEvent('astrablocker-quitter')); return dire(true); }
    });
    dire(false).catch(() => {});
    return true;
  };
  // Page au repos, et juste après un affichage : lire son texte ne l'oblige alors pas à se recalculer.
  const auRepos = window.requestIdleCallback ? (f) => requestIdleCallback(f, { timeout: 1200 }) : (f) => setTimeout(f, 50);
  const repos = (f) => auRepos(() => {
    let fait = false;
    const go = () => { if (!fait) { fait = true; f(); } };
    requestAnimationFrame(() => (window.scheduler && scheduler.postTask ? scheduler.postTask(go, { priority: 'user-blocking' }).catch(() => {}) : setTimeout(go, 0)));
    setTimeout(go, 300);
  });
  const plusTard = () => { if (!fini && !laisse && essais++ < 12) repos(() => regarder()); };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', plusTard, { once: true }); else plusTard();
  for (const ms of [1500, 4000, 9000]) setTimeout(plusTard, ms);
  document.addEventListener('fullscreenchange', () => { if (document.fullscreenElement === document.documentElement || document.fullscreenElement === document.body) { force = true; plusTard(); } }, true);
  document.addEventListener('visibilitychange', () => { if (!document.hidden) plusTard(); });
  // Boîte d'alerte demandée par la page (garde.js) : elle fige tout, le texte est donc jugé avant qu'elle s'affiche.
  document.addEventListener('astrablocker-boite', (e) => { if (fini || regarder(String(e.detail || '').slice(0, 2000))) e.preventDefault(); });
})();
