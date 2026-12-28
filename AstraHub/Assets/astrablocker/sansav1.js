// AstraBlocker — « Éviter l'AV1 » (dans la page, seulement quand le réglage est actif).
// Pilote AMD Adrenalin 26.12.1, cartes RX 7000 : une vidéo AV1 décodée par la carte rejoue d'anciennes images dès qu'une autre vidéo
// tourne. Le site demande au navigateur quels formats il sait lire : on répond non pour l'AV1, et il envoie du VP9 ou du H.264, que la
// carte décode sans faute. Rien d'autre ne change. Une vidéo imposée en AV1, sans question posée, se lit comme avant.
(() => {
  'use strict';
  const av1 = (t) => typeof t === 'string' && /\bav0?1\b/i.test(t);
  // Proxy : pour la page, la fonction reste celle du navigateur (même nom, même texte).
  const repondre = (objet, nom, non) => {
    const d = objet && Object.getOwnPropertyDescriptor(objet, nom);
    if (!d || typeof d.value !== 'function' || !d.configurable) return;
    Object.defineProperty(objet, nom, { ...d, value: new Proxy(d.value, { apply: (f, ici, args) => { const r = non(args[0]); return r === undefined ? Reflect.apply(f, ici, args) : r; } }) });
  };
  const W = window;
  repondre(W.MediaSource, 'isTypeSupported', (t) => (av1(t) ? false : undefined));
  repondre(W.HTMLMediaElement && HTMLMediaElement.prototype, 'canPlayType', (t) => (av1(t) ? '' : undefined));
  repondre(W.MediaCapabilities && MediaCapabilities.prototype, 'decodingInfo', (o) => (o && o.video && av1(o.video.contentType)
    ? Promise.resolve({ supported: false, smooth: false, powerEfficient: false, configuration: o }) : undefined));
  repondre(W.VideoDecoder, 'isConfigSupported', (o) => (o && av1(o.codec) ? Promise.resolve({ supported: false, config: { ...o } }) : undefined));
})();
