// AstraBlocker — « Copier le lien propre » (service de fond et panneau).
// Retire d'un lien ce qui sert seulement à suivre les gens, et garde tout le reste : un paramètre inconnu n'est jamais retiré.
// Un lien de connexion, de paiement ou de téléchargement signé est rendu tel quel : y toucher le casserait.
'use strict';
const lienPropre = (() => {
  // Propres à un site, en plus des paramètres publicitaires connus partout (liens.json).
  const PAR_SITE = [
    [/(^|\.)(youtube\.com|youtu\.be|music\.youtube\.com)$/, /^(si|pp|feature|embeds_referring_\w+)$/],
    [/(^|\.)spotify\.com$/, /^(si|_branch_match_id|_branch_referrer|nd|dlsi)$/],
    [/(^|\.)(twitter|x)\.com$/, /^(s|t|ref_src|ref_url|cxt)$/],
    [/(^|\.)(instagram|threads)\.(com|net)$/, /^(igsh|igshid|img_index_src|xmt)$/],
    [/(^|\.)tiktok\.com$/, /^(_r|_t|_d|is_from_webapp|sender_device|sender_web_id|share_\w+|u_code|tt_from|web_id|refer|referer_\w+)$/],
    [/(^|\.)facebook\.com$/, /^(mibextid|rdid|share_url|__tn__|__cft__\[\d+\]|paipv|eav|sfnsn)$/],
    [/(^|\.)reddit\.com$/, /^(share_id|rdt|ref|ref_source|\$\w+)$/],
    [/(^|\.)linkedin\.com$/, /^(trk|trackingid|refid|lipi|rcm|midtoken|midsig|eid|otptoken)$/],
    [/(^|\.)amazon\.[a-z.]+$/, /^(ref|ref_|pd_rd_\w+|pf_rd_\w+|content-id|qid|sr|crid|sprefix|dib|dib_tag|_encoding|tag|linkcode|linkid|camp|creative|creativeasin|ascsubtag|social_share|starsleft|cv_ct_cx|sbo)$/],
    [/(^|\.)ebay\.[a-z.]+$/, /^(_trkparms|_trksid|hash|campid|mkevt|mkcid|mkrid|toolid|customid|amdata|epid|siteid)$/],
    [/(^|\.)aliexpress\.[a-z.]+$/, /^(spm|scm|algo_\w+|aff_\w+|pdp_\w+|gatewayadapt|curpagelogid|utparam-url|afsmartredirect|sk|terminal_id|businesstype|templateid|platform|_randl_\w+|sourcetype|gps-id)$/],
    [/(^|\.)google\.[a-z.]+$/, /^(ved|ei|sei|sa|usg|gs_lp|gs_lcrp|sclient|oq|aqs|sourceid|sca_\w+|biw|bih|dpr|iflsig|uact|cad|source)$/],
    [/(^|\.)twitch\.tv$/, /^(tt_content|tt_medium|tt_email_id)$/],
  ];
  // Pages qui ne servent qu'à noter le clic avant d'envoyer vers le vrai lien.
  const DETOURS = [
    [/(^|\.)google\.[a-z.]+$/, /^\/url$/, ['q', 'url']], [/^lm?\.(facebook|instagram|messenger)\.com$/, /^\/(l\.php)?$/, ['u']], [/^out\.reddit\.com$/, /^\//, ['url']],
    [/^www\.youtube\.com$/, /^\/redirect$/, ['q']], [/^steamcommunity\.com$/, /^\/linkfilter\/?$/, ['u', 'url']], [/^t\.umblr\.com$/, /^\/redirect$/, ['z']], [/^away\.vk\.com$/, /^\/away\.php$/, ['to']],
    [/^www\.linkedin\.com$/, /^\/(redir\/redirect|safety\/go)\/?$/, ['url']], [/^(duckduckgo\.com)$/, /^\/l\/$/, ['uddg']], [/^exit\.sc$/, /^\//, ['url']],
  ];
  // Signature, jeton ou code à usage unique : le lien est vérifié tel quel par le site.
  const SIGNE = /^(x-(amz|goog|ms)-.+|sig(nature)?|hmac|hash|policy|key-pair-id|(access_|id_|refresh_|auth_|csrf_?|x)?token|code|state|nonce|saml(request|response)|relaystate|ticket|otp|magic|jwt|auth(key|_key)?|session(_?id)?|sid|expires|exp|md5|secret|(api_?)?key|password)$/i;
  const SENSIBLE = /(^|[/._-])(log-?in|sign-?in|connexion|oauth\d?|sso|saml|authorize|callback|checkout|paiement|payments?|3ds?ecure|reset|verify|verification|confirm(ation)?|activate|unsubscribe|desabonnement|download|telecharge(ment|r)?)([/._-]|$)/i;
  return (adresse, params, profond = 0) => {
    let u;
    try { u = new URL(adresse); } catch (_) { return null; }
    if (!/^https?:$/.test(u.protocol)) return null;
    const hote = u.hostname.toLowerCase(), noms = [...u.searchParams.keys()];
    if (profond < 3) for (const [h, chemin, cles] of DETOURS) {
      if (!h.test(hote) || !chemin.test(u.pathname)) continue;
      const vrai = cles.map((c) => u.searchParams.get(c)).find((x) => /^https?:\/\//i.test(x || '')), r = vrai && lienPropre(vrai, params, profond + 1);
      if (r) return { ...r, detour: hote };
    }
    const site = PAR_SITE.filter(([h]) => h.test(hote)).map(([, p]) => p);
    const piste = (n) => params.has(n) || params.has(n.toLowerCase()) || /^utm_/i.test(n) || site.some((p) => p.test(n.toLowerCase()));
    const retires = [...new Set(noms.filter(piste))], gardes = [...new Set(noms.filter((n) => !piste(n)))];
    const jeton = gardes.some((n) => SIGNE.test(n)) || /(^|[#&?])(access_token|id_token|token|code)=/i.test(u.hash) || !!u.password;
    if (jeton || SENSIBLE.test(u.pathname)) return { propre: u.href, retires: [], gardes: noms, protege: jeton ? 'jeton' : 'sensible' };
    // Retirés dans le texte même de l'adresse : ce qui reste garde son écriture exacte.
    const q = u.search.slice(1).split('&').filter((x) => { let n = x.split('=')[0].replace(/\+/g, ' '); try { n = decodeURIComponent(n); } catch (_) { /* gardé tel quel */ } return x && !piste(n); }).join('&');
    if (retires.length) u.search = q ? '?' + q : '';
    if (/(^|\.)amazon\.[a-z.]+$/.test(hote) && /\/ref=[^/]*$/.test(u.pathname)) { u.pathname = u.pathname.replace(/\/ref=[^/]*$/, ''); retires.push('ref'); }
    if (/^#(utm_|xtor=)/i.test(u.hash)) { u.hash = ''; retires.push('ancre de suivi'); }
    return { propre: u.href, retires: [...new Set(retires)], gardes };
  };
})();
if (typeof module === 'object') module.exports = { lienPropre };
