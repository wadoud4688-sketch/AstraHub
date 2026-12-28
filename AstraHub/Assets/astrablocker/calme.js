// AstraBlocker — animations que personne ne voit (accélérateur).
// Certains sites laissent tourner des dizaines d'animations sans fin sous l'écran. Le navigateur les recalcule à chaque image, jusqu'à
// un quart d'un cœur du processeur pour rien. Elles sont arrêtées loin de l'écran et repartent avant d'y revenir. Une page sans
// animation sans fin ne coûte rien : tout part de l'évènement « animationstart ».
(() => {
  'use strict';
  const dependantes = new WeakMap(); // élément surveillé → animations qui en dépendent
  const pres = new WeakMap(); // élément surveillé → près de l'écran ?
  const vitesses = new WeakMap(); // animation → sa vitesse d'origine
  const arretees = new WeakSet();
  const reperes = new WeakMap(); // animation → les éléments qui doivent TOUS être loin
  // Tout est lu avant d'écrire : alterner obligerait le navigateur à recalculer la page à chaque animation.
  const regler = (l) => {
    const arreter = [], relancer = [];
    for (const a of l) {
      const loin = reperes.get(a).every((e) => pres.get(e) === false);
      if (loin !== arretees.has(a)) (loin ? arreter : relancer).push(a);
    }
    // Vitesse nulle plutôt que pause() : après pause(), le site ne pourrait plus commander son animation.
    // Un changement demandé n'est pas encore lisible (« pending ») : la vitesse d'origine est celle déjà notée.
    const actives = arreter.map((a) => [a, (a.pending && vitesses.get(a)) || a.playbackRate, a.playState]).filter(([, v, etat]) => v && etat === 'running');
    for (const [a, v] of actives) try { a.updatePlaybackRate(0); vitesses.set(a, v); arretees.add(a); } catch (_) {}
    for (const a of relancer) try { a.updatePlaybackRate(vitesses.get(a)); arretees.delete(a); } catch (_) {}
  };
  const guet = new IntersectionObserver((l) => {
    const touchees = new Set();
    for (const x of l) {
      const r = x.boundingClientRect;
      // Élément sans taille : ses enfants peuvent se voir ailleurs, il compte comme proche (sauf s'il est vide).
      pres.set(x.target, x.isIntersecting || (!r.width && !r.height && x.target.childElementCount > 0));
      for (const a of dependantes.get(x.target) || []) touchees.add(a);
    }
    regler(touchees);
  }, { rootMargin: '400px' });
  const BOUGE = /^(translate|offset|left|right|top|bottom|inset|margin|width|height|scale|zoom|position)/;
  const deplace = (k) => Object.keys(k).some((c) => (c === 'transform' ? /translate|matrix|scale|perspective/.test(k[c]) : BOUGE.test(c) && c !== 'offset'));
  // Une même animation (@keyframes) sert souvent à des dizaines d'éléments : son mouvement n'est lu qu'une fois.
  const mouvements = new Map();
  const seDeplace = (a) => {
    if (!mouvements.has(a.animationName)) mouvements.set(a.animationName, a.effect.getKeyframes().some(deplace));
    return mouvements.get(a.animationName);
  };
  const surveiller = (e, a) => {
    let s = dependantes.get(e);
    if (!s) { dependantes.set(e, s = new Set()); guet.observe(e); }
    // Longue page qui renouvelle ses éléments : ceux qui ont disparu sont oubliés.
    if (s.size > 40) for (const v of s) { const t = v.effect && v.effect.target; if (!t || !t.isConnected || v.playState === 'idle') s.delete(v); }
    s.add(a);
  };
  const suivre = (a, e) => {
    if (reperes.has(a) || a.effect.getTiming().iterations !== Infinity) return;
    // Dans un dessin SVG, c'est le dessin entier qui compte ; un modèle réutilisé ailleurs (<defs>, <symbol>) n'est pas touché.
    if (e.ownerSVGElement) { if (e.closest('defs,symbol,pattern,mask,clipPath,marker')) return; while (e.ownerSVGElement) e = e.ownerSVGElement; }
    // Un bandeau défilant sort de l'écran par son propre mouvement et doit y revenir : son parent doit être loin aussi.
    let p = seDeplace(a) ? e.parentElement : null;
    while (p && getComputedStyle(p).display === 'contents') p = p.parentElement;
    const l = p ? [e, p] : [e];
    reperes.set(a, l);
    for (const x of l) surveiller(x, a);
    return true;
  };
  // Les départs d'une même image sont traités ensemble, avec une seule question pour toute la page : la poser à chaque élément
  // bloquerait une page qui a des centaines d'animations.
  let departs = null;
  addEventListener('animationstart', (ev) => {
    const e = ev.target;
    if (!e || e.nodeType !== 1) return;
    if (!departs) { departs = new Map(); requestAnimationFrame(traiter); }
    if (!departs.has(e)) departs.set(e, new Set());
    departs.get(e).add(ev.pseudoElement + ev.animationName);
  }, true);
  const traiter = () => {
    const d = departs, neuves = [];
    departs = null;
    for (const a of document.getAnimations()) {
      const e = a.effect && a.effect.target, noms = e && d.get(e);
      if (noms && noms.has((a.effect.pseudoElement || '') + a.animationName) && suivre(a, e)) neuves.push(a);
    }
    regler(neuves);
  };
})();
