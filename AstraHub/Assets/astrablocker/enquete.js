// AstraBlocker — « Ce site marche mal » (chargé par le service de fond et par le panneau).
// Tout est d'abord coupé sur le site, pour savoir si AstraBlocker est en cause. Si oui, chaque protection est coupée seule, l'une
// après l'autre, et l'utilisateur dit si le site marche : la coupable est retenue pour ce site, toutes les autres restent actives.
// S'il en faut plusieurs, tout est coupé puis chaque protection est remise à son tour : seules les vraies coupables restent coupées.
// Rien n'est deviné : seule sa réponse compte. Une recherche abandonnée remet tout comme avant.
'use strict';
const PROTECTIONS = {
  twitch: 'l\'anti-pub Twitch',
  appris: 'ce qu\'AstraBlocker a appris tout seul',
  listes: 'le blocage des adresses de pub',
  page: 'le nettoyage de la page',
  cookies: 'le refus des cookies',
  popups: 'l\'anti pop-up',
  vitesse: 'l\'accélérateur',
  av1: 'le choix du format des vidéos',
};
const RESEAU = ['appris', 'listes']; // valent pour la page entière, cadres compris
const ENQUETE_MAX = 30 * 60000;
// Protections à essayer sur ce site, la plus souvent en cause d'abord ; jamais celles déjà coupées.
// « sans » : réglages éteints partout, ou rien d'appris arrêté sur cette page : inutile de poser la question.
const aEssayer = (site, avant, sans = ['appris']) => Object.keys(PROTECTIONS).filter((k) => (k !== 'twitch' || site === 'twitch.tv') && !sans.includes(k) && !(avant?.g || []).includes(k));
const reunir = (...l) => [...new Set(l.flat().filter(Boolean))];
const coupeDe = (e, g, c) => ({ g: reunir(e.avant?.g, g), c: reunir(e.avant?.c, c).slice(0, 40) });
// « cadres » : sites des lecteurs et autres cadres intégrés à la page. Les scripts d'AstraBlocker y tournent aussi.
const ouvrirEnquete = (site, avant, cadres, t, sans) => {
  const ordre = aEssayer(site, avant, sans);
  if (!ordre.length) return null;
  const e = { site, avant: avant || null, ordre, etape: 'tout', i: 0, cadres, t };
  return { e, coupe: coupeDe(e, ordre, cadres) };
};
// Rend { e, coupe } : la suite et ce qui est coupé pendant ce temps ; e null : fini, avec « fin » et la protection trouvée.
const avancerEnquete = (e, oui, vus, t) => {
  const suite = (plus, g, c) => { const n = { ...e, ...plus, t }; return { e: n, coupe: coupeDe(n, g, c) }; };
  const seule = (i, cadres = e.cadres) => suite({ etape: 'une', i, cadres }, [e.ordre[i]], cadres);
  const fini = (g, c) => ({ e: null, fin: g.length > 1 ? 'ensemble' : 'trouve', quoi: g.length > 1 ? g : g[0], coupe: coupeDe(e, g, c) });
  // Le blocage des adresses vaut pour la page entière ; les scripts, eux, sont peut-être en cause seulement dans la page.
  const presque = (g) => (g.every((k) => RESEAU.includes(k)) || !e.cadres.length ? fini(g, []) : suite({ etape: 'cadres', g }, g, []));
  // Aucune ne suffit seule. Quand il n'en reste que deux, il n'y a plus rien à essayer.
  const remise = (g, i) => (g.length < 3 || i < 0 ? presque(g) : suite({ etape: 'remise', g, i }, g.filter((k) => k !== e.ordre[i]), e.cadres));
  if (e.etape === 'tout') {
    if (oui) return seule(0, reunir(e.cadres, vus).slice(0, 40));
    // Un lecteur bloqué jusque-là vient d'apparaître, avec nos scripts dedans : un dernier essai sans eux.
    if (!e.bis && vus.some((x) => !e.cadres.includes(x))) { const c = reunir(e.cadres, vus).slice(0, 40); return suite({ bis: true, cadres: c }, e.ordre, c); }
    return { e: null, fin: 'ailleurs', coupe: e.avant };
  }
  if (e.etape === 'une') {
    if (oui) return presque([e.ordre[e.i]]);
    return e.i + 1 < e.ordre.length ? seule(e.i + 1) : remise(e.ordre, e.ordre.length - 1);
  }
  if (e.etape === 'remise') return remise(oui ? e.g.filter((k) => k !== e.ordre[e.i]) : e.g, e.i - 1); // marche encore : elle n'y est pour rien
  return fini(e.g || [e.ordre[e.i]], oui ? [] : e.cadres);
};
// Sites où une protection est coupée.
const coupesPour = (coupes, quoi) => Object.keys(coupes || {}).filter((s) => (coupes[s].g || []).includes(quoi));
// Lecteurs intégrés à ces sites et exemptés avec eux. Le même lecteur sert à d'autres sites : là-bas, rien n'est coupé (coupeIci).
const cadresPour = (coupes, quoi) => (RESEAU.includes(quoi) ? [] : reunir(...coupesPour(coupes, quoi).map((s) => coupes[s].c || [])));
const estSous = (h, d) => h === d || h.endsWith('.' + d);
// « h » : adresse du cadre ; « haut » : celle de la page affichée dans l'onglet.
const coupeIci = (coupes, quoi, h, haut) => coupesPour(coupes, quoi).some((s) => estSous(h, s) || (!RESEAU.includes(quoi) && estSous(haut, s) && (coupes[s].c || []).some((c) => estSous(h, c))));
if (typeof module === 'object') module.exports = { PROTECTIONS, ouvrirEnquete, avancerEnquete, coupesPour, cadresPour, coupeIci, aEssayer };
