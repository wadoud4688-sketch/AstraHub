// AstraBlocker — page d'avertissement du bouclier anti-arnaque.
'use strict';
const p = new URLSearchParams(location.hash.slice(1));
let cible = null;
try { cible = new URL(p.get('u') || ''); } catch (_) { /* adresse illisible */ }
if (cible && !/^https?:$/.test(cible.protocol)) cible = null;
const marque = p.get('m') || '';
document.getElementById('hote').textContent = cible ? cible.hostname : '';
document.getElementById('pourquoi').textContent = marque
  ? `Son adresse commence par « ${marque} », mais ce n'est pas le vrai site : le vrai nom est à la fin, juste avant le premier « / ».`
  : 'Il figure dans une liste publique d\'arnaques, de faux sites et de virus, mise à jour chaque jour.';
document.getElementById('retour').onclick = () => chrome.runtime.sendMessage({ quitterArnaque: 1 }).catch(() => history.back());
document.getElementById('continuer').onclick = async () => {
  if (!cible) return;
  await chrome.runtime.sendMessage({ confiance: cible.hostname }).catch(() => null);
  location.replace(cible.href);
};
