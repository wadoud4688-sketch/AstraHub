// AstraBlocker — page d'avertissement du bouclier anti-arnaque.
'use strict';
const p = new URLSearchParams(location.hash.slice(1));
let cible = null;
try { cible = new URL(p.get('u') || ''); } catch (_) { /* adresse illisible */ }
if (cible && !/^https?:$/.test(cible.protocol)) cible = null;
// Ce qui a été reconnu : [titre, pourquoi, quoi faire, et si c'est déjà fait].
const vrai = p.get('v') || '', marque = p.get('m') || '', SITE = 'Ne donnez ni mot de passe ni carte bancaire ici.';
const COUPER = 'Coupez Internet sur cet ordinateur, lancez une analyse avec votre antivirus, puis changez vos mots de passe depuis un autre appareil.';
const RAISONS = {
  liste: ['Ce site est signalé comme dangereux', 'Il figure dans une liste publique d\'arnaques, de faux sites et de virus, mise à jour chaque jour.'],
  copie: ['Ce site se fait passer pour un autre', `Son adresse commence par « ${vrai} », mais ce n'est pas le vrai site : le vrai nom est à la fin, juste avant le premier « / ».`],
  sosie: ['Ce site imite un nom connu', `Son nom ressemble à celui de ${marque}, mais des lettres sont changées. Le vrai site est ${vrai}.`, SITE],
  mots: ['Ce site utilise un nom connu', `Son nom reprend celui de ${marque}, mais il ne fait pas partie de ses sites connus. Le vrai site est ${vrai}.`, `${SITE} En cas de doute, tapez vous-même ${vrai} dans la barre d'adresse.`],
  gouv: ['Ce site se fait passer pour l\'administration', `En France, seuls les sites qui se terminent par « .gouv.fr » sont à l'État. Le vrai site est ${vrai}.`, SITE],
  appel: ['C\'est une fausse alerte, pas un message de Windows', 'Cette page prétendait que votre ordinateur est bloqué ou infecté. Aucun site ne peut l\'examiner ni le bloquer.', 'N\'appelez pas le numéro affiché : ce n\'est pas Microsoft.', `Vous avez déjà appelé et laissé quelqu'un prendre la main ? ${COUPER} Prévenez aussi votre banque si vous avez payé.`],
  virus: ['C\'est un faux antivirus', 'Cette page prétendait avoir trouvé des virus. Aucun site ne peut examiner votre ordinateur.', 'N\'installez rien et ne payez rien depuis cette page.'],
  commande: ['Cette page voulait vous faire installer un virus', 'Elle se fait passer pour une vérification « Je ne suis pas un robot » et demande de coller une commande dans Windows. Une vraie vérification ne demande jamais cela.', 'N\'appuyez pas sur Windows + R et ne collez rien.', `Vous avez déjà collé la commande ? ${COUPER}`],
};
const [titre, pourquoi, conseil, trop] = RAISONS[p.get('g')] || RAISONS.liste;
document.getElementById('titre').textContent = titre;
document.getElementById('hote').textContent = cible ? cible.hostname : '';
document.getElementById('pourquoi').textContent = pourquoi;
if (conseil) document.getElementById('conseil').textContent = conseil;
if (trop) { document.getElementById('trop').textContent = trop; document.getElementById('trop').hidden = false; }
document.getElementById('retour').onclick = () => chrome.runtime.sendMessage({ quitterArnaque: 1 }).catch(() => history.back());
document.getElementById('continuer').onclick = async () => {
  if (!cible) return;
  await chrome.runtime.sendMessage({ confiance: cible.hostname }).catch(() => null);
  location.replace(cible.href);
};
