# AstraHub — centre de jeu pour Windows 10/11

Bibliothèque de jeux (Steam + dossiers), lanceur avec réglages par jeu, gestionnaire de mods avec restauration,
libérateur de RAM, Super Boost réversible, anti-pub et anti pop-up. Interface sombre en français.

![Tableau de bord](docs/tableau-de-bord.png)

[Feuille de route vers la 3.0](ROADMAP.md) · [Mesures de performance](PERFORMANCE.md)

## Démarrage en arrière-plan (2.26)

Le raccourci **AstraHub en arrière-plan** du menu Démarrer ou la commande `AstraHub.exe --background` démarre les services sans ouvrir le tableau de bord. Clique sur l’icône de notification ou relance AstraHub normalement pour ouvrir la bibliothèque dans la même session.

Réduire la fenêtre conserve les pages en mémoire. Pour revenir au démarrage léger, quitte complètement AstraHub via l’icône de notification puis utilise le raccourci **AstraHub en arrière-plan**. Un overlay ou un bilan peut charger des ressources graphiques même sans tableau de bord.

## Pile technique

**C# / WPF sur .NET 10, sans aucune dépendance externe.**

- Tout ce que fait l'application passe par des API Windows natives (mémoire, services, plans d'alimentation,
  registre, jetons de sécurité, hooks de fenêtres) : C# les appelle directement (P/Invoke), sans surcouche.
- WPF donne une interface accélérée par le GPU, avec animations, et se compile en **un seul `.exe`**.
- Aucune bibliothèque tierce. Depuis la 1.0.22, le projet cible le SDK Windows 10 (`net10.0-windows10.0.19041.0`) pour l'API de son
  spatial : à la première compilation, .NET télécharge le pack de référence Microsoft correspondant.

## Démarrage rapide

Prérequis : le SDK .NET 10 (déjà présent sur ce PC). Sur un autre PC :

```bash
winget install Microsoft.DotNet.SDK.10
```

Lancer depuis les sources :

```bash
dotnet run --project AstraHub
```

Produire l'exécutable (`publish\AstraHub.exe`, environ 25 Mo depuis la 1.0.22, nécessite le runtime .NET 10 Desktop) :

```bash
powershell -ExecutionPolicy Bypass -File build.ps1
```

Variante autonome, sans aucun prérequis sur le PC cible (environ 70 Mo, télécharge le runtime via NuGet) :

```bash
powershell -ExecutionPolicy Bypass -File build.ps1 -SelfContained
```

Installer pour votre compte (copie dans `%LOCALAPPDATA%\Programs\AstraHub`, raccourcis menu Démarrer et Bureau) :

```bash
powershell -ExecutionPolicy Bypass -File install.ps1
```

Désinstaller :

```bash
powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall
```

Installeur classique `AstraHub-Setup.exe` (facultatif) : installez Inno Setup
(`winget install JRSoftware.InnoSetup`), puis `iscc installer\AstraHub.iss`.

## Droits administrateur (UAC)

L'application demande l'élévation **au démarrage** (désactivable dans Paramètres). Si vous refusez, elle
continue en **mode limité** et l'indique par un bandeau.

| Fonction | Sans admin | Avec admin |
|---|---|---|
| Bibliothèque, lanceur, priorité/affinité | oui | oui |
| Libérateur de RAM | vos processus uniquement | tous les processus non critiques + nettoyage profond |
| Super Boost | plan d'alimentation, Mode Jeu, DVR, GPU, RAM | + arrêt temporaire des services |
| Anti-pub (fichier hosts) | non | oui |
| Stratégies navigateur anti pop-up | non | oui |
| Mods d'un jeu dans `Program Files` | non | oui |

Les jeux sont **toujours lancés avec vos droits normaux**, même quand AstraHub est élevé (jeton de
l'Explorateur), sauf si vous cochez « Lancer en administrateur » pour un jeu précis.

Options de ligne de commande : `--no-elevate` démarre sans demander l'élévation.

## Fonctions et périmètre réel

### Libérateur de RAM
Petit bouton balai de la carte Mémoire, dans Performances → Monitoring ; clic droit pour le nettoyage profond.
Réduit le *working set* des processus (`EmptyWorkingSet`) et affiche la RAM utilisée avant/après, mesurée
par Windows. Jamais touchés : processus système critiques, compositeur d'écran, audio, antivirus, fenêtre
active, jeux lancés par AstraHub et tout processus provenant d'un dossier de jeu de la bibliothèque.
Le « nettoyage profond » purge en plus la liste de veille (cache de fichiers).

**Limite honnête :** Windows gère déjà bien la mémoire. Les pages libérées sont rechargées quand les
programmes en ont besoin ; le gain est réel juste avant de lancer un jeu gourmand, pas un gain permanent.

### Monitoring
Performances → Monitoring montre en direct ce que Windows et le pilote graphique mesurent, sans pilote ajouté :

- **Vue d'ensemble** : processeur, mémoire, carte graphique, alimentation et disques.
- **Processeur** : charge, température (AMD, administrateur), fréquence réelle, puissance, chaque cœur et ses threads, temps
  passé dans Windows et les pilotes.
- **Carte graphique** : charge, températures, puissance, fréquences, ventilateurs, tension, mémoire, moteurs (3D, calcul, vidéo).
- **Mémoire** : répartition exacte, mémoire promise aux programmes et sa limite, compression, fichier d'échange, barrettes.
- **Stockage** et **Réseau** : débits en courbe, temps de réponse des disques, lien, adresses.
- **Programmes** : les dix plus gourmands, par processeur, mémoire, carte graphique ou disque.
- **Composants** : la fiche du PC, à copier d'un clic, sans nom de PC ni numéro de série. Une ligne verte prévient quand une
  nouvelle version existe, avec sa date : pilote Radeon (site d'AMD), Windows (Windows Update), micrologiciel des SSD Samsung,
  BIOS de la carte mère. Un clic ouvre la page officielle : rien n'est téléchargé ni installé ici, et seul le modèle du
  composant est envoyé. ASUS donne lui-même ses BIOS ; MSI, Gigabyte et ASRock refusent les programmes sur leur site, leurs
  sorties viennent donc de [FlashMyBoard](https://flashmyboard.com), un site indépendant, nommé à l'écran.
- **Nouveau BIOS annoncé** : une fois par jour, jamais pendant une partie, AstraHub regarde s'il en existe un plus récent, vous
  prévient, puis ouvre la page du fabricant. « Plus tard » le rappelle une semaine après, « Ignorer cette version » n'en
  parle plus. Réglages → Mises à jour pour le couper.

Les courbes gardent jusqu'à 15 minutes. Rien n'est mesuré quand l'onglet n'est pas à l'écran.
**Limite honnête :** Windows ne donne à aucun programme les ventilateurs du boîtier, les tensions et les températures de
la carte mère sans un pilote tiers. AstraHub n'en installe pas et ne les affiche donc pas.

### Bibliothèque et lanceur
- **Steam** : chemin lu dans le registre, bibliothèques dans `libraryfolders.vdf`, jeux dans les
  `appmanifest_*.acf`, pochettes dans le cache local de Steam (téléchargement depuis le CDN public de
  Steam seulement si elles manquent, désactivable).
- **Dossiers** : `C:\Program Files (x86)\game` (votre dossier « x86 game ») et `C:\Games` ont été ajoutés
  automatiquement ; ajoutez ou retirez des dossiers et lecteurs dans Paramètres. Un sous-dossier contenant
  un exécutable = un jeu ; un dossier contenant directement l'exécutable = un seul jeu.
- **Par jeu** : exécutable, options de lancement, priorité, affinité CPU, Super Boost au lancement,
  libération de RAM avant lancement, pochette et nom personnalisés.
- Les jeux Steam sont lancés par Steam (`steam.exe -applaunch`), donc avec leur DRM et leur overlay.
  Priorité et affinité sont appliquées aux processus du jeu dès qu'ils apparaissent.

### Gestionnaire de mods
Les mods (archive `.zip` ou dossier) sont stockés à part dans `%LOCALAPPDATA%\AstraHub\mods`, puis copiés
dans le jeu à l'activation. Chaque fichier d'origine écrasé est **sauvegardé avant**, et remis en place à la
désactivation. « Restaurer l'état d'origine » désactive tout et remet tous les fichiers. L'ordre de la liste
règle les conflits (le dernier l'emporte). Les `.7z` et `.rar` doivent être extraits au préalable.

### Super Boost
Le mode adaptatif est sélectionné par défaut à partir de la 2.28. Une fois activé, il observe la partie
et essaie séparément les options éligibles cochées. Il conserve au plus un réglage après deux gains
concordants. Les mesures dépendent de la scène, des capteurs et des tâches de fond.

Pour retrouver les options manuelles, désactivez le boost puis coupez le mode adaptatif. Le mode manuel
permet notamment de modifier le Mode Jeu, la capture vidéo et la préférence GPU, d’arrêter des services,
de fermer des applications et de modifier la limite de puissance AMD. Enregistrez votre travail avant
d’autoriser la fermeture d’une application. Les réglages système persistants disposent d’un journal
de restauration. Le type de démarrage des services reste inchangé.

### Anti-pub
Filtrage DNS local : les domaines des listes actives sont redirigés vers `0.0.0.0` dans un bloc balisé du
fichier `hosts`. Le reste du fichier n'est pas touché ; une copie octet pour octet du fichier sans ce bloc
est gardée dans `%LOCALAPPDATA%\AstraHub\adblock\hosts.origine.bak` (rafraîchie à chaque activation). À la
désactivation, si vous n'avez rien modifié d'autre entre-temps, `hosts` est remis à l'octet près. Liste de
base de 190 hôtes, liste personnalisée, liste blanche, import par fichier ou par URL.

- **Bloque** : ces domaines, pour tout le système (navigateurs, jeux, applications).
- **Ne bloque pas** : les pubs servies depuis le même domaine que le contenu (YouTube, Twitch…), les
  sous-domaines non listés (pas de jokers dans `hosts`), les navigateurs dont le « DNS sécurisé »
  (DNS-over-HTTPS) est activé.

### Anti pop-up
Trois protections indépendantes :
1. **Windows** : désactive suggestions, astuces et promotions (14 réglages du compte courant, sauvegardés).
2. **Sites web** : stratégie Chrome/Edge/Brave/Firefox qui bloque les pop-ups et refuse d'office les demandes
   de notifications. Le navigateur affiche alors « Géré par votre organisation ».
3. **Gardien de fenêtres** : ferme, dès leur apparition, les fenêtres qui correspondent à vos règles
   (processus et/ou texte du titre). Actif tant qu'AstraHub est ouvert, même réduit.

Il ne « devine » pas ce qui est indésirable et ne remplace pas un antivirus.

### Dolby Vision (profils d'image) — version 1.01
Cinq profils appliqués à l'écran en un clic : **Défaut**, **Film**, **Shopping**, **Lecture**, **FPS**. Huit
curseurs pour retoucher chaque profil ; l'image suit en direct et le profil garde vos valeurs
(« Réinitialiser ce profil » revient aux valeurs prévues).

Ce n'est **pas** le format HDR Dolby Vision : celui-ci dépend de l'écran et du contenu, aucune application ne
peut l'ajouter. L'onglet applique de vrais réglages d'image, par quatre moyens :

| Réglage | Moyen | Condition |
|---|---|---|
| Luminosité de l'image, contraste, gamma, zones sombres, température | table gamma de Windows | toute carte graphique |
| Saturation, nuance | pilote AMD (ADLX, `amdadlx64.dll`) | carte et pilote AMD Radeon |
| Luminosité du moniteur | DDC/CI | écran compatible ; souvent verrouillée par l'écran en HDR |
| HDR de Windows (activer / couper) | API d'affichage de Windows | écran HDR |

- L'état d'origine (table gamma, saturation, nuance, luminosité, HDR) est écrit dans `picture_state.json`
  avant la première modification ; il est rétabli à la fermeture d'AstraHub (option), au profil Défaut, et
  au démarrage suivant après un plantage.
- La table est composée avec la table d'origine : un étalonnage existant est conservé.
- Windows refuse une table trop éloignée de la normale (tous les curseurs au plus sombre, par exemple) :
  AstraHub l'indique et garde l'image précédente.
- Windows réinitialise parfois la table (veille, changement de mode) : l'option « Maintenir le profil » la
  repose. Un jeu en plein écran exclusif peut imposer sa propre table.
- Option : profil FPS automatique quand un jeu est lancé depuis AstraHub, retour au profil précédent ensuite.

### Esthétique (barre des tâches) — version 2.32.1
Barre des tâches de Windows **normale**, **transparente** ou **floue**, avec une teinte au choix. Dans « Image et son ».

- Windows 11 dessine le fond de sa barre à l'intérieur de l'Explorateur. AstraHub y charge un petit module maison
  (`tools/barre`), qui ne change que ce fond : aucun fichier de Windows ni registre n'est modifié.
- « Normale » remet la barre d'origine. Un redémarrage de l'Explorateur ou du PC aussi, jusqu'à l'ouverture d'AstraHub.
- Une grosse mise à jour de Windows peut empêcher l'effet jusqu'à une mise à jour d'AstraHub. Un antivirus peut le bloquer.
- Sous Windows 10, l'effet passe par une fonction de Windows ; il n'a pas encore été essayé sur un vrai PC Windows 10.

### Latency (latence minimale) — version 1.01
Un interrupteur, des réglages au choix. Contrairement au Super Boost, le mode **reste en place après la
fermeture d'AstraHub** ; les valeurs d'origine sont gardées dans `latency_state.json` jusqu'à la
désactivation, qui remet tout comme avant.

- **Limite d'images intelligente** (pilote AMD, en jeu) : quand la carte graphique sature, une limite par Radeon
  Chill juste sous ce qu'elle tient retire la file d'images ; elle suit la scène et reste sous la fréquence de l'écran.
- **Pilote AMD (ADLX)** : Virtual Super Resolution coupé, Radeon Anti-Lag activé, synchronisation verticale
  « toujours désactivée », Enhanced Sync et Chill variable coupés ; FreeSync coupé en option (déconseillé). Ce sont
  les réglages globaux d'Adrenalin ; un profil propre à un jeu dans Adrenalin garde la priorité.
- **Windows** : fréquence de rafraîchissement variable coupée en option (déconseillé), optimisations des jeux fenêtrés activées
  (les deux dans `DirectXUserGlobalSettings`), fréquence d'affichage au maximum, planificateur multimédia
  (réserve 10 %, réseau non bridé ; administrateur), accélération de la souris coupée (facultatif).
- **Écran** : le réglage FreeSync / VRR du menu du moniteur ne peut pas être changé par logiciel. Une fois
  FreeSync coupé dans le pilote, la carte envoie une fréquence fixe et ce réglage n'a plus d'effet.
- FreeSync n'ajoute pas de latence par lui-même : le couper n'est utile que sans synchronisation verticale
  et sans limite d'images, au prix de déchirures possibles.
- Non proposé, car sans effet réel : la résolution du minuteur système (depuis Windows 10 2004, elle ne
  vaut que pour le processus qui la demande, pas pour le jeu).

### Version 2.40 — Grand ménage, mode canapé redessiné, progression de l’histoire et AstraBlocker 1.30

- **Moins de mémoire.** Mesuré sur le PC d’essai, avec la même bibliothèque et le même parcours que la 2.32.1 : 105 Mo de RAM à l’ouverture au lieu de 140, 240 Mo au lieu de 360 en mode canapé, 180 Mo au lieu de 335 une fois le canapé refermé.
- **Moins de mémoire vidéo.** 113 Mo au lieu de 173 après une visite de toutes les pages. Survoler une jaquette de l’accueil en demande 4 Mo au lieu de 62.
- **Ménage tranquille.** Trois minutes sans changer de page, souris et clavier au repos : les pages pleines d’images que vous ne regardez plus sont rendues. Elles se refont à la prochaine visite.
- **Rien ne tourne pour rien.** Les animations cachées s’arrêtent vraiment. Pendant une partie, la fenêtre d’AstraHub prend environ 0,2 % d’un seul cœur.
- **Le suivi en jeu passe derrière le jeu.** Images, températures et causes des saccades : environ 0,1 % du processeur sur le PC d’essai. Quand le jeu occupe tout le processeur, le relevé attend un creux au lieu de lui prendre un cœur : les petits à-coups que le suivi pouvait causer diminuent nettement.
- **Pages qui glissent.** À la molette, chaque page glisse jusqu’à sa place au lieu de sauter de 48 points en 48 points, à la fréquence de l’écran. Un geste commencé sur la page n’est plus arrêté par une liste qui passe sous la souris, et la molette ne change plus une liste de choix par accident.
- **Jaquette mise en avant en douceur.** Sur l’accueil, la jaquette survolée grandit et ses voisines glissent, au lieu de changer de taille d’un coup.
- **Animations à la fréquence de l’écran.** Fenêtres, icônes et fondus étaient limités à 60 images par seconde. Sur un écran 280 Hz, une fenêtre qui s’ouvre montre maintenant 48 étapes au lieu de 12.
- **Libérer la RAM depuis l’accueil.** Un petit bouton dans la case Mémoire, en bas de l’accueil : un clic, nettoyage profond. Il demande les droits administrateur ; sans eux, AstraHub fait le nettoyage simple et le dit.
- **Dolby Atmos refait, avec un amplificateur.** Jusqu’à 400 % du volume maximum de Windows, avec un limiteur qui empêche le son de saturer. « Sons faibles » remonte les pas, les voix et les petits bruits, ou garde tout au même niveau la nuit. AstraHub a maintenant son propre moteur de son : un clic sur « Brancher AstraHub », et thèmes, amplificateur et limiteur agissent sur tout ce que joue le PC, sans autre logiciel. La page montre en direct le son avant et après, et dit franchement quand rien n’agit. Les thèmes Musique, Jeux et Film sont bien plus marqués : des graves, des voix ou des pas qu’on entend vraiment changer. Un bouton compare avec le son d’origine, un autre débranche et remet tout comme avant. Droits administrateur nécessaires pour brancher ; le son est coupé une à deux secondes.
- **Un réglage de son pour chaque jeu de tir.** Dans Dolby Atmos, le thème Jeux trouve vos jeux compétitifs et vos FPS, et propose à chacun le réglage publié pour lui : Counter-Strike 2, Escape from Tarkov, Valorant, Warzone, Battlefield 6, Apex Legends, Rainbow Six Siege et sept autres. AstraHub n’invente rien : ces valeurs viennent des guides de DoveSonic, reprises telles quelles, avec un lien vers la page et les options à changer dans le jeu. Un FPS sans réglage à lui reçoit un réglage général, et la page le dit. Rien ne change sans votre clic, et « Revenir au thème Jeux » annule.
- **Corrections visuelles.** « Mes performances » : les étiquettes « Réglages changés » ne se chevauchent plus et ne passent plus sous la bulle. En thème clair, le Labo et le bandeau « Mode limité » se lisent sur l’image d’un jeu.
- **Mode canapé redessiné.** De grandes jaquettes en relief, des images nettes venues de Steam, et une lumière qui épouse les coins arrondis, à la souris comme à la manette. Le jeu précédent reste entier à gauche. Nouveau son de déplacement. Les menus de la PS2, de la PS3, de la Switch et de la Vita ne changent pas.
- **Progression de l’histoire.** Une barre avec son pourcentage, sous la jaquette, dans la fiche du jeu et en mode canapé, avec le chapitre en cours quand le jeu le donne. Elle vient de vos sauvegardes (Cyberpunk 2077, même quand Steam les a mises de côté en changeant de compte) ou des succès Steam liés à l’histoire : plus de 60 jeux solo vérifiés un par un, et tous ceux qui numérotent leurs chapitres. Un jeu solo qui ne dit rien de son histoire montre ses succès, avec une étoile : « 5/21 ». Rien n’est estimé, et le texte des succès cachés n’est jamais montré. Sans succès ni sauvegarde lisible (jeu en ligne, jeu copié sans Steam), il n’y a pas de barre.
- **AstraBlocker 1.30 : nouveau logo.** Une gardienne et son bouclier, dessinés pour chaque taille d’icône.
- **AstraBlocker : faux sites et fausses alertes.** Un nom qui en imite un autre (« paypa1.com », « rnicrosoft.com ») est arrêté avant que la page s’ouvre, avec le vrai site proposé. Les pages « votre PC est bloqué, appelez Microsoft », les faux antivirus et les faux « je ne suis pas un robot » qui font coller une commande sont fermés. Tout se vérifie sur votre PC. Une fausse alerte faite d’une seule image peut encore passer.
- **AstraBlocker : Accélérateur.** La page d’un lien est préparée quand la souris s’y arrête, et les animations sans fin hors de l’écran sont mises en pause. Sur le PC d’essai, la page suivante s’affiche en 89 ms au lieu de 118 (médiane). Ni Chrome ni la connexion ne vont plus vite pour autant. À couper dans le panneau.
- **AstraBlocker : « Ce site marche mal ».** Quelques questions, et seule la protection qui gêne est coupée, sur ce site seulement. Le bouton remplace « Ce site bugue ».
- **AstraBlocker : à votre main.** « Bloquer un élément de la page » est refait, vos choix sont rangés dans « Mes règles » et s’annulent d’un clic. Un mode lecture ne garde que l’article, et un clic droit copie un lien sans ses mouchards.
- **AstraBlocker : plus léger et plus sûr de lui.** Après la mise à jour quotidienne des listes, le navigateur prend 299 Mo au lieu de 374, et le tri des listes ne le fige plus. Des listes publiques abîmées sont refusées ou remplacées par les précédentes. Ce qu’il apprend seul est réexaminé, et retiré s’il s’est trompé. Un refus de cookies n’est compté que si le site l’a confirmé.
- **AstraBlocker : « Éviter l’AV1 ».** Avec le pilote AMD 26.12.1, une carte RX 7000 peut rejouer d’anciennes images d’une vidéo. Ce réglage, activé seul sur ces cartes, demande un autre format à YouTube, jusqu’en 4K. Il disparaîtra quand AMD aura corrigé son pilote.
- **Mises à jour signées.** À partir de cette version, AstraHub n’installe qu’une mise à jour signée par son auteur, et AstraBlocker n’accepte que des réparations signées. Un faux setup mis en ligne par quelqu’un qui aurait volé le compte GitHub est refusé.

### Version 2.32.2 — AstraBlocker : pop-ups, YouTube et listes publiques

- **YouTube renforcé (AstraBlocker 1.22).** La demande de vidéo sans pub, réservée jusqu’ici au site classique, sert aussi YouTube Music, le site mobile et les vidéos intégrées dans d’autres sites. Sur Music et le site mobile, la vidéo démarre plus vite. Deux autres façons de demander sont gardées en réserve si YouTube ferme les premières, et les réponses groupées ou préchargées au survol d’un lien sont nettoyées. Les bannières d’abonnement de YouTube Music sont masquées. L’anti-cookie lit les pages 7 à 27 fois plus vite, sur tous les sites.
- **Twitch renforcé (AstraBlocker 1.21).** Quand toutes les versions du direct ouvrent sur une pub, le direct démarre sur sa rediffusion publique, sans pub, puis rejoint le direct. Les morceaux de pub que Twitch annonce d’avance ne sont plus chargés, et les encarts de l’accueil, du répertoire et du lecteur sont retirés. Reste un cas : si la rediffusion est réservée aux abonnés et que toutes les versions ouvrent sur la pub, celle-ci est cachée et muette, avec le temps restant. Les panneaux des streamers (Discord, dons, matériel) ne sont plus masqués par erreur.
- **Pubs Twitch (AstraBlocker 1.20.3).** Quand une version sans pub du direct arrive, la pub déjà chargée dans le lecteur est sautée au lieu d’être jouée jusqu’au bout. Une cinquième version du direct est essayée, et une pub qui commence en plein direct est remplacée avant d’arriver au lecteur dans la plupart des cas. S’il n’existe aucune version sans pub, l’image est masquée et le son coupé pendant la pub.
- **Bandeau cookies de G2A et pub de démarrage Twitch (AstraBlocker 1.20.2).** Les bandeaux « consentmanager » qui embarquent une grosse feuille de style étaient pris pour une page entière et laissés là : ils sont refusés normalement. Sur Twitch, quand toutes les versions du direct ont une pub au même moment, AstraBlocker en redemande une neuve toutes les quelques secondes au lieu de rester sur la première.
- **Alerte de panne (AstraBlocker 1.20).** Si des pubs repassent plusieurs fois sur YouTube, dans les Shorts, sur Twitch ou sur plusieurs sites, un « ! » s’affiche sur l’icône et le panneau l’explique. AstraBlocker relit aussitôt ses listes et ses réparations, et l’alerte s’éteint seule quand tout remarche. Une pub isolée ne déclenche rien, et rien n’est envoyé.
- **Essai sur 66 vrais sites (AstraBlocker 1.19.1).** Les articles étiquetés « Sponsorisé » et les emplacements de pub restés vides sont retirés sur plus de sites. Devant un mur « accepter ou s’abonner », le bandeau est fermé sans rien accepter et sans vous envoyer sur la page de paiement.
- **Sponsors YouTube sautés (AstraBlocker 1.19).** Les passages sponsorisés sont passés pendant la lecture, avec un bouton « Revenir » et un repère vert sur la barre. Autopromotion et « abonnez-vous » : au choix dans le panneau. Données : [SponsorBlock](https://sponsor.ajay.app) (CC BY-NC-SA 4.0). Le serveur reçoit les 4 premiers caractères d’un code commun à beaucoup de vidéos, jamais la vidéo regardée.
- **Bouclier anti-arnaque.** Une page d’avertissement s’affiche avant un site d’arnaque connu (875 000 noms, listes HaGeZi) ou une adresse qui imite une marque. La recherche se fait sur votre PC : l’adresse visitée n’est envoyée à personne.
- **Pubs des directs Twitch.** Quand une pub est collée dans le direct, AstraBlocker demande le même direct sans pub à Twitch, sans votre compte. Si Twitch n’en donne aucun, la pub passe, masquée et sans le son. Twitch change souvent : ça peut cesser de marcher.
- **« Ce site bugue ».** Un bouton du panneau passe le site en mode doux (les régies et les pop-ups restent bloquées), puis coupe AstraBlocker ici si ça ne suffit pas.
- **Bilan de la semaine** dans le panneau et dans AstraHub : pubs, pop-ups, temps de sponsors gagné. Ces chiffres restent sur votre PC.
- **Règles avancées** (coupées d’office) : 33 000 règles d’uBlock Origin pour 22 700 sites, moins de 1 ms par page sur le PC d’essai. Elles arrivent 10 à 16 ms après le début de la page : un script écrit directement dans la page peut leur échapper. Les règles qui feraient exécuter du code venu d’une liste sont laissées de côté.
- **Réparations à distance.** AstraBlocker lit au plus toutes les 6 heures un petit fichier de réglages sur le GitHub d’AstraHub, pour réparer un site sans nouvelle version. Il ne contient que des noms de sites et des réglages, jamais de code.
- **Vidéos YouTube qui démarraient muettes.** YouTube répondait « son coupé » à la demande sans pub : le son est remis comme vous l’avez laissé. Un onglet YouTube déjà ouvert pendant une mise à jour gardait l’ancien défaut : il se remet à neuf à la vidéo suivante (AstraBlocker 1.20.1).
- **YouTube : vidéos demandées sans pub.** AstraBlocker 1.18 demande la vidéo sans publicité au lieu de retirer les pubs après coup. Plus d’attente ni d’écran noir : sur le PC d’essai, l’image arrive en moins d’une seconde après un clic, contre 1,5 à 1,9 s avant.
- **Pop-ups : nouveau moteur.** Il juge ce que fait la page (clic détourné, fenêtre vide redirigée, lien échangé, formulaire caché) et non son adresse : un site ou une régie qui change de domaine est traité pareil. Sur 22 pièges d’essai, 22 sont bloqués ; la version d’avant en arrêtait 5 sur 21.
- **Fenêtre bloquée à tort ?** Dans le doute, un petit avis propose « Ouvrir » ou « Toujours autoriser ici ». Un site pris trois fois à piéger les clics passe en mode renforcé.
- **Murs de pubs.** « 5 publicités à passer », « Watch 3 ads to unlock »… : le mur est reconnu à sa phrase et à son bouton, sans liste de sites. Vous cliquez comme d’habitude, aucune pub ne s’ouvre, et un clic fait trop tôt est gardé au lieu d’être perdu. Les pauses entre deux vérifications du site sont raccourcies : sur le site d’essai, la première pub est comptée en 2 s au lieu de 6. AstraBlocker ne clique jamais de lui-même. Si un site refuse d’avancer sans sa pub, un avis propose de la laisser s’ouvrir, et ce choix est retenu.
- **Moins d’erreurs, moins de travail.** Les images que les listes publiques demandent de laisser passer ne sont plus cachées, le bouton « Continuer » d’un mur reste toujours visible, et les onglets que vous ne regardez pas ne sont plus analysés.
- **Listes publiques chaque jour.** AstraBlocker lit lui-même quatorze listes (EasyList, EasyPrivacy, Liste FR, Peter Lowe, uBlock Origin, HaGeZi, OISD, AdGuard) : plus de 510 000 domaines de pub, de pistage et d’arnaque, au lieu de quelques centaines. Il masque aussi les emplacements vides. Seules ces listes sont téléchargées, rien sur vous n’est envoyé ; à couper dans le panneau.
- **Plus léger.** L’extension ne relit plus toute sa liste à chaque réveil ni à chaque domaine appris : 1 ms au lieu de 400 ms et plus.
- **Il apprend seul.** Un serveur inconnu qui vous suit sur trois sites différents sans jamais rien afficher est bloqué partout, même s’il n’est dans aucune liste. Il apparaît dans le panneau et se retire d’un clic.
- **Murs « désactivez votre bloqueur » et cookies.** Les fenêtres cachées dans un composant isolé sont retirées, la page laissée floue redevient lisible, et une recette ou un panier qui parle de cookies n’est plus pris pour un bandeau.
- **Écran noir corrigé.** YouTube remplaçait la vidéo par une fausse erreur quand les pubs étaient retirées. La vidéo s’affiche normalement.
- **Shorts.** Les Shorts publicitaires sont retirés de la liste avant de s’afficher, même quand leur étiquette « Sponsorisé » manque.
- **Réparation automatique.** Si YouTube refuse la méthode, AstraBlocker en essaie d’autres. Si aucune ne marche, il lit la liste publique d’uBlock Origin sur GitHub, au plus toutes les 6 heures. Rien sur vous n’est envoyé.
- **Méthodes iPhone en secours.** Elles prennent la suite si la demande sans pub ne marche plus, et réessaient après une coupure au lieu d’abandonner la vidéo.
- **À savoir.** Rechargez vos onglets YouTube après la mise à jour. YouTube peut changer ses règles à tout moment : en cas de souci, l’icône d’AstraBlocker permet de copier un diagnostic sans donnée personnelle.

### Version 2.32.1 — Barre des tâches transparente ou floue

- **Nouvel onglet Esthétique, dans Image et son.** Il réunira tout ce qui change l’apparence de Windows. Première nouveauté : la barre des tâches.
- **Trois styles.** Normale, transparente (seules les icônes restent sur votre fond d’écran) ou floue, comme du verre dépoli.
- **Une teinte au choix.** Huit couleurs, avec leur force de 0 à 100 %.
- **Barre normale quand une fenêtre est agrandie.** En option : l’effet revient dès que le bureau est visible.
- **Tout s’annule.** « Normale » remet la barre d’origine. AstraHub ne modifie ni fichier de Windows ni registre, et retire l’effet de lui-même si l’Explorateur redémarre deux fois juste après.
- **À savoir.** Fermez TranslucentTB avant d’essayer : les deux repeignent la même barre. Une grosse mise à jour de Windows peut empêcher l’effet jusqu’à une mise à jour d’AstraHub. Sous Windows 10, il n’a pas encore été essayé.

### Version 2.32 — Mode canapé plus régulier et alerte de nouveau BIOS

- **Nouveau BIOS annoncé.** Une fois par jour, jamais pendant une partie, AstraHub regarde si votre carte mère a un BIOS plus récent. Il vous prévient, puis ouvre la page du fabricant : l’installation reste entre vos mains, AstraHub ne télécharge jamais de BIOS. ASUS répond directement ; pour MSI, Gigabyte et ASRock, dont les sites refusent les programmes, l’information vient de FlashMyBoard, un site indépendant nommé à l’écran. Une carte absente de ce site garde seulement le lien. À couper dans Réglages, avec les mises à jour.
- **Décor jusqu’en bas de la page.** Certaines images de Steam ont une bande unie le long d’un bord, comme celle de Cyberpunk 2077 : le décor semblait s’arrêter avant la page. AstraHub retire cette bande, y compris en mode canapé.
- **Mode canapé : défilement rapide.** Le titre du jeu reste lisible quand vous gardez une direction appuyée, et les jaquettes déjà vues restent nettes quand vous revenez en arrière.
- **Mode canapé : manette.** Une direction tenue avance à cadence régulière. Un pouce qui tremble à la limite du joystick ou d’une gâchette ne compte plus deux fois.
- **Mode canapé : fermetures en douceur.** Menu, fiche, album, trophées et écran de lancement s’effacent comme ils apparaissent, et les boutons répondent dès la fermeture.
- **Mémoire rendue pendant une partie.** Les grandes images des jeux voisins sont libérées quand un jeu tourne ou quand le mode canapé est fermé : 135 Mo mesurés sur le PC d’essai.
- **Jaquettes 3D.** L’inclinaison sous la souris est plus marquée, avec un reflet et une ombre qui la suivent. Le cadre blanc, le fond noir et les infobulles ont disparu.
- **« À finir » plus simple.** La phrase d’explication laisse place à un livre ouvert avec son marque-page.
- **Couleurs de l’écran.** Le petit programme qui garde votre réglage d’image se ferme maintenant même si AstraHub vient d’être mis à jour.

### Version 2.31 — Monitoring complet et jeux de console retrouvés

- **Nouvel onglet Monitoring, dans Performances.** Toutes les mesures réelles du PC en direct : chaque cœur du processeur, carte graphique, mémoire, disques, réseau, programmes les plus gourmands, avec des courbes sur 1, 5 ou 15 minutes, et la fiche complète des composants à copier d’un clic. Le bloc « Votre PC » de l’accueil y est déplacé ; la barre du bas de l’accueil y mène.
- **Nouvelles versions signalées.** Dans la fiche des composants, une ligne verte annonce une nouvelle version avec sa date : pilote Radeon, Windows, micrologiciel des SSD Samsung, BIOS ASUS. Un clic ouvre la page officielle, AstraHub n’installe rien lui-même. MSI, Gigabyte et ASRock ne laissent pas les programmes lire leur site : pour leurs cartes mères, AstraHub donne le lien.
- **Une seule carte graphique affichée.** Un écran virtuel n’est plus compté comme une seconde carte.
- **Libérer la RAM, en discret.** Le grand bouton devient une petite icône sur la carte Mémoire du Monitoring. Clic droit : nettoyage profond.
- **Température du processeur de retour.** Depuis la 2.23, une protection de sécurité empêchait le module d’AMD de s’ouvrir. C’est corrigé, et la protection reste entière.
- **AstraHub plus léger.** La charge de la carte graphique est lue autrement, avec beaucoup moins de mémoire à chaque mesure.
- **Pages plus fluides.** La recherche des jaquettes ne bloque plus l’affichage et va plus de dix fois plus vite. Émulateurs, Sauvegardes et Succès se remplissent par étapes, avec beaucoup moins d’à-coups.
- **Textes relus.** Tous les textes de l’application ont été vérifiés : les « (s) » ont laissé place aux bons pluriels.
- **Recherche sur tout le PC.** AstraHub trouve vos jeux de console où qu’ils soient, quel que soit le nom du dossier. Il lit le début de chaque fichier pour savoir de quelle console il vient : une image .iso de Windows ou d’un pilote n’est jamais prise pour un jeu. La recherche a lieu au démarrage, toutes les 15 minutes, à l’ouverture de l’onglet Émulateurs et avec « Détecter », jamais pendant une partie. Elle a pris moins d’une seconde sur le PC d’essai ; elle est plus longue sur un disque dur, et alors plus rare.
- **Dossier déplacé.** Déplacez ou renommez un dossier de jeux : AstraHub le suit en quelques secondes et garde l’historique des parties. Un dossier disparu dont tous les jeux sont ailleurs est retiré de la liste.
- **Jeu introuvable.** Si un jeu auquel vous avez joué n’est plus nulle part, AstraHub vous le dit une fois, avec son dernier emplacement connu. Il le retrouve quand vous le remettez, dans n’importe quel dossier.
- **Dossiers retirés.** Un dossier de jeux que vous retirez d’un émulateur ne revient plus tout seul. Un jeu rangé dans Téléchargements ou sur le Bureau est ajouté seul, sans suivre tout le dossier.
- **Déplacement refusé par Windows.** AstraHub ouvert pouvait empêcher de déplacer un dossier qui contenait celui des jeux. C’est corrigé.
- **Limite.** Les fichiers .chd, .cue, .bin et .zip n’indiquent pas leur console. AstraHub les suit s’il les connaît déjà ou s’ils sont dans un dossier de jeux ; sinon, ajoutez leur dossier dans l’onglet Émulateurs.

### Version 2.30 — AstraHub en plein écran, menus de consoles et discrétion en jeu

- **Accueil en plein écran.** L’image du dernier jeu remplit la fenêtre, avec son logo, « Jouer », vos jeux récents et les raccourcis Super Boost, Latency, Image et Son. Arrêtez-vous sur une jaquette pour voir ce jeu en grand ; un clic ouvre sa page. L’état du PC reste en bas ; un clic sur une valeur mène à son détail.
- **Ouverture d’AstraHub.** Le logo s’allume, avec un son créé pour AstraHub, puis on le traverse pour arriver sur l’accueil. Quatre secondes ; un clic ou une touche la passe. L’animation ne se joue pas si AstraHub démarre en arrière-plan ou si un jeu tourne. L’animation et le son se coupent séparément dans les réglages.
- **Page de jeu et succès Steam.** Le décor occupe toute la page. Pour un jeu Steam, vos succès s’affichent avec leur image et ceux débloqués pendant la dernière partie. AstraHub les lit dans les fichiers de Steam sur ce PC, pour le compte connecté ; les images viennent du serveur de Steam si le téléchargement des pochettes est activé.
- **Écran de lancement.** Quand vous lancez un jeu, son image remplit la fenêtre d’AstraHub, avec votre dernière partie et chaque étape réelle : modes de jeu, priorité, profil, ouverture. L’écran se ferme dès que la fenêtre du jeu apparaît, ou avec Échap. Il se désactive dans les réglages.
- **Fin de partie.** Après une partie mesurée de cinq minutes ou plus, une page entière s’ouvre si AstraHub est à l’écran ; sinon, un clic sur la carte l’affiche. On y trouve : durée, FPS, 1 % low, latence, température, courbe des images par seconde, saccades et comparaison avec la partie d’avant. « Enregistrer l’image » en fait une image à partager. Un clic sur une partie du Journal ouvre la même page.
- **Discret pendant vos parties.** Dès que le jeu est devant, AstraHub se réduit, ferme ses pages et rend son moteur 3D. Mesuré sur une partie simulée : de 300 à moins de 100 Mo de mémoire, de 110 à 0 Mo sur la carte graphique, et un processeur au repos. Il revient à la fin de la partie, comme vous l’aviez laissé. Super Boost, Latency et les mesures continuent. Hors partie, réduire AstraHub ou le ranger près de l’horloge l’allège de la même façon. Le mode canapé garde ses images, pour revenir tout de suite. Le réglage « Se réduire pendant une partie » est dans « Fenêtre et affichage ».
- **Pilotes.** L’installation automatique des pilotes attend la fin de la partie.
- **Salle des succès.** Dans Jeux, « Succès » réunit tous vos succès Steam : total, année par année, derniers débloqués et avancement de chaque jeu, même désinstallé.
- **Mes performances.** Dans Performances, un jeu à la fois en plein écran, avec la courbe de ses parties : images par seconde, latence, température ou saccades. Les changements de réglages et la génération d’images sont datés sur la courbe, et vos moyennes ne mélangent pas des réglages différents.
- **Liste « À finir ».** Steam a changé en décembre le format de ses fiches de jeux : la liste ne voyait plus les jeux de votre historique Steam. Elle les retrouve.
- **Bilan du mois.** Le Journal s’ouvre sur votre mois : jeu le plus joué, temps, parties, succès, plus gros jour et graphique jour par jour. « Enregistrer l’image » en fait une image à partager.
- **Jeux installés et désinstallés.** La bibliothèque se met à jour pendant qu’AstraHub tourne : quelques secondes après l’installation ou la désinstallation, ou à la fin de la partie en cours. Un jeu dont le disque est débranché garde sa place et ses réglages.
- **Mode canapé.** Chaque console a son menu, au plus près de l’original : la vraie horloge de la PS2 à l’heure du PC (prismes de verre, reflets, sept orbes), la vague de la PS3 avec la couleur du mois et de l’heure, le menu HOME de la Switch, les bulles de la PS Vita. « Menus façon console » et « Ambiance sonore des consoles » se coupent dans les réglages du mode canapé.
- **Allumage de la PS2 et de la PS3.** À la première arrivée sur chacune, la console s’allume avec son animation et son son d’origine : les tours de la PS2, qui grandissent avec vos parties, puis la vague et le nom de la PS3, qui se fondent dans son menu. N’importe quel bouton passe l’allumage, et « Allumage de la PS2 et de la PS3 » le coupe dans les réglages du mode canapé. Il faut le BIOS dans PCSX2 ou le firmware dans RPCS3 : AstraHub les lit en mémoire et ne fournit aucun de ces fichiers.
- **Bouton PS / Xbox.** Un appui court sur ce bouton ouvre le mode canapé, même quand AstraHub est derrière ou réduit dans la zone de notification. Pendant une partie, AstraHub ne lit pas la manette et n’ouvre rien. Un appui long garde son rôle habituel. L’option se coupe dans les réglages du mode canapé. Si Steam s’ouvre en même temps, désactivez ce bouton dans les réglages de manette de Steam.
- **Reprendre un jeu PS2.** Quittez avec « Quitter et sauvegarder l’état » dans le menu pause de PCSX2 (Échap, puis « Quitter le jeu »). Au lancement suivant, le mode canapé propose de repartir de cet instant ou de démarrer normalement ; dans l’onglet Émulateurs, c’est dans le menu du clic droit. Si vous avez rejoué depuis, AstraHub le signale pour ne pas perdre une sauvegarde plus récente. Avec les réglages optimisés, fermer la fenêtre de PCSX2 enregistre aussi la partie. Une mise à jour de PCSX2 peut rendre une ancienne partie illisible : gardez aussi vos sauvegardes dans le jeu.
- **Trophées de la PS3.** Quand un jeu débloque un trophée dans RPCS3, AstraHub joue le son d’origine de la console, lu dans votre firmware. La notification reste celle de RPCS3. « Collection de trophées », dans le menu d’un jeu PS3 ou le menu rapide du mode canapé, montre vos trophées, leurs images, votre progression et les dates. Ils restent sur le PC, sans lien avec le PlayStation Network. Le son se coupe dans « Réglages des émulateurs ».
- **Menu Switch.** Grandes tuiles, contour bleu qui bat, nom du jeu au-dessus et quatre boutons ronds : Album (captures de vos émulateurs Switch), Manettes, Paramètres et Mode veille.
- **Sons des consoles.** Si vous avez installé le BIOS dans PCSX2 ou le firmware dans RPCS3, AstraHub joue les sons d’origine de la PS2 et de la PS3 et reprend leurs textures et leurs couleurs. Il les lit en mémoire : rien n’est fourni, copié ni téléchargé. La Switch (firmware chiffré), la PS Vita et les PC sans ces fichiers gardent des sons recréés par AstraHub. Pour mettre les vôtres, ouvrez le dossier depuis Réglages, « Vos sons dans les menus de console » (WAV, MP3, M4A, WMA ou FLAC).
- **Fluidité.** Après un jeu ou une vidéo en plein écran, le mode canapé pouvait rester bloqué vers 60 images par seconde. Il retrouve maintenant la fréquence de l’écran.
- **Bibliothèque immersive.** Une troisième présentation affiche un grand bandeau aux couleurs du jeu choisi. Dans la fiche d’un jeu, « Personnaliser le décor » utilise votre propre image.
- **Connexion.** « Stabilité en jeu » suit la box et Internet pendant une partie, sur une courbe datée. Le suivi reconnaît un changement de carte réseau et indique si une coupure se situe avant ou après la box.
- **Mods.** Profils par jeu, aperçu des conflits et historique des 20 dernières configurations. Un fichier modifié hors d’AstraHub n’est plus écrasé. Une copie interrompue par un arrêt du PC peut être terminée ou annulée.
- **AstraBlocker 1.7.5.** Une vidéo ne rejoue plus la même scène en boucle quand YouTube y colle une pub. Une vidéo normale ne reste plus masquée quand YouTube réutilise la case d’une pub. Le panneau permet de couper les méthodes iPhone si une vidéo se bloque, et de copier un diagnostic sans donnée personnelle. Les carrés invisibles que des pubs posent sur les boutons et les barres de recherche ne captent plus vos clics, et les vérifications Cloudflare ne sont plus touchées.
- **Mise à jour.** Une icône du Bureau ou de la barre des tâches qui ouvrait une ancienne copie d’AstraHub est redirigée vers la version installée.

### Version 2.29 — Interactions et suivi des essais

- Les boutons, onglets et interrupteurs réagissent au pointeur sur les deux axes. Les reflets restent neutres et respectent la réduction des animations de Windows.
- Les fenêtres et notifications de jeu adoptent une présentation commune.
- Super Boost adaptatif tient compte des applications fermées pendant un essai et vérifie que les processus restants correspondent toujours à la mesure.
- Le Labo conserve le verdict lors d’une restauration différée. Si un réglage a disparu, vous pouvez terminer l’essai manuellement sans écrire dans le jeu.
- AstraBlocker 1.7.2 est inclus. Une version plus récente déjà installée conserve son code lors des mises à jour.

### Version 2.28.1 — Navigation et diagnostic des saccades

- Les transitions suivent le sens de navigation. Un repère glisse sur le menu et un trait souligne les boutons et les onglets au survol ou au clavier.
- Les allers-retours entre Accueil et Jeux réutilisent les pages et les jaquettes. Les pages masquées suspendent leurs abonnements.
- Le Labo compare les saccades avec et sans forte charge CPU ou GPU. Il affiche les signaux simultanés et les détails de la pire image de chaque épisode.
- Les prochaines mises à jour affichent aussi le numéro du correctif.

### Version 2.28 — Diagnostic matériel et Super Boost adaptatif

- **Labo.** Le rapport compare les périodes avec et sans forte occupation de la VRAM et de la RAM. Il suit aussi le temps d’accès au volume de l’exécutable et signale les mesures indisponibles.
- **Saccades.** Le diagnostic croise les charges CPU et GPU, les températures, les fréquences et les accès du jeu. Il distingue le réglage de puissance AMD d’une limitation réellement observée.
- **Super Boost.** Le mode adaptatif, sélectionné par défaut, teste séparément l’alimentation du jeu, le retrait d’applications de fond et le plan secteur. Il peut ne retenir aucun réglage. Le mode manuel reste accessible lorsque le boost est désactivé.
- **Navigation.** Les transitions suivent le sens des onglets et raccourcissent le mouvement en cas de clics rapides. Les sons de navigation sont facultatifs et désactivés par défaut.

### Version 2.27 — Bibliothèque, fluidité et suivi en jeu

- **Grandes bibliothèques.** Les cartes sont créées près de la zone visible et la jaquette passe en 3D au premier survol. La recherche et les filtres reviennent en haut des résultats.
- **Écrans haute fréquence.** Les transitions et la rotation des jaquettes tolèrent mieux les variations du rythme de rendu.
- **Bandeau en jeu.** La fenêtre libère sa surface au masquage. Le calcul des FPS réutilise ses buffers et le nettoyage de la mémoire reprend après la fin des mesures si AstraHub est toujours réduit.
- **Journal et capteurs.** Le suivi suspend sa minuterie au repos quand le journal est désactivé. Les parties en cours sont conservées et une fermeture répétée ne duplique plus leur rapport.

### Version 2.26 — Suivi en jeu et protection des données

- **Démarrage en arrière-plan.** Le moteur et la zone de notification fonctionnent sans ouvrir le tableau de bord.
- **Mesures en jeu.** Ctrl+Maj+F affiche ou masque un bandeau indépendant du tableau de bord. Le suivi utilise les autorisations de journalisation accordées par Windows.
- **Bibliothèque.** Le retour sur la page conserve les cartes inchangées et réapplique les filtres après modification.
- **Profils.** Si les réglages ou la bibliothèque sont illisibles, le démarrage s’interrompt avant de les écraser. En cas de démarrage silencieux, consultez le journal dans `%LOCALAPPDATA%\AstraHub`.
- **Fiabilité.** Les contrôles Windows couvrent la récupération après interruption, les profils verrouillés, la fermeture des mesures et la navigation dans l’application.

### Version 2.25 — Restauration du Super Boost et protection des sauvegardes

- **Super Boost** conserve le réglage de puissance AMD jusqu’à confirmation du retour à la valeur initiale. En cas d’échec, ouvrez Super Boost et cliquez sur **Réessayer**.
- **Sauvegardes** détecte les changements de contenu même à taille et date identiques. La vérification SHA-256 ajoute une lecture des fichiers. Les anciennes archives restent lisibles.
- **Mods** conserve le fichier du jeu si son original est introuvable. L’application signale le retrait incomplet.
- **Tests** vérifie les restaurations avant publication sur Windows. Le pilote AMD est simulé pendant ces tests.

### Version 2.24 — Onglet Émulateurs sans freeze à l'ouverture
- **Jaquettes et boîtiers préparés en arrière-plan** : les images des boîtiers (jaquette, tranche et dos, jusqu'à
  3,5 Mo chacune) sont décodées hors de l'interface, plusieurs à la fois. Avant, AstraHub les décodait pendant
  l'ouverture de l'onglet, qui restait figé.
- **Détection du PC en arrière-plan** : la carte graphique et les écrans utilisés pour les réglages optimisés sont lus
  sans bloquer l'interface.
- Mesuré à la première ouverture, avec la bibliothèque de test : préparation des jaquettes 26 ms au lieu de 250 ms,
  interface bloquée 0,3 s au lieu de 0,6 s au total. Les ouvertures suivantes restent instantanées.

### Version 2.23 — Blindage contre les virus et chevaux de Troie
AstraHub tourne en administrateur : un programme malveillant sans droits qui réussirait à lui faire charger ou lancer
un fichier obtiendrait l'administrateur. Toutes ces portes sont fermées, sans rien changer à l'utilisation :
- **Bibliothèques à l'abri** : celles de l'interface sont livrées à côté d'AstraHub.exe, dans Program Files. Avant,
  elles étaient décompressées dans le dossier temporaire, où n'importe quel programme pouvait les remplacer.
- **Démarrage blindé** : les bibliothèques ne sont cherchées que dans Windows et le dossier d'AstraHub (ni le dossier
  courant ni le PATH), celles venues du réseau sont refusées, et les injections par AppInit_DLLs, crochets globaux ou
  Winsock sont bloquées.
- **Mises à jour et pilotes** : téléchargés dans un dossier de %ProgramData% réservé aux administrateurs, puis vérifiés
  et lancés. Personne ne peut les remplacer entre la vérification et l'installation. Ils restent effacés au bout de
  2 jours, comme avant.
- **Navigateur jamais en administrateur** : actualités, page des extensions d'AstraBlocker et dossiers s'ouvrent avec
  les droits normaux.
- **Jeux réglés « en administrateur »** : la demande UAC de Windows s'affiche toujours, avec le vrai programme. Un
  fichier de bibliothèque modifié ne peut plus faire lancer autre chose en douce.
- **Anti-pub** : le fichier hosts ne peut plus bloquer Windows Update, Microsoft Defender, la vérification des
  certificats ni les antivirus, même si une liste est piégée.
- **Dossier d'installation** : une installation dans un dossier que tout le monde peut modifier (dossier temporaire,
  C:\AstraHub…) passe dans Program Files à la mise à jour.
- **Nettoyage** : « Anciennes versions d'AstraHub » propose aussi les bibliothèques que les versions précédentes
  laissaient dans le dossier temporaire (8 Mo par version).

AstraHub ne remplace pas un antivirus : il ne sert simplement plus de porte d'entrée.

### Version 2.22 — À finir, et Latency intelligent dans son onglet
- **À finir** (accueil, sous « Récemment joués ») : les jeux joués puis désinstallés, pour penser à les finir.
  Trois sources réelles, lues seulement :
  - l'historique de Steam, qui garde le temps de jeu et la dernière partie après une désinstallation. Seuls les jeux
    solo joués au moins une heure sont proposés : pas de JcJ ni de MMO, pas d'application, de démo ou de serveur de test ;
  - les jeux qu'AstraHub retire de sa bibliothèque parce qu'ils ont été désinstallés (dossiers, autres lanceurs),
    retenus avec leur temps de jeu et leur pochette ;
  - les jeux désinstallés dont les sauvegardes sont à l'abri dans l'onglet Sauvegardes.

  Un clic sur la pochette ouvre l'installation dans Steam. AstraHub ne peut pas savoir qu'un jeu est terminé :
  « Fini » le retire de la liste, ✕ ne le rappelle plus, « Finis et retirés » permet de le remettre. Un jeu
  réinstallé quitte la liste tout seul.
- **Latency intelligent : son propre onglet** dans Performances, à côté de Super Boost et Latency. On y trouve :
  - le bouton d'activation ;
  - le relevé en direct, chaque seconde : limite de Chill ou Anti-Lag, FPS, latence mesurée et latence totale ;
  - les dernières décisions prises pendant la partie ;
  - les profils AMD des jeux libérés, avec un bouton pour les remettre tout de suite ;
  - les règles du réglage.
- **Sauvegardes : la recherche porte sur tous les jeux**, y compris ceux dont les sauvegardes n'ont pas été
  trouvées. Avant, elle ne cherchait que dans le filtre affiché (« Trouvées ») : un jeu sans sauvegarde détectée
  restait introuvable. Sa carte permet alors de choisir soi-même le dossier des sauvegardes.

### Version 2.21 — Latency intelligent
- **Latency intelligent** (nouveau bouton du bandeau Latency). Pendant la partie, AstraHub règle Radeon Chill en
  continu pour la latence la plus basse dans chaque scène. Quand la carte graphique sature (95 % et plus), les images
  attendent en file ; AstraHub essaie quelques limites autour des FPS du moment et garde celle qui donne la latence
  totale la plus basse (latence mesurée plus l'attente d'image). Un réglage qui fait perdre plus de 3 % de FPS est
  écarté, quel que soit le gain : le but est le moins de ms possible sans perdre d'images. Les images au-delà de ce
  que l'écran affiche ne comptent pas. La recherche reprend quand la scène change ; Anti-Lag reste quand rien ne gagne.
  Avec la génération d'images (FSR 3 / 4), Chill compte les images rendues : AstraHub en tient compte. Mesuré sur
  Diablo IV avec FSR FG : 12,4 → 9,4 ms à 169 FPS sans perte d'images ; dans les scènes lourdes à 120 FPS, Chill
  faisait chuter les FPS de 15 % : il est écarté et Anti-Lag gardé.
- **Profils AMD Software des jeux** : un profil de jeu qui règle Chill, Anti-Lag ou Boost passe avant les réglages
  généraux, et Chill n'y faisait rien. Latency intelligent donne au jeu une copie de son profil sans ces trois
  réglages (tous les autres restent), prise tout de suite par le pilote, même en pleine partie. Le fichier des
  profils est copié avant, chaque étape est vérifiée et tout est remis au moindre écart. Le profil d'origine revient
  à l'octet près quand Latency intelligent ou le mode Latency est coupé.
- **Latency : AMD Fluid Motion Frames désactivé** (nouvelle option, activée par défaut) : la génération d'images du
  pilote retient une image et ajoute de la latence. Remise comme avant à la désactivation. La génération d'images
  réglée dans le jeu n'est pas touchée.
- **Saccades : seules les vraies comptent**. Les saccades dues au jeu lui-même (compilation de shaders, chargement,
  sauvegarde) et les changements de rythme (menu, carte, cinématique, écran de chargement) ne sont plus comptés ; leur
  nombre reste visible dans l'infobulle du rapport de partie.
- Non proposé : Anti-Lag 2 et NVIDIA Reflex, qui ne s'activent que dans le jeu ; le mode faible latence du pilote
  NVIDIA, qui n'a pas pu être testé sur une carte NVIDIA.

### Version 2.20 — Super Boost et Latency refaits d'après des mesures en jeu
Mesuré sur Diablo IV (test précis, 15/12) : avec la carte graphique à 100 %, les deux modes ne gagnaient ni ne
perdaient rien (243 → 243 FPS, 4,5 → 4,4 ms). Ils sont refaits pour agir là où un gain réel existe.
- **Latency : limite d'images intelligente** (pilote AMD). Quand la carte graphique sature (95 % et plus pendant
  3 s), les images attendent en file : c'est le délai qui s'ajoute entre l'action et l'image. AstraHub pose alors par
  Radeon Chill (minimum = maximum) une limite à 94 % des FPS du moment : la file disparaît, quelques millisecondes de
  moins pour environ 6 % d'images en moins. La limite suit la scène (plus basse si la carte sature encore, plus haute
  quand elle se repose, d'après sa charge ramenée à pleine fréquence) et ne dépasse jamais 97 % de la fréquence de
  l'écran. Aucune limite dans un jeu limité par le processeur (rien à gagner), avec la génération d'images ou avec
  Radeon Boost. Chill remplace Anti-Lag pendant la partie ; les deux reviennent comme avant à la fin de la partie, à
  l'arrêt du mode, ou au démarrage suivant après un arrêt brutal. Si le pilote n'applique pas la limite à un jeu,
  AstraHub le voit dans les FPS, remet tout et le dit.
- **Latency : FreeSync et fréquence variable de Windows gardés** par défaut : les couper n'apportait aucun gain
  mesurable et donnait des déchirures. Les deux options restent proposées (déconseillées).
- **Super Boost : seulement ce qui sert**. Le jeu ne passe plus en priorité haute (aucune image de plus en mesure) ; il
  reste « jamais bridé » par l'économie d'énergie. La libération de RAM et le vidage de la mémoire en attente sont
  coupés par défaut : sans gain quand la mémoire ne manque pas, et le jeu pouvait devoir relire ses fichiers. L'arrêt
  des services est gardé : l'indexation Windows et l'antivirus causaient des saccades disque en pleine partie.
- **Super Boost : puissance maximale de la carte** (mode hardcore, avertissement et accord) : limite de puissance de la
  carte AMD Radeon au maximum autorisé par AMD (souvent +15 %) pendant le boost, puis remise comme avant. C'est le seul
  réglage qui ajoute des images quand la carte graphique est déjà à 100 %. Sans effet si elle y est déjà.
- **Test précis : un verdict honnête**. Chaque test dit ce qui limitait le jeu (carte graphique, processeur) et pourquoi
  le mode a gagné ou non, par exemple « limité par la carte graphique (100 %) : le Super Boost ne peut pas ajouter
  d'images ». Le dernier verdict reste dans l'infobulle « Parties mesurées ».
- **Réglages mis à niveau une seule fois** : FreeSync, fréquence variable, RAM et mémoire en attente repassent aux
  nouvelles valeurs, la limite intelligente est activée. Un choix fait ensuite est respecté.
- **Manette automatique dans les émulateurs** : au lancement d'un jeu PCSX2, RPCS3, Eden ou dérivé, la manette branchée
  (DualSense, DualShock 4 ou Xbox) devient celle du joueur 1. Une manette cachée par HidHide (DSX, DS4Windows) est vue
  comme l'émulateur la voit : c'est sa manette Xbox virtuelle qui est prise. Vos propres liaisons sont gardées et
  remises par manette ; une manette jamais liée dans Eden doit l'être une fois. Rien n'est écrit pendant que
  l'émulateur tourne.
- **PCSX2** se lance en plein écran et se ferme avec le jeu : la partie se termine enfin pour AstraHub (journal, mesures).
- **Émulateur déplacé** : sa fiche le suit (nom, historique, réglages) ; les anciennes fiches en double sont réunies.
- **Mode canapé plus fluide** : jaquettes et boîtiers décodés hors du fil d'interface (plus d'à-coup à l'ouverture).
- **Sauvegardes plus légères** : journaux, vidages mémoire, sons et vidéos rangés avec les sauvegardes ne sont plus copiés
  (165 Mo de sons à chaque sauvegarde pour ROB RUN). Une sauvegarde automatique où seuls les réglages ont changé remplace
  la précédente au lieu de pousser dehors une autre progression.
- **Bibliothèque** : un jeu installé pendant qu'AstraHub tourne est reconnu sans redémarrer ; Proton et Steam Linux
  Runtime ne sont plus comptés comme jeux ; un jeu Steam dont le manifeste est en cours de réécriture n'est plus retiré ;
  la liste des jeux se lit sans erreur depuis tous les services (boost, journal, nettoyage RAM).
- **Super Boost** : un boost resté actif après un plantage est remis au démarrage sans figer AstraHub (jusqu'à 10 s
  avant) ; un lanceur qui passe la main au jeu (anti-triche) : le boost suit le jeu ; les applis du Store au premier plan
  sont reconnues.
- **Labo** : le bon fichier de réglages quand un jeu en a plusieurs (un par compte pour Counter-Strike 2, DirectX 11 et
  12 pour The Witcher 3) ; jeux Unreal qui réimposent leurs réglages (UserSettings.ini). L'Enquêteur de saccades
  reconnaît une saccade causée par un vidage de la mémoire en attente.
- **Fichiers plus sûrs** : chaque enregistrement est forcé sur le disque avant de remplacer l'ancien (une coupure de
  courant ne laisse plus un fichier vide de valeurs d'origine à remettre).
- **Mises à jour** : les anciens setups téléchargés sont supprimés (2 Go chez un utilisateur), une seule notification
  par version.
- **Batterie** : une seule alerte par descente sous 15 % pour la souris et la manette, même si elles s'endorment.
- **AstraBlocker 1.4.3 : mode « mur de pubs »**. Certains sites vérifient sur leur serveur que leur pub s'est vraiment
  ouverte avant de lancer la vidéo. Sur ces sites, votre clic sur le bouton du site ouvre sa pub dans un vrai onglet ;
  tous les autres pop-ups restent bloqués. Le site n'est jamais trompé : une pub comptée est une pub ouverte. Actif
  d'office sur les sites connus, interrupteur « Mur de pubs du site » dans le panneau.

### Version 2.19 — AstraBlocker 1.4.2 : murs de pubs et mises à jour automatiques
- **Murs de pubs** : sur certains sites de streaming, la vidéo ne se lance qu'après « 5 publicités à passer », chacune
  ouverte dans un nouvel onglet par le bouton « Continuer ». AstraBlocker empêche maintenant ces onglets de s'ouvrir :
  le site compte alors la pub comme bloquée par le navigateur (« elle est comptée quand même ») et la vidéo se lance,
  sans aucun onglet de pub. Un site inconnu qui fait pareil est reconnu dès son premier onglet de pub, refermé aussitôt.
- **3 régies de plus** bloquées d'office (celles de ces murs de pubs).
- **Mises à jour automatiques** : quand AstraHub met AstraBlocker à jour (nouvelle version ou listes anti-pub
  changées), l'extension se recharge d'elle-même dans la minute, pendant que vous naviguez, sans redémarrer le
  navigateur ni perdre ses compteurs. Le « Mode développeur » du navigateur doit rester activé.
- **Après cette mise à jour**, une seule fois : dans `chrome://extensions` (ou `edge://extensions`), cliquez sur
  « Recharger » sous AstraBlocker. Les mises à jour suivantes se feront toutes seules.

### Version 2.18 — AstraBlocker 1.4 : pop-ups, traceurs et trous de pub
- **Pop-ups en nouvel onglet** : certaines régies rouvrent la page du site dans un nouvel onglet puis remplacent
  l'onglet d'origine par leur pub (« tab-under », vu par exemple sur des sites de streaming). AstraBlocker le bloque
  maintenant dès le premier clic et retient la régie : les clics suivants ne font plus rien. Un lien ou un bouton du
  site qui ouvre vraiment la page dans un nouvel onglet reste libre.
- **Traceurs bloqués** : la mesure d'audience, l'enregistrement des sessions et les pixels publicitaires (Google
  Analytics, Meta, Hotjar, Clarity, LinkedIn, TikTok…) n'envoient plus rien. Leurs scripts dont les sites ont besoin
  restent chargés, et leurs propres sites (tableaux de bord) restent utilisables, pour ne rien casser.
- **35 régies de plus** bloquées d'office (régies françaises et européennes courantes).
- **Trous de pub repliés** : les emplacements de pub restés vides (cadres gris « Publicité ») disparaissent, et
  réapparaissent aussitôt si le site y met du contenu. Rapide même sur les très grosses pages.
- **Dossier de l'extension déplacé** : si vous avez déplacé le dossier d'AstraBlocker (sur le Bureau, par exemple) et
  l'avez chargé de là, AstraHub le retrouve tout seul, le tient à jour avec ses listes anti-pub et reçoit ses chiffres.
  Après la mise à jour, ouvrez AstraHub une fois puis redémarrez le navigateur.

### Version 2.17 — Le Labo et l'Enquêteur de saccades
- **Le Labo** (fiche de chaque jeu PC, et dans le panneau Mesures) : choisissez un objectif d'images par seconde.
  AstraHub propose de changer un seul réglage du jeu à la fois, l'écrit dans le fichier de réglages du jeu (jeu
  fermé, copie d'origine gardée), puis le juge sur vos parties suivantes. Pire ou sans effet mesurable : l'ancien
  réglage est remis tout seul. Avec de la marge, il propose au contraire une plus belle image. Réglages connus :
  Cyberpunk 2077 et les jeux qui ont des profils de lancement.
- **Des comparaisons honnêtes** : chaque partie relève ce qui fausserait une comparaison sans dépendre des réglages
  du jeu : génération d'images (dans le jeu, AFMF du pilote, Lossless Scaling), autres programmes qui chargent le
  processeur ou le disque, mode d'affichage et fréquence de l'écran, Super Boost et Latency, pilote graphique,
  Windows, version du jeu, bridage par la chauffe, batterie. Une partie où l'un d'eux change n'est pas comparée, et
  la raison est affichée. Le temps passé hors du jeu n'est plus compté dans les mesures.
- **Alerte après une mise à jour** : si un jeu tourne nettement moins bien depuis une mise à jour du pilote, de
  Windows ou du jeu, à réglages et conditions égaux, le Labo le signale.
- **Enquêteur de saccades** : chaque saccade est reliée à ce que faisait le PC à cette seconde-là (antivirus,
  mise à jour, programme qui vient de démarrer, compilation de shaders, pilote qui bloque le processeur, disque
  lent, mémoire pleine, chauffe). Les saccades qui reviennent à intervalle fixe sont repérées, et ce que Windows a
  noté pendant la partie (mises à jour, analyses de l'antivirus, erreurs de disque) est affiché. Dans la fiche du
  jeu et dans le rapport de fin de partie.

### Version 2.16 — Un seul raccourci sur le Bureau
- **Fini les deux icônes AstraHub sur le Bureau** : chaque mise à jour remettait un raccourci sur le Bureau commun à
  tous les comptes, en plus de celui déjà présent sur le Bureau de l'utilisateur. L'installeur n'en ajoute plus de
  second, et une mise à jour automatique ne recrée plus un raccourci supprimé (une installation manuelle le crée
  toujours si la case est cochée).
- Les raccourcis posés par l'installeur prennent eux aussi l'icône du thème choisi.

### Version 2.15 — Nettoyage : plus fiable, plus léger
- **Super Boost ne prend plus n'importe quoi pour un jeu** : l'Outil Capture, la Recherche Windows ou une appli
  IPTV passaient en « jeu » et mettaient une quarantaine d'applications de fond en retrait. Les programmes de
  Windows, les outils de capture, l'IPTV et les lecteurs multimédias sont exclus, et un programme inconnu doit rester
  en plein écran au moins 3 secondes avant d'être boosté.
- **Plantage du pilote graphique** (souvent pendant un jeu) : AstraHub pouvait ensuite ne plus réussir à s'afficher
  et enchaîner des dizaines de notifications « mémoire insuffisante ». Il n'en affiche plus en rafale et se relance
  tout seul, proprement, une seule fois (Super Boost, Latency et l'image sont repris).
- **Auto IA plus discret** : l'image n'est plus réappliquée pour rien au démarrage ; les jeux et outils déjà ouverts
  au lancement d'AstraHub (Wallpaper Engine…) ne remplissent plus le journal ; le mode HDR n'est recalculé que
  lorsqu'un jeu ou une appli HDR démarre ou se ferme.
- **Bilan Auto IA plus juste** : en HDR, il disait à tort que le moniteur ne propose pas 6500 K ou gamma 2.2 ; il
  indique maintenant qu'Auto IA les remet au retour en SDR.
- **Moins de processeur** : le fond animé de la page Émulateurs zoomait sans fin, même onglet fermé ou fenêtre
  réduite. Il ne bouge plus que lorsqu'on le voit, à 30 images par seconde.
- Code inutilisé du mode canapé retiré ; compilation sans aucun avertissement.

### Version 2.14 — Auto IA : le bon mode d'image pour chaque jeu et chaque appli
- **Le profil « Fidèle » devient « Auto IA »** (Médias › Dolby Vision) : il suit tout seul ce qui est à l'écran.
  Bureau, vidéos et jeux SDR en SDR exact (Windows délave le SDR en HDR) ; HDR dès qu'un jeu HDR démarre, qu'il
  soit lancé depuis AstraHub, Steam, Epic ou un raccourci, puis retour au SDR à sa fermeture. Exemple : bureau en
  SDR, Cyberpunk en HDR, retour au bureau en SDR, Assassin's Creed Shadows en SDR (HDR coupé dans ses réglages).
- **Jeux HDR reconnus** à leurs propres réglages (Cyberpunk 2077, The Witcher 3…). Basculer le HDR pendant une
  partie (Win + Alt + B) est retenu pour ce jeu ; même chose pour une appli vidéo ou photo HDR. Les choix retenus
  sont listés et peuvent être oubliés. Lancé depuis AstraHub, un jeu trouve l'écran déjà en HDR ; lancé ailleurs,
  le HDR arrive une à deux secondes après son démarrage.
- **Analyse complète de la chaîne d'affichage**, maillon par maillon : signal de la carte graphique (RVB ou YCbCr,
  8 ou 10 bits), étalonnage HDR de Windows (couleurs modifiées ou neutres), HDR automatique, netteté et couleurs du
  pilote AMD, réglages du moniteur lus en DDC/CI (blanc, gamma, netteté). Ce qui est bon, ce qu'Auto IA a corrigé et
  ce qui reste à faire soi-même.
- **Moniteur remis sur la référence** : blanc 6500 K et gamma 2.2 par DDC/CI s'ils sont décalés et que le moniteur
  les propose (réglages personnels conservés). Tout est rétabli en changeant de profil.

### Version 2.13 — Image fidèle, comparaisons honnêtes, anti-cookie intelligent
- **Profil d'image « Fidèle »** (Médias › Dolby Vision) : l'image voulue par les développeurs des jeux, réglée
  d'après l'écran détecté. AstraHub lit ce que l'écran annonce (luminosité maximale, noir, couleurs) et l'étalonnage
  HDR de Windows, puis : HDR sur un vrai écran HDR (600 nits et plus, ou OLED dès 400 nits), SDR sur un écran HDR
  d'entrée de gamme ; aucune retouche (gamma, contraste, couleurs et blanc d'origine, étalonnage de Windows
  conservé) ; HDR automatique de Windows et netteté Radeon coupés ; en SDR sur un écran à large gamut, gestion
  automatique des couleurs de Windows. Tout est rétabli en revenant au profil Défaut ou en changeant de profil.
- **Analyse de l'écran** (profil Fidèle) : modèle, luminances, part du DCI-P3, étalonnage Windows, raisons du choix
  et valeurs à reporter dans l'étalonnage HDR des jeux (luminosité maximale, blanc papier 203 nits, noir au plus
  bas). Sans sonde, AstraHub se fie à ce que l'écran annonce et ne règle pas les menus des jeux.
- **Super Boost et Latency : comparaison honnête** : chaque partie note les réglages graphiques du jeu (fichiers de
  configuration connus, jeux Unreal et Unity) et la génération d'images (celle du jeu et AFMF du pilote AMD). Les
  parties avec et sans le mode ne sont comparées qu'à réglages identiques, et un écart de plus de 25 % est écarté ;
  la raison est affichée (« génération d'images différente », « réglages graphiques différents »…).
- **AstraBlocker 1.3.1, anti-cookie intelligent** : tout bandeau de cookies est refusé tout seul, même hors des
  gestionnaires connus : bouton « Tout refuser » ou « Continuer sans accepter » trouvé par son texte (7 langues),
  sinon paramètres ouverts et cases décochées, et bandeau masqué s'il n'y a aucun moyen de refuser. Jamais
  « Accepter » ; la page figée par le bandeau est débloquée.
- **AstraBlocker, About You** : le choix de la taille fonctionne de nouveau. Les domaines du site sont relevés dès
  le chargement, et un domaine du site pris par erreur pour une régie est oublié.

### Version 2.12 — Contrôle technique complet
- **Contrôle technique** (Entretien › Contrôle) : 69 points en 12 familles, pour jouer comme pour travailler :
  affichage, carte graphique, processeur et alimentation, mémoire, températures et charge, disques, réseau, Windows,
  sauvegarde et réparation, registre, sécurité, stabilité des 30 derniers jours. Les problèmes passent en premier,
  les points en ordre se replient (un clic les ouvre) et un filtre ne montre que les points à revoir.
- **Matériel** : définition native de l'écran, pilote graphique, planification GPU, plan d'alimentation, fréquence
  et cœurs du processeur, virtualisation (intégrité de la mémoire), quantité de mémoire et mémoire réservée, fichier
  d'échange, test de mémoire de Windows, températures (processeur par le module AMD, carte graphique, disques),
  programmes gourmands, usure de la batterie des portables.
- **Disques et réseau** : place récupérable (bouton vers Dyson), système de fichiers à réparer, TRIM et optimisation
  planifiée ; liaison et signal Wi-Fi, stabilité vers le routeur, accès à Internet (DNS, page de test de Microsoft,
  ping), proxy, fichier hosts (le bloc anti-pub d'AstraHub n'est pas compté).
- **Windows** : version, mises à jour (historique local et échecs en boucle), activation, redémarrage en attente,
  durée du démarrage, heure, services indispensables désactivés, son, périphériques en erreur, points de
  restauration, sauvegarde des fichiers, environnement de récupération.
- **Registre** : blocages posés par des stratégies (Windows Update, Defender, Store, Gestionnaire des tâches…),
  réglages laissés par des outils d'optimisation, démarrage vers des programmes disparus, modes de compatibilité,
  redirections de programmes, DLL imposées, variable PATH, programmes à moitié désinstallés. Les réglages sans effet
  mesurable (SystemResponsiveness, NetworkThrottlingIndex…) sont expliqués, pas « corrigés ».
- **Sécurité et stabilité** : antivirus, pare-feu, contrôle de compte, Secure Boot, TPM, BIOS ; écrans bleus et
  arrêts brutaux, pilote graphique relancé, erreurs WHEA et disques, mémoire épuisée, plantages de jeux et de
  programmes, services qui tombent.
- **Corrections** : seulement sur un clic. Celles du registre gardent les valeurs d'origine et s'annulent par
  « Annuler la correction » ; les autres ouvrent le bon réglage de Windows. AstraHub ne touche jamais au BIOS.
- Limites : la durée du démarrage et l'état des volumes ne se lisent qu'avec AstraHub en administrateur ; la
  température du processeur demande le module AMD ; le test d'Internet et de l'heure contacte les serveurs de
  Microsoft et 1.1.1.1 (aucune donnée personnelle) ; seules les sauvegardes courantes sont reconnues (OneDrive,
  Historique des fichiers, logiciels connus).

### Version 2.11 — Autres lanceurs, contrôle technique, plantages et saccades
- **Bibliothèque unifiée** : les jeux Epic Games, GOG Galaxy, Ubisoft Connect, EA app, Battle.net et Xbox / Game Pass
  sont trouvés dans les fichiers de leurs lanceurs et lancés par eux (filtre « Autres lanceurs »). Journal, mesures,
  rapport de partie, sauvegardes et profils de lancement fonctionnent aussi pour eux. Réglage :
  Paramètres › Emplacements des jeux › « Détecter les jeux des autres lanceurs ».
- **Jaquettes** : un jeu ajouté par dossier reçoit sa jaquette Steam en cherchant son nom (seul le nom du jeu est
  envoyé à Steam).
- **Contrôle technique** (Entretien › Contrôle, lecture seule) : écran branché sur la carte mère au lieu de la carte
  graphique, fréquence d'affichage sous le maximum (corrigeable en un clic), mémoire vive sous sa vitesse prévue
  (EXPO / XMP à activer soi-même dans le BIOS), carte graphique sur moins de lignes PCIe que prévu, santé et place
  libre des disques. Sur les cartes AMD, le lien PCIe réel est lu par le pilote AMD.
- **Diagnostic des plantages** : quand un jeu se ferme brutalement, AstraHub lit les journaux de Windows autour de
  ce moment (environ 8 s après) et affiche la cause probable : pilote graphique relancé (TDR), erreur matérielle
  WHEA, mémoire épuisée, disque illisible, logiciel incrusté (overlay), ou plantage du jeu lui-même avec le module
  en cause. Aussi sur la page du jeu, avec le nombre de plantages des 10 dernières parties.
- **Chasse aux saccades** : le rapport de partie montre la courbe du temps d'image, chaque saccade (image bien plus
  longue que ses voisines) et ce qui se passait à ce moment-là, présenté comme probable : mémoire vidéo pleine,
  mémoire vive saturée, un autre programme sur le disque ou le processeur (Defender, Steam…), processeur ou carte
  graphique au maximum. Le compteur apparaît dans l'affichage en jeu et dans le panneau Mesures.
- Limites : les causes des saccades sont des déductions (relevées une fois par seconde), pas des certitudes ; le
  diagnostic des plantages dépend de ce que Windows a enregistré.

### Version 2.10 — AstraBlocker et AstraHub se parlent
- **Liens nettoyés** : les traceurs ajoutés aux adresses (`utm_…`, `fbclid`, `gclid`, `msclkid`…) sont retirés avant
  l'ouverture de la page. Les autres paramètres de l'adresse ne sont pas touchés.
- **Bandeaux de cookies refusés** : AstraBlocker clique « Tout refuser » tout seul sur OneTrust, Didomi, Cookiebot,
  Sourcepoint, Quantcast, Usercentrics, Axeptio, tarteaucitron et d'autres. Il ne clique jamais « Accepter » : un
  bandeau sans bouton de refus reste affiché.
- **Liste des régies apprises** (icône AstraBlocker › Voir la liste) : le × débloque une régie partout, et elle ne
  sera plus jamais apprise.
- **AstraHub ↔ AstraBlocker** : le hub Sécurité affiche les chiffres de chaque navigateur (pubs, pop-ups, liens,
  cookies, régies apprises). Ils passent par le navigateur lui-même, rien ne passe par Internet. L'anti-pub gagne
  une liste « Régies apprises par AstraBlocker », désactivée par défaut car elle bloque pour tout le PC.
  Fonctionne avec l'extension installée depuis AstraHub (pas avec une copie placée ailleurs).
- **Priorité réseau du jeu** (Réseau › Optimisations, avec un avertissement) : pendant une partie de jeu PC, une
  règle Windows marque les paquets du jeu comme prioritaires. Elle est retirée à la fin de la partie, et Windows
  l'efface de toute façon au redémarrage. L'effet dépend du réseau : réel en Wi-Fi et avec les box qui respectent
  cette marque, nul ailleurs. Demande les droits administrateur.
- **Bilan de partie** : temps total passé sur le jeu, et badge « RECORD » quand un résultat bat le meilleur
  précédent (à partir de la 3e partie mesurée).
- L'extension garde le même dossier : redémarrez le navigateur après la mise à jour (ou rechargez-la).

### Version 2.09 — AstraBlocker apprend tout seul
- **Détecteur de pubs** : AstraBlocker ne compte plus seulement sur des listes. Il reconnaît les pubs des régies
  inconnues, celles qui changent de nom de domaine sans arrêt, à leur forme et à leur comportement :
  - bannières aux formats publicitaires standard (300×250, 728×90…) venues d'un autre site ;
  - blocs de vignettes « sponsorisées » dont les liens passent par un traceur de clics ;
  - fausses notifications et bulles flottantes (« Get a Free VPN »…), même cachées dans le code du site
    lui-même : elles sont retirées avant même de s'afficher.
- **Apprentissage** : la régie prise sur le fait est apprise. Ses scripts ne se chargent plus sur ce site, puis
  partout dès qu'elle est vue sur deux sites. Le domaine qui sert la mise en page d'un site (son CDN) n'est
  jamais pris pour une régie.
- **Bloquer un élément** (icône AstraBlocker) : on clique sur ce qui reste, la molette agrandit la sélection,
  et c'est bloqué pour de bon sur ce site. Un clic sur une pub pendant le choix ne l'ouvre jamais.
- **Oublier ce qu'AstraBlocker a appris sur ce site** (icône) : pour réparer un site gêné par erreur.
- Jamais touchés : vidéos intégrées, cartes, captchas, paiements, réseaux sociaux, fenêtres de discussion,
  de cookies et formulaires. Le détecteur reste léger, même sur les très grosses pages.
- L'extension garde le même dossier : redémarrez le navigateur après la mise à jour (ou rechargez-la).

### Version 2.08 — AstraBlocker
- **AstraBlocker** : l'extension « Pubs YouTube » devient le bloqueur complet d'AstraHub pour Chrome, Edge et
  Brave (hub Sécurité). Tout se passe dans le navigateur : rien n'est envoyé nulle part.
  - **Pubs de tous les sites** : les domaines de vos listes de l'anti-pub, sous-domaines compris, et les grandes
    régies publicitaires sont bloqués, même avec le « DNS sécurisé » du navigateur. Les emplacements de pub
    vides sont repliés.
  - **Anti pop-up intelligent** : une fenêtre ne s'ouvre que si l'on a vraiment cliqué sur ce qui la demande.
    Sont stoppés les pop-ups au clic dans le vide ou sur un calque invisible, les liens détournés, les
    pop-unders, les onglets ouverts vers une régie, la redirection de l'onglet juste après un pop-up et les
    rafales de boîtes d'alerte. Les fenêtres « désactivez votre bloqueur » sont retirées et la page défile de
    nouveau.
  - **Notifications** : une demande d'autorisation qui ne suit pas un clic est refusée d'office.
  - **Icône dans le navigateur** : ce qui est bloqué sur l'onglet, le total, et un interrupteur pour couper
    AstraBlocker sur un site qui ne marcherait plus.
- **YouTube** : fin de l'écran gris « null » qui apparaissait parfois en enchaînant les vidéos. Les Shorts
  sponsorisés sont sautés tout seuls, et les promos (YouTube Premium, produits, billets de concert) masquées.
- L'extension garde le même dossier : si elle est déjà chargée, redémarrez le navigateur après la mise à jour
  (ou rechargez-la) et acceptez ses nouvelles autorisations.

### Version 2.07 — Pubs YouTube : fin du faux écran d'erreur
- **Pubs YouTube** : sur un compte que YouTube a repéré comme utilisant un bloqueur, la page affichait
  « Un problème est survenu » (code 282054944) par-dessus la vidéo, alors que le son et l'image continuaient
  derrière. YouTube vérifie une liste signée de champs de sa réponse, dont son message anti-bloqueur, que
  l'extension retirait. L'extension laisse maintenant ce message en place et ferme la fenêtre quand YouTube
  l'affiche : la vidéo s'affiche normalement, ouverte directement ou depuis YouTube.
- Après la mise à jour d'AstraHub, redémarrez le navigateur (ou rechargez l'extension) pour prendre la nouvelle
  version de l'extension.

### Version 2.06 — le bloqueur de pubs YouTube
- **Sécurité → Pubs YouTube** : une extension faite par AstraHub pour Chrome, Edge et Brave. Elle retire les pubs
  avant, pendant et après les vidéos, ainsi que celles de l'accueil, de la recherche et à côté des vidéos.
- Quand YouTube veut faire patienter le temps d'une pub, l'extension demande le début de la vidéo au serveur de
  l'appli iPhone de YouTube, qui la sert sans pub : la vidéo démarre tout de suite, sans écran noir.
- La carte guide l'installation en trois étapes (préparer, ouvrir la page des extensions, charger le dossier) et
  montre si l'extension est active dans chaque navigateur. Elle se met à jour avec AstraHub, au redémarrage du
  navigateur. Rien n'est téléchargé, et l'extension ne parle qu'à YouTube.
- Limites : sauter loin dans la vidéo pendant les premières secondes peut charger un instant. Firefox n'est pas
  pris en charge (il n'accepte que les extensions signées).

### Version 2.05 — le hub Entretien refait
- **Dyson** : une vraie icône d'aspirateur et une animation d'aspiration. Les catégories en cours de nettoyage
  s'envolent dans l'embout, puis une coche s'affiche à la fin. Les catégories ont chacune leur couleur, avec une
  barre qui montre la part de chacune. À droite : le nettoyage profond, les disques et les vieux fichiers oubliés.
- **Réseau** : un bandeau avec le schéma PC → box → Internet et le temps de réponse de chaque lien, quatre cases
  de chiffres, le comparateur de DNS en liste avec des barres, et les optimisations à côté.
- **Drivers** : la carte graphique en carte à part, les mises à jour avec leurs badges (stable, facultative,
  bêta), la mise à jour automatique et la liste des cartes graphiques, puis les pilotes installés.
- **Sécurité** : un bouclier qui résume l'état des quatre protections, puis les cartes Anti-pub, Anti pop-up,
  Règles, Fenêtres fermées et Périmètre.

### Version 2.04 — Mods et Sauvegardes refaits
- **Sauvegardes** : un bandeau avec les jeux à l'abri, le nombre de versions, la taille des archives, la dernière
  sauvegarde et la mosaïque des jeux protégés. Réglages sur deux colonnes, chaque jeu en carte avec son état et
  la frise de ses versions, chacune avec « Remettre en place ».
- **Mods** : les jeux avec leur pochette à gauche (ceux qui ont des mods en tête), le jeu choisi en bandeau avec
  son image, ses chiffres et ses boutons. Les mods en liste ordonnée, avec un repère quand un mod remplace un
  fichier du jeu.
- **Glisser-déposer** : une archive .zip ou un dossier lâché sur la page Mods s'ajoute directement.

### Version 2.03 — Dolby Vision, Dolby Atmos et le Journal refaits
- **Dolby Vision** : un bandeau avec le profil actif, la pastille HDR et un aperçu avant / après sur une image de
  vos jeux, à comparer en glissant. L'image change à chaque visite, et un bouton en propose une autre.
- **Profils en cartes illustrées** : chaque carte montre l'effet du profil sur la même image.
- **Dolby Atmos** : le thème actif avec la vraie courbe de l'égaliseur, la sortie, le son spatial et le volume.
  Chaque thème montre sa courbe, et l'égaliseur passe en curseurs verticaux (10 bandes et préampli).
- **Journal** : un bandeau « jeu du mois » avec l'image et le logo du jeu (un clic ouvre sa page), quatre chiffres,
  les 14 derniers jours, l'activité, les plus joués et les dernières parties avec leurs pochettes. Clic droit sur
  une partie : page du jeu ou retirer du journal.

### Version 2.02 — le hub Performances refait
- **Super Boost et Latency refaits** dans le style de la bibliothèque et de la page de jeu : un bandeau avec la
  grande tuile animée (éclair qui se charge, radar qui tourne), l'état, et les boutons Activer, Test précis et
  Dernier rapport.
- **Effet mesuré en cartes de couleur** : images/s, 1 % low, latence et parties mesurées, avec et sans le mode.
  Sans mesure, la carte le dit au lieu d'afficher un chiffre.
- **Latency** : précision du minuteur de Windows et fréquence de l'écran lues en direct.
- **Réglages compacts** sur deux colonnes, avec « en jeu » ou « au départ ». L'explication et la valeur actuelle
  s'affichent au survol.
- **Services et applications du Super Boost en étiquettes** : un clic pour activer ou désactiver, clic droit pour
  retirer, « + Ajouter » pour compléter la liste. Les modes hardcore sont dans une carte orange à part.
- **Correctif** : quand GitHub limite les vérifications (60 par heure depuis une même connexion), la recherche de
  mise à jour l'explique et indique l'heure du prochain essai, au lieu de dire qu'il n'y a pas de connexion.

### Version 2.01 — la bibliothèque de la maquette
- **Bibliothèque refaite** comme la maquette : grandes pochettes sans cadre, inclinées vers la souris avec leur
  reflet. Au survol : bouton Jouer, nom du jeu et dernière partie (« 58 min · hier », « Joué le 26 nov. »).
- **Un clic sur une pochette ouvre la page du jeu.** Clic droit : Jouer, page du jeu, réglages, mods, actualités,
  dossier, masquer.
- **Barre d'outils** : recherche, filtres avec leur nombre de jeux, tri (récents, nom, temps de jeu), vue en
  pochettes ou en liste (mémorisés), actualiser et ajouter.
- **Page de jeu** : bouton pour masquer ou réafficher le jeu dans la bibliothèque.
- **Correctif** : en mode Clair, le nom des jeux sans pochette était illisible.

### Version 2.0 — la grande refonte
- **Thèmes** : quatre modes (Sombre retravaillé, Noir OLED, Clair, Suivre Windows) combinés avec sept couleurs
  d'accent, appliqués tout de suite à toute l'application. « Suivre Windows » passe en clair ou en sombre en même
  temps que Windows.
- **Dock flottant** à la place de la barre latérale : logo en haut, les cinq hubs dans une pastille au centre (leur
  nom s'affiche au survol), processeur, carte graphique et mémoire en petits anneaux en bas.
- **Nouvel accueil** : « Bonjour » ou « Bonsoir », un grand bloc « Reprendre » avec le dernier jeu lancé (image du
  jeu tirée du cache de Steam, bouton Jouer), des raccourcis Super Boost et Latency avec leur interrupteur, le
  profil d'image et le thème de son actifs, puis les jeux récents. Le suivi du PC reste en dessous.
- **Page de jeu** : un clic sur une pochette ouvre la page du jeu, avec Jouer, le profil de lancement, les réglages,
  le dossier, les mods et les actualités. Mesures de la dernière partie en couleur : images par seconde (vert dès
  100, orange de 60 à 99, rouge en dessous), 1 % low (comparé à la moyenne) et latence (vert sous 25 ms, rouge
  au-delà de 50 ms). Effet mesuré du Super Boost sur ce jeu, sauvegardes et réglages du jeu.
- **Batterie de la souris** dans la pastille du haut, à côté de celle de la manette : souris Bluetooth (le
  pourcentage lu par Windows) et souris MCHOSE. Seuls les appareils détectés s'affichent ; sans aucun appareil, pas
  de pastille. Alerte une fois sous 15 %.
- **Plus rapide et plus léger** : l'interface ne se fige plus environ 1 seconde à chaque lancement de jeu ;
  l'application n'est plus compressée, ce qui fait environ 80 Mo de mémoire en moins et un démarrage plus rapide ;
  le cache des jaquettes est plafonné à 48 Mo ; l'onglet Super Boost s'ouvre sans à-coup.
- **Restaurations plus sûres** : le Super Boost garde la priorité choisie pour le jeu ; Latency se désactive même si
  un écran a été débranché ; l'image d'origine n'est plus perdue si un retour échoue ; les réglages réseau, Wi-Fi,
  DNS et le processeur toujours éveillé gardent leur valeur d'origine tant que la remise n'a pas réussi ; les
  réglages des émulateurs enregistrent l'origine avant de rien modifier ; un profil Cemu modifié à la main est
  conservé.
- **Autres correctifs** : sauvegardes de parties avec des fichiers datés d'avant 1980, enregistrements simultanés
  d'un même fichier, lecture de la bibliothèque pendant une analyse, surveillance des dossiers de jeux qui
  s'arrêtait, jaquettes téléchargées deux fois en même temps, recherche des pilotes en parallèle, vérification plus
  stricte de la signature de l'installateur AMD, son spatial « Défaut » qui ramenait un ancien réglage.

### Version 1.74 — boutons aux couleurs de la manette
- **Boutons de la manette aux couleurs officielles** dans le mode canapé : bouton noir mat, lettre ou symbole en
  couleur comme sur la manette. Xbox : A vert, B rouge, X bleu, Y jaune. PlayStation : triangle vert, rond rouge,
  croix bleue, carré rose (formes tracées au trait). Gâchettes et touches du clavier restent neutres.
- **Correctif** : la rangée des consoles se referme tout de suite quand on passe à un autre onglet (manette, clic ou
  survol de la souris) ; elle pouvait rester affichée tant que la souris était en haut de l'écran.

### Version 1.73 — onglets Consoles et interrupteur des mesures
- **Mode canapé en 3 onglets** : Reprendre, Jeux PC (Steam compris) et Consoles. L'onglet Émulateurs disparaît.
- **Onglet Consoles** : au survol de la souris ou à la manette, une rangée s'ouvre avec le logo officiel de chaque
  console et son nom dessous ; les jeux y sont rangés par console. LB / RB changent d'onglet, LT / RT de console
  (F1 / F2 au clavier). Les logos (domaine public, Wikimedia Commons) sont rangés dans l'application : rien n'est
  téléchargé pendant l'utilisation.
- **Interrupteur des mesures** : tout en haut du panneau Mesures. Éteint, AstraHub ne mesure plus rien pendant les
  parties (pas d'affichage en jeu, pas de rapport de fin de partie). Ctrl + Maj + F les rallume avec l'affichage.

### Version 1.72 — le fondu des couleurs, pour de vrai
- **Les couleurs du jeu glissent enfin** d'un jeu à l'autre : WPF figeait la couleur d'accent dès qu'elle était dessinée, ce qui empêchait l'animation de la 1.71. Corrigé.
- **Son du défilement sans retard** : la sortie audio est ouverte une fois, dès l'arrivée dans le mode canapé (Windows mettait environ 0,3 s à l'ouvrir à chaque son).
- **Un « toc » plus crémeux** : même note qu'avant, attaque plus douce, sans le petit clic aigu.

### Version 1.71 — sons et couleurs plus doux
- **Nouveau son de lancement** : un arpège clair qui monte, à la place du souffle.
- **Son du défilement** entre les jeux plus présent (un « toc » doux), aussi quand on clique une jaquette du bandeau.
- **Les couleurs du jeu glissent** en douceur d'un jeu à l'autre (boutons, soulignement, menu, pastille, lueur du fond) au lieu de changer d'un coup.

### Version 1.70 — un mode canapé plus vivant
- **Écran de veille** : après quelques minutes sans rien toucher, les grandes images de vos jeux défilent lentement, avec l'heure et la date. Un bouton, une touche ou la souris ramène où vous étiez.
- **Lancement en grand** : l'image du jeu remplit l'écran et se resserre doucement, puis son logo Steam (ou sa jaquette) apparaît avant que le jeu prenne l'écran.
- **Les couleurs du jeu** : boutons, soulignement, menu et lueur du fond prennent les couleurs de la jaquette du jeu choisi. Dans la bibliothèque, un halo de la même couleur apparaît au survol d'une carte.
- **Sons de l'interface** : de petits sons fabriqués par AstraHub lui-même (aucun fichier, aucun outil extérieur), au volume de Windows.
- Menu « Réglages du mode canapé » : délai de l'écran de veille (3, 5, 10 min ou jamais), sons et couleurs du jeu activables ou non.

### Version 1.69 — un mode canapé plus épuré
- **Une seule rangée d'étagères** à côté du logo, parcourue avec LB / RB : Reprendre, Jeux PC, Steam, puis une étagère par console, puis Émulateurs. Plus de bascule Jeux PC / Émulateurs (LT / RT).
- **La grande image du jeu en fond** : pour un jeu Steam, celle de sa page dans la bibliothèque Steam, lue dans le cache local de Steam (rien n'est téléchargé) ; sinon la jaquette floutée, comme avant. La boîte 3D et le bandeau de jaquettes restent.
- **Une seule ligne d'infos** sous le titre (temps de jeu, dernière partie, profil ou émulateur). Sauvegarde, mise à jour, émulateur choisi et menu rapide passent dans le menu du jeu (Y).
- **Trois aides au lieu de six** : Jouer, Options, Quitter. X (profil ou boîte) et Start (menu rapide) marchent toujours.
- Les grandes images sont décodées hors du fil d'interface et gardées en mémoire native : le défilement reste fluide.

### Version 1.68 — correctif du panneau Mesures
- Le bouton **Mesures** (jauge en haut) ouvrait une erreur « TargetType 'Button' » au lieu du panneau : les boutons de choix du coin de la pastille utilisaient un style incompatible. Corrigé.

### Version 1.67 — mesures en jeu : FPS, latence, températures
- **Moteur de mesure maison** : AstraHub lit les événements d'affichage que Windows publie déjà (DXGI, Direct3D 9,
  noyau graphique) et suit chaque image du jeu jusqu'à l'écran. Rien n'est injecté dans le jeu, aucun outil externe.
  Mesuré : FPS, 1 % low, et **latence d'affichage** (début du travail de l'image → image à l'écran), en plein écran
  comme en fenêtré (image composée par Windows). DirectX 9 à 12, Vulkan et OpenGL. Nécessite le mode administrateur.
- **Affichage en jeu** : nouvelle icône carrée « compteur » en haut (Ctrl + Maj + F, même en pleine partie). Une
  pastille aux couleurs du thème dans le coin choisi : FPS, 1 % low, latence, processeur et carte graphique (charge et
  température, orange puis rouge quand ça chauffe). Transparente aux clics, elle ne prend jamais le clavier au jeu et
  ne change pas son mode d'affichage.
- **Température du processeur** (Ryzen) : lue par le module de mesure officiel d'AMD, en lecture seule, après
  acceptation de sa licence (une fois). Il tourne dans un petit processus à part : un souci du module ne peut pas
  fermer AstraHub. Il s'appuie sur le pilote installé avec AMD Software. Processeurs Intel : non disponible (Windows
  ne la donne pas sans pilote tiers).
- **Carte graphique** : charge et température par le pilote AMD (ADLX) ou NVIDIA (NVML).
- **Rapport de fin de partie** : après 5 minutes de jeu, une carte résume FPS moyens, 1 % low, latence et
  températures maximales, avec l'écart par rapport à la partie précédente. L'historique s'affiche dans le Journal
  et sur la fiche du jeu.
- **Effet mesuré** dans Super Boost et Latency : FPS, 1 % low et latence (ms) avec et sans le mode, comparés
  automatiquement sur vos parties du même jeu ; et un **test précis** (40 s sans, 40 s avec, puis tout est remis
  comme avant).
### Version 1.66 — batterie des manettes PlayStation
- **DualSense, DualSense Edge et DualShock 4** : leur batterie s'affiche maintenant comme celle d'une manette Xbox
  (jauge du mode canapé, éclair en charge, tuile du haut, alerte sous 15 %). AstraHub lit la charge dans ce que la
  manette envoie, sans rien lui envoyer ni la bloquer. En USB : toujours. En Bluetooth : quand la manette est déjà en
  mode complet (Steam ouvert, ou un jeu qui la gère) ; sinon rien n'est affiché, pour ne pas la rendre inutilisable
  ailleurs. Paliers de 10 % donnés par la manette. Une manette réservée par DS4Windows ou DSX en mode exclusif
  n'est pas lisible.
### Version 1.65 — la manette du mode canapé devient une jauge de batterie
- **Manette-jauge** : dans le mode canapé, l'icône de la manette se remplit d'un liquide vert qui ondule selon la
  batterie (rouge sous 15 %). En charge, un petit éclair apparaît, le liquide bout (bulles) et monte au fil de la
  charge. L'icône reste toujours affichée : estompée et vide sans manette, pleine dès qu'une manette est connectée ;
  contour seul si Windows ne donne pas la batterie. L'animation ne tourne que quand le mode canapé est devant.
- Hors du mode canapé, la tuile batterie du haut n'apparaît toujours que lorsqu'une manette est détectée.
### Version 1.64 — batterie de la manette, actualités des jeux, reprendre en un clic
- **Batterie de la manette** : une tuile apparaît en haut à droite dès qu'une manette est connectée, la pile se
  remplit selon la charge et passe au rouge sous 15 %. Dans le mode canapé, le pourcentage s'affiche à côté de l'icône
  de la manette. Sous 15 %, une alerte (dans AstraHub, en notification Windows si un jeu est devant, ou dans le mode
  canapé). Manette Xbox en Bluetooth : le même pourcentage que les Paramètres de Windows ; avec l'adaptateur sans fil
  ou d'autres manettes, ce que Windows en donne. Une manette qui ne donne rien à Windows n'affiche rien.
- **Actualités des jeux Steam** : nouvelle icône sur les jeux Steam de la bibliothèque (au survol) avec les annonces
  officielles des développeurs (mises à jour signalées), et « Actualités du jeu » dans le menu du jeu du mode canapé
  (bouton Y), lisibles à la manette et ouvrables dans Steam. La fiche du jeu indique « Mis à jour il y a … » après un
  patch récent. Seul le numéro du jeu est envoyé à Steam ; les annonces sont le plus souvent en anglais.
- **Reprendre** : clic droit sur l'icône AstraHub près de l'horloge › « Reprendre : dernier jeu », qui le relance sans
  ouvrir AstraHub (profil et réglages du jeu appliqués). Le mode canapé s'ouvre toujours sur l'étagère « Reprendre ».
### Version 1.63 — icônes du haut aux couleurs du thème
- Les cinq icônes carrées en haut à droite (réglages, thèmes, mode canapé, Super Boost, Latency) prennent le dégradé
  du thème choisi, comme l'icône d'AstraHub : elles étaient presque noires et se lisaient mal.
- Allumées, elles gardent leur halo lumineux (et la charge de l'éclair, le radar de Latency) : on voit toujours d'un
  coup d'œil ce qui est actif. Les réglages ouverts s'allument aussi d'un halo.
### Version 1.62 — mode canapé enfin fluide
- **Vraie cause des ralentissements trouvée** : une fenêtre qui couvre l'écran pixel pour pixel est prise par Windows et
  le pilote graphique pour un jeu en plein écran, et le rythme d'affichage d'AstraHub se dérègle. Mesuré sur un écran
  280 Hz : 115 à 140 images en retard toutes les 5 s, contre 0 avec une fenêtre plus courte d'un seul pixel. Les vidéos
  n'y étaient pour rien, contrairement à ce qu'annonçait la 1.61 (leur mise en pause reste proposée, désactivable).
- Le mode canapé fait donc 1 pixel de moins en hauteur ; la dernière ligne est couverte par une fine bande noire, et la
  barre des tâches reste cachée comme en plein écran. Rien ne change à l'œil.
- **Jaquettes tassées corrigées** : après un boîtier plus large (PS3, PS4…), la jaquette suivante pouvait s'afficher
  écrasée sur la gauche, le plastique du boîtier dépassant à droite.
### Version 1.61 — mode canapé : les vidéos en pause, la priorité au défilement
- **Cause des ralentissements trouvée** grâce au mouchard de la 1.60 : une vidéo qui tourne en même temps (YouTube,
  Netflix, lecteur IPTV…) change le rythme auquel Windows compose l'écran. Mesuré : 50 à 100 images en retard toutes
  les 5 s avec une vidéo, 1 à 4 sans.
- **Vidéos en pause à l'ouverture** : ce qui joue (Chrome, Edge, Spotify, et tout lecteur qui se déclare à Windows) est
  mis en pause à l'ouverture du mode canapé, puis relancé à sa fermeture — seulement ce qu'AstraHub a mis en pause.
  Un lecteur qui ne se déclare pas à Windows n'est pas vu et continue : à mettre en pause soi-même.
- **Priorité au mode canapé** tant qu'il est devant : processeur au-dessus des applications ordinaires, sans économie
  d'énergie de Windows, et priorité haute sur la carte graphique. Tout est rendu dès qu'une partie passe devant ou que
  le mode canapé se ferme ; seule la priorité d'AstraHub change, rien n'est écrit dans le système.
- Les deux se règlent dans le menu rapide du mode canapé (bouton Start) › Fluidité du mode canapé.
### Version 1.60 — mode canapé : chasse aux derniers ralentissements
- **Mouchard d'à-coups** : tant que le mode canapé est devant, AstraHub repère chaque image affichée en retard et note
  dans son journal, toutes les 5 s et seulement s'il y en a eu, combien, la pire, ce qui occupait AstraHub à ce
  moment-là et les nettoyages de mémoire. De quoi trouver la cause exacte d'un ralentissement qui n'arrive que de
  temps en temps.
- Les jaquettes en grand sont préparées d'avance au format d'affichage, hors de l'écran : le rendu n'a plus à les
  convertir juste après un changement de jeu. Les douze dernières restent prêtes pour un retour en arrière.
- Le fond flouté réutilise sa mémoire de travail au lieu d'en demander à chaque jeu (moins de nettoyages de mémoire
  pendant le défilement).
### Version 1.59 — le mode canapé s'ouvre sur un coup de foudre
- **Nouvelle ouverture du mode canapé** : deux lueurs lointaines dans le ciel, puis la foudre tombe du haut de l'écran
  et frappe la pointe de l'éclair du logo. Son tracé, brisé et ramifié, est tiré au hasard : il change à chaque
  ouverture. À l'impact, un éclat bref, l'éclair du logo s'allume chauffé à blanc puis refroidit, l'onde de lumière
  s'étend, et la foudre scintille une seconde fois avant de s'éteindre, comme un vrai éclair. Puis « AstraHub — mode
  canapé » et l'écran des jeux. Environ 1,8 s ; un bouton, une touche ou un clic passe directement aux jeux.
- Les animations de l'ouverture suivent aussi la fréquence de l'écran (elles restaient à 60 images/s).
### Version 1.58 — mode canapé sans à-coup au changement de jeu
- **Plus d'à-coup en passant d'un jeu à l'autre** : le fond flouté du jeu choisi était fabriqué sur le fil d'interface
  (9 à 14 ms, soit 3 à 5 images perdues en pleine animation sur un écran 280 Hz). Il est maintenant calculé en
  arrière-plan, directement sur les pixels ; mesuré sur 12 changements de jeu : plus aucune image en retard (pire
  écart 8 ms, contre 30 ms avant), y compris en défilement rapide bouton tenu.
- **Mode canapé au repos aussi à la fréquence de l'écran** (balancement de la boîte compris) : l'horloge qui le
  cadence n'était pas prise en compte par Windows et l'image retombait à 64 images/s entre deux mouvements.
  Coût mesuré : environ 10 % d'un cœur du processeur tant que le mode canapé est devant, rien pendant une partie.
- **Notes de mise à jour** : les lignes coupées du README sont recollées dans la release GitHub, la fenêtre de mise
  à jour ne coupe plus les phrases en plein milieu (y compris depuis une ancienne version d'AstraHub).
### Version 1.57 — mode canapé fluide, profils de lancement qui agissent
- **Mode canapé fluide** : ses animations suivent maintenant la fréquence de l'écran (280 images/s sur un écran
  280 Hz) au lieu des 60 images/s de la fenêtre principale ; mesuré sur 2560×1440 : une image toutes les 3,6 ms, sans
  à-coup, contre des écarts de 7 à 18 ms avant. La manette est lue à chaque image affichée (avant : un minuteur de
  16 ms qui en mettait 26 en moyenne et jusqu'à 43). La rotation de la boîte au stick droit va à la même vitesse quelle
  que soit la fréquence. Quand une partie est en cours, le mode canapé ne redessine plus rien et lit la manette lentement.
- **Profils de lancement (Performance, Équilibré, Qualité)** : les réglages du pilote AMD sont maintenant écrits dans le
  bon ordre (l'interrupteur d'une fonction avant son niveau : le pilote refusait le filtrage anisotrope 16× et la
  netteté quand la fonction était coupée), et un niveau à 0 n'est plus noté pour la remise en place.
- **The Long Drive** pris en charge (fichier `settings.tldc`) : distance d'affichage, rétroviseurs, filtrage,
  anticrénelage, post-traitement, reflets, herbe, terrain lointain, brume de chaleur, ombres des nuages.
- Le message au lancement dit ce qui a vraiment changé (« 10 réglages changés : … », « pilote AMD déjà réglé ainsi »,
  « réglages du jeu déjà à ce niveau », ou « réglages de X inconnus d'AstraHub »), et le journal les détaille.
### Version 1.56 — corrections
- Fenêtre de mise à jour : les nouveautés tiennent dans leur cadre et se lisent en entier (retour à la ligne, défilement).
- Réseau : l'interrupteur des économies d'énergie de la carte ne reste plus grisé après son activation (la page attend
  que la carte ait redémarré avant de se relire), et peut toujours être coupé pour tout remettre.
### Version 1.55 — page Réseau (Entretien)
- **Connexion** : Ethernet ou Wi-Fi (réseau, signal, bande 2,4 / 5 / 6 GHz, canal, norme, débits), adresse et box.
  **Tester la connexion** : latence, variation et pertes jusqu'à la box puis jusqu'à Internet, et ce qui coince.
- **DNS** : comparatif mesuré depuis chez vous (Cloudflare, Google, Quad9, AdGuard, OpenDNS et ceux de la box), sur des
  sites courants et sur des noms jamais demandés. « Utiliser » en un clic (IPv4 et IPv6) ; « Remettre mes DNS ».
- **Optimisations réversibles** : économies d'énergie de la carte réseau (Ethernet vert, EEE, Giga Lite…), Wi-Fi à
  pleine puissance sur secteur, réception TCP automatique remise sur « normal » si un optimiseur l'avait bridée,
  partage des mises à jour Windows avec d'autres PC coupé. Vider le cache DNS.
### Version 1.54 — mises à jour automatiques
- **Paramètres** : une roue dentée en haut à gauche (allumée sur la page Paramètres) remplace l'entrée du menu.
- **Mises à jour** (Paramètres) : bouton « Rechercher une mise à jour », recherche au démarrage puis toutes les
  6 heures, depuis les releases GitHub d'AstraHub (rien sur l'utilisateur n'est envoyé).
- Nouvelle version trouvée : une fenêtre la présente avec ses nouveautés, « Mettre à jour », « Plus tard » ou « Ignorer
  cette version ». Avec la **mise à jour automatique**, AstraHub annonce qu'il se met à jour, jamais pendant une partie.
- Le setup téléchargé est vérifié par son empreinte SHA-256 publiée par GitHub, puis installé en silence dans le dossier
  d'AstraHub ; AstraHub se ferme et se rouvre tout seul. AstraHub caché dans la zone de notification : une notification
  prévient, la fenêtre s'ouvre au retour.
### Version 1.53 — une icône pour Super Boost, une pour Latency
- **Super Boost** : un éclair. Actif : tuile allumée aux couleurs du thème, une charge de lumière remonte l'éclair.
- **Latency** : une cible. Actif : tuile allumée en cyan, un radar tourne autour.
- Les deux se lisent d'un coup d'œil, séparément ; petit rebond à l'allumage ; un clic ouvre les réglages du mode.
  Les animations s'arrêtent quand AstraHub n'est pas au premier plan.
### Version 1.52 — une icône pour Super Boost et Latency
- Les deux pastilles du haut sont remplacées par une seule icône carrée, à côté du thème et du mode canapé : éteinte au
  repos ; allumée aux couleurs du thème, avec un halo et une onde, quand Super Boost ou Latency est actif ; deux ondes
  quand les deux le sont. Petit rebond à l'allumage. L'info-bulle donne l'état de chacun ; un clic ouvre leurs réglages.
- Les ondes s'arrêtent quand AstraHub n'est pas au premier plan (rien ne tourne derrière un jeu).
### Version 1.51 — menu en cinq familles
- Le menu de gauche passe de 12 onglets à 5 : **Accueil**, **Jeux** (Bibliothèque, Émulateurs, Mods, Sauvegardes,
  Journal), **Performances** (Super Boost, Latency), **Image et son** (Dolby Vision, Dolby Atmos), **Entretien**
  (Dyson, Drivers, Sécurité). Chaque famille a ses pages en haut ; la dernière vue de chacune est retenue.
- Nouvelles entrées : icône dans une tuile (dégradé du thème une fois choisie), nom et contenu de la famille.
- **Paramètres** passe en bas, au-dessus des jauges. Rien n'est retiré : toutes les pages restent les mêmes.
### Version 1.50 — mode canapé fluide et animation d'ouverture
- **Plus fluide** : le mode canapé ne force plus un nouveau dessin de tout l'écran à chaque image (sur un écran 240 ou
  280 Hz, c'était 4 à 5 fois plus de travail que nécessaire). Manette lue 60 fois par seconde ; roue de chargement
  arrêtée quand elle est cachée ; grandes jaquettes et temps de jeu Steam lus hors du fil d'interface ; recherche de
  manette en arrière-plan ; boîte 3D mise à jour 60 fois par seconde, à la même vitesse quel que soit l'écran.
- Animations de toute l'application limitées à 60 images par seconde.
- **Animation d'ouverture** du mode canapé : l'éclair d'AstraHub dans un éclat de lumière, puis l'écran se dévoile
  (en-tête, jeu choisi, boîte, jaquettes une à une). N'importe quel bouton la passe.
### Version 1.49 — profils de lancement et mode canapé complet
- **Profils de lancement** pour chaque jeu PC (jamais l'émulation) : Mes réglages, Performance, Équilibré, Qualité. Choix
  sur la carte du jeu (un clic passe au suivant), dans ses réglages, ou dans le mode canapé.
- **Réglages du jeu** écrits dans son propre fichier avant le lancement : Counter-Strike 2, The Witcher 3, Starfield,
  Assassin's Creed Shadows (réglages personnalisés), 007 First Light et les jeux Unreal Engine (dont Borderlands 4,
  Mafia The Old Country). La résolution n'est jamais changée. « Mes réglages » remet les valeurs d'origine, sauf celles
  changées depuis dans le jeu. Un profil peut reprendre les réglages faits dans le menu du jeu.
- **Pilote AMD** pendant la partie : Anti-Lag, Chill, synchro verticale, Enhanced Sync, netteté Radeon, filtrage
  anisotrope, tessellation. Remis à la fermeture du jeu (ou au démarrage suivant après une coupure). ADLX ne donne pas
  accès aux profils par jeu d'Adrenalin : c'est le réglage global qui change, le temps de la partie ; un profil créé
  dans Adrenalin pour ce jeu reste prioritaire. Le mode Latency garde la main sur ses propres réglages.
- Jeux inconnus d'AstraHub : seule la partie pilote s'applique, et c'est indiqué.
- **Mode canapé** : deux modes, Jeux PC et Émulateurs (gâchettes LT / RT, F1 / F2). Émulateurs : reprises, consoles,
  tous les jeux, émulateurs eux-mêmes ; boîte en grand avec la fiche du jeu ; boîte 3D et jaquette à la manette ;
  ambiance à la couleur de la console. **Menu rapide** (Start, Tab) : Super Boost, Latency, image, son, mémoire,
  réglages des émulateurs, recherche d'émulateurs, veille.
### Version 1.48 — sauvegardes, journal et mode canapé
- L'onglet **Bibliothèque** regroupe trois vues : Jeux, Sauvegardes, Journal. Aucun onglet de plus dans le menu.
- **Sauvegardes** : après chaque partie, les sauvegardes du jeu sont copiées dans une archive ZIP datée (Documents\AstraHub\
  Sauvegardes, modifiable), seulement si quelque chose a changé ; 10 versions par jeu. Restauration en un clic, jeu fermé ;
  l'état actuel est gardé avant. Emplacements : dossiers choisis, liste publique Ludusavi / PCGamingWiki, moteurs Unity et
  Unreal, émulateurs (Switch, PS2, PS3, PS4, PSP, Vita, Wii, GameCube, Wii U, 3DS, consoles à cartouche). Non copiées :
  les sauvegardes du Registre ou seulement en ligne. Cartes mémoire PS2 / GameCube communes à plusieurs jeux : signalé.
- **Journal** : temps de jeu par jour, calendrier d'activité, jeux les plus joués (avec le temps tenu par Steam), dernières
  parties, énergie estimée. Les jeux lancés hors d'AstraHub comptent aussi. Reste sur le PC.
- **Mode canapé** (bouton manette en haut, ou F11) : tous les jeux en plein écran, boîtes 3D en grand (stick droit pour les
  tourner), manette Xbox ou compatible XInput, DualShock 4 / DualSense, clavier ou souris.
### Version 1.47 — consommation électrique en temps réel
- Nouvelle carte **Alimentation** sur le Tableau de bord : puissance fournie au PC, courbe, plus forte valeur vue.
- **Mesuré** : processeur (compteurs d'énergie de Windows), carte graphique AMD (carte entière, pilote) ou NVIDIA
  (NVML) ; sur un portable débranché, le total lu sur la batterie.
- **Estimé, et affiché comme tel** : le reste du PC (carte mère, RAM, disques, ventilateurs, USB) et la puissance à la
  prise (rendement 80 PLUS typique). Une alimentation ordinaire n'a aucun capteur lisible par un logiciel.
- Roue dentée : puissance de l'alimentation (donne le taux de charge et une alerte au-delà de 90 %), certification,
  prix du kWh. L'écran et les enceintes ne sont pas compris ; les pics de quelques millisecondes ne sont pas visibles.
- Aucune mesure quand le Tableau de bord n'est pas affiché. Sans compteur du processeur, le total est donné « ≥ ».

### Version 1.46 — onglet Dyson (nettoyage du stockage)
- **Nettoyage rapide** : fichiers temporaires de plus de 2 jours, cache des navigateurs et des applications, rapports
  d'erreur et vidages de plantage, miniatures, téléchargements de Windows Update, Corbeille (non cochée).
- **Nettoyage profond** : en plus, installateurs de pilotes AMD / NVIDIA, anciennes versions d'AstraHub (les deux plus
  récentes sont gardées), journaux de Windows ; et, non cochés, caches de shaders, caches de développement, anciens
  composants de Windows (DISM).
- **Fichiers non utilisés depuis longtemps** (3, 6, 12 ou 24 mois ; Téléchargements, Bureau, Vidéos) : listés, rien de
  coché d'avance, envoyés dans la **Corbeille**. D'après les dates d'ouverture, de modification et de création, et les
  documents récents de Windows. Jamais proposés : jeux, ROM, sauvegardes, clés, dossiers de programmes et de projets,
  OneDrive, Documents, Images.
- Analyse d'abord, confirmation ensuite, puis bilan de ce qui a vraiment été libéré. Les liens et jonctions ne sont jamais
  suivis ; les fichiers ouverts, le cache d'un programme ouvert et les dossiers temporaires en cours d'usage sont laissés.
  Jamais touchés : Prefetch, dossiers d'installation de Windows, mots de passe, cookies, historiques.

### Version 1.45 — profils d'image en HDR
- Les profils de l'onglet Dolby Vision agissent en **HDR**. Windows n'y applique plus la table gamma, ni le pilote AMD sa
  saturation : AstraHub pose à la place un profil de couleur matériel (ICC « MHC2 », la voie officielle de Windows),
  appliqué par la carte graphique à toute l'image, jeux plein écran compris. Tous les curseurs sont pris en charge, sur
  carte AMD comme NVIDIA ou Intel si le pilote le permet. Windows 11 et droits administrateur requis.
- L'étalonnage HDR déjà en place (Windows HDR Calibration) est conservé dessous et redevient le profil par défaut au
  retour sur « Défaut ». Effet complet jusqu'au blanc SDR de Windows, effacé progressivement dans les hautes lumières ;
  le détail des noirs profonds est préservé.
- HDR basculé (Win + Alt + B, jeu, Paramètres) : le profil est réappliqué avec le bon moyen en quelques secondes, et le
  choix de l'utilisateur n'est plus annulé. Le profil FPS ne coupe plus le HDR.
- **Indicateur HDR** en direct à droite du titre (écran et luminance maximale), animé seulement AstraHub au premier plan.
- Correction : une copie enregistrée de l'ancien profil FPS (6800 K, saturation 125 %) masquait la correction du bleu de
  la version 1.22 ; elle est retirée au démarrage. Les vrais profils personnalisés ne sont pas touchés.

### Version 1.44 — bords des pochettes lissés
- Pochettes 3D plates (Tableau de bord, Bibliothèque) : bordure transparente de 1,5 px autour de l'image, pour un contour
  lissé quand la carte s'incline. Le bord en escalier se voyait surtout sur les pochettes au bord vif (Borderlands 4).

### Version 1.43 — lancement rapide du Tableau de bord corrigé
- Tableau de bord → « Lancement rapide » : le voile sombre plat posé par-dessus la pochette 3D est retiré. Inclinée et
  avancée au survol, la pochette débordait du voile (contour coloré autour de la carte). Seul le bouton Jouer apparaît.

### Version 1.42 — lancement rapide sans voile sombre
- Bibliothèque (lancement rapide) : plus de voile sombre sur la pochette au survol, comme pour les boîtes des émulateurs.
  Les petits boutons (réglages, mods, dossier, masquer) sont posés sur une pastille sombre pour rester lisibles.

### Version 1.41 — suivi des parties plus léger, erreurs consignées
- Suivi d'un jeu lancé depuis AstraHub (toutes les 1,5 s pendant la partie) : chaque processus n'est plus ouvert qu'une
  fois pour savoir s'il appartient au jeu, au lieu de tous à chaque passage.
- Erreurs survenues hors de l'interface (tâches en arrière-plan, erreurs fatales) consignées dans le journal, et dans le
  journal de secours avant une fermeture inattendue, pour pouvoir être corrigées.

### Version 1.40 — profil d'image toujours maintenu
- Correction : le maintien du profil d'image (rétabli quand Windows réinitialise l'image : mise en veille de l'écran,
  changement d'affichage, certains jeux) s'arrêtait définitivement après 5 rétablissements dans la session. Le garde-fou
  contre un programme qui réécrit l'image en boucle est maintenant remis à zéro toutes les 2 minutes, comme dans le
  gardien d'image utilisé AstraHub fermé.

### Version 1.39 — AstraHub plus léger pendant les parties
- Mesures du système (processeur, RAM, compteurs GPU) chaque seconde seulement fenêtre au premier plan, toutes les
  5 secondes fenêtre ouverte derrière un jeu, arrêtées fenêtre réduite ou dans la zone de notification. Disques mesurés
  seulement sur le Tableau de bord, santé SMART relue toutes les 30 s (au lieu de 5 s, en continu).
- Balancement de la vitrine 3D suspendu quand AstraHub n'est pas au premier plan (il tournait à chaque image de l'écran,
  même derrière un jeu).
- Booster en jeu : les processus déjà écartés ne sont plus rouverts toutes les 3 secondes.
- Journal : au-delà de 1 Mo, l'ancien est gardé (astrahub.old.log) au lieu d'être effacé. Anti-pub : analyse des listes
  plus rapide (comparaisons ordinales, sans allocation par ligne).

### Version 1.38 — mode hardcore de Latency mieux visible
- Onglet Latency : le réglage « Processeur jamais en veille en jeu » a sa propre carte **« ⚠ Mode hardcore »**, sous les
  réglages du pilote AMD (il était rangé parmi les réglages de Windows).

### Version 1.37 — Super Boost et Latency dans n'importe quel ordre
- « Souris, clavier et manettes jamais en veille » (Latency) s'applique aussi au plan d'alimentation que le Super Boost
  remettra à sa désactivation : activer Latency pendant que le Super Boost est actif ne laisse plus la veille USB revenir
  ensuite. Chaque plan modifié garde sa valeur d'origine, remise à la désactivation de Latency.

### Version 1.36 — mode hardcore de Latency (processeur jamais en veille)
- Latency → « ⚠ Mode hardcore : processeur jamais en veille en jeu » (désactivé par défaut, avertissement à confirmer) :
  pendant la partie seulement, le repos des cœurs (états « C ») est interdit dans le plan d'alimentation actif. Aucun délai
  de réveil : latence système la plus basse et la plus stable (gain de l'ordre de la fraction de milliseconde).
- Contrepartie : consommation et chaleur nettement plus élevées tant que la partie dure ; à éviter sur un portable ou avec
  un refroidissement juste.
- La valeur d'origine est écrite sur disque avant le changement et remise à la fin de chaque partie, à l'arrêt de Latency,
  à la fermeture d'AstraHub, et au démarrage suivant si AstraHub s'est arrêté brutalement.

### Version 1.35 — Latency « en jeu », moins d'input lag
Le mode Latency suit lui aussi la partie en cours (même surveillance que le Super Boost, partagée entre les deux modes) :
- **Jeu prioritaire pendant la partie** : priorité haute, jamais bridé, applications de fond en retrait ; le traitement des
  entrées et de l'image n'attend plus derrière elles. Rendu à la fin de la partie.
- **Minuteur de Windows à 0,5 ms en jeu** (au lieu de 15,6 ms) : limiteurs d'images et cadence plus précis, moins de délai
  entre l'entrée et l'image ; rendu à la fin de la partie. Windows 11 : l'autorisation des demandes globales
  (GlobalTimerResolutionRequests) est posée une fois, effective après un redémarrage, et retirée à la désactivation.
- **Souris, clavier et manettes jamais en veille** : veille sélective USB désactivée dans le plan actif (valeur d'origine
  remise à la désactivation) et dans le plan « AstraHub Super Boost ».
- **Réseau sans attente** : algorithme de Nagle désactivé (TcpAckFrequency, TCPNoDelay) sur les cartes connectées. Utile aux
  jeux en ligne en TCP, sans effet sur ceux en UDP ; complet après redémarrage.
- Mode Latency déjà actif : désactivez-le puis réactivez-le pour appliquer les nouveaux réglages (la partie « en jeu »
  démarre seule).

### Version 1.34 — mode hardcore (intégrité de la mémoire)
- Super Boost → carte « ⚠ Mode hardcore » : coupe l'**intégrité de la mémoire** de Windows (isolation du noyau, HVCI),
  le réglage logiciel qui rend le plus de FPS dans les jeux limités par le processeur (souvent quelques %, parfois jusqu'à
  environ 10 %). Désactivé par défaut, avec avertissement à confirmer.
- Contrepartie : Windows protège moins le noyau contre les logiciels malveillants et les pilotes vulnérables ; la Sécurité
  Windows le signale ; certains anti-triches peuvent exiger cette protection.
- Redémarrage nécessaire dans les deux sens (bouton « Redémarrer maintenant », dans 10 secondes). La valeur d'origine est
  sauvegardée avant tout changement et remise à l'identique à la désactivation. L'état affiché est l'état réel du noyau.
  Impossible (et signalé) si l'intégrité de la mémoire est verrouillée par une stratégie ou par l'UEFI du PC.

### Version 1.33 — Super Boost « en jeu »
Le Super Boost n'agit plus seulement à l'activation : il suit la partie en cours. Dès qu'un jeu est au premier plan (lancé
par AstraHub, jeu de la bibliothèque, ou application en plein écran qui n'est ni un navigateur ni un lecteur vidéo) :
- **Jeu prioritaire** : priorité haute (jamais « temps réel ») et aucune économie d'énergie pour ses threads, même en
  Alt+Tab.
- **Applications de fond en retrait** : les applications de la session en priorité normale (navigateur, launchers,
  utilitaires…) passent en priorité basse et en mode efficacité (EcoQoS). Elles cèdent le processeur au jeu au lieu de le
  lui prendre au mauvais moment, ce qui améliore surtout les 1 % low. Jamais touchés : processus système et de Windows,
  audio, saisie, voix (Discord, TeamSpeak…), streaming (OBS), anti-triche, pilotes graphiques, Steam (Steam Input).
- **Mémoire en attente vidée en jeu** : si la mémoire réellement libre passe sous 1 Go (ou 5 % de la RAM) avec plus de
  1 Go de cache « en attente », ce cache est vidé d'un coup (au plus toutes les 30 s) au lieu d'être recyclé page par page
  pendant la partie (administrateur requis).
- Tout est rendu à la fin de la partie, à l'arrêt du Super Boost et à la fermeture d'AstraHub.

Plan d'alimentation « **AstraHub Super Boost** » (copie temporaire de « Performances élevées », supprimée à la fin ; le
plan d'origine n'est jamais modifié) : état minimal du processeur 100 %, aucun cœur parqué, boost agressif, préférence
performances (EPP 0), lien PCI Express de la carte graphique sans économie d'énergie. Exception : processeurs AMD X3D à
deux puces (7900X3D, 7950X3D, 9900X3D, 9950X3D), dont le pilote place lui-même les jeux sur la puce à cache 3D avec le
plan d'origine : celui-ci est conservé.

Le gain dépend du PC et du jeu : il est net quand des applications tournent en fond ou que la mémoire est juste, faible
sur un PC déjà propre où le jeu est limité par la carte graphique.

### Version 1.32 — rappel « AstraHub reste ouvert » désactivable
- Cliquer sur la notification « AstraHub reste ouvert » la désactive pour toujours (les notifications de la zone de
  notification de Windows ne peuvent pas contenir de case à cocher).
- Paramètres → Fermeture de la fenêtre : interrupteur « Afficher le rappel « AstraHub reste ouvert » » pour le couper ou
  le remettre.

### Version 1.31 — vue détaillée réservée aux boîtes 3D, installation PS2 guidée
- « Voir la boîte en grand » (menu du clic droit et bouton de la vitrine) n'apparaît que pour un jeu dont la boîte 3D est
  installée.
- PS2 : « Installer la boîte complète en 3D… » explique d'abord ce qu'il faut (scan complet : dos + tranche + face) et
  propose **Chercher le scan** (The Cover Project ouvert dans le navigateur sur ce jeu ; ce site refuse les programmes,
  AstraHub ne peut donc pas le télécharger lui-même) ou **J'ai le scan…** (choix du fichier téléchargé).

### Version 1.30 — boîte 3D pour les jeux PS2
- Boîtier PS2 réel : format DVD de 135 × 190 × 14 mm, **plastique bleu**, jaquette de 129,5 × 183 mm par face sous la
  pochette transparente, coins et arêtes arrondis.
- Il n'existe pas de base publique de scans complets PS2 (GameTDB ne couvre pas la PS2, la base de PCSX2 n'a que les
  faces) : clic droit → **« Installer la boîte complète en 3D… »** demande un scan complet (dos + tranche + face côte à
  côte, environ 1,49 fois plus large que haut). Il est découpé et mesuré comme les scans GameTDB ; une image qui n'a pas
  ces proportions est refusée, sans rien changer. « Choisir une jaquette… » accepte aussi un scan complet PS2.

### Version 1.29 — jeux ajoutés depuis l'émulateur, ISO bien rangées
- Un dossier de jeux ajouté dans l'émulateur lui-même (liste de jeux de PCSX2, dossiers d'Eden, de Dolphin…) est pris en
  compte dès l'ouverture de l'onglet Émulateurs et à la fin de chaque partie, sans attendre la recherche complète
  (toutes les 15 minutes).
- Une image **.iso** est rangée d'après son contenu, pas seulement son extension : ISO PS3 (PS3_GAME), PSP (PSP_GAME) ou
  PS2 (SYSTEM.CNF). Une ISO PS3 n'apparaît plus comme jeu PS2 parce que PCSX2 lit aussi les .iso (et AstraHub ne tente
  plus de la lancer avec PCSX2) ; un dossier n'est proposé à un émulateur que s'il contient des jeux de sa console.

### Version 1.28 — jonction face / tranche sans couture
- Sur l'arête arrondie côté tranche, la jaquette passe maintenant d'un seul tenant, comme le papier plié sous le plastique
  clair : la face continue jusqu'à mi-arrondi (le pli), puis la tranche, puis le dos à l'arrière. Avant, la face s'arrêtait
  avant l'arrondi et le bord de la tranche y était étiré (cassure nette, traînées blanches).
- Textures de la face et du dos en coordonnées absolues : aucune image n'est plus écrasée sur une petite surface.
- Arrondis des arêtes plus fins (bandes de 22,5° au lieu de 30°).

### Version 1.27 — survol des boîtes faites d'un scan choisi
- Une boîte 3D créée avec « Choisir une jaquette… » (scan complet) gardait le survol des jaquettes simples (voile sombre
  sur le bas de la boîte, inclinaison plus vive) : elle prend maintenant le même survol doux que les autres boîtes 3D.

### Version 1.26 — grande vue fidèle à la jaquette choisie
- « Voir la boîte en grand » n'affiche plus la carte générique « Nintendo eShop » de GameTDB à la place de la face (cas
  des Super Mario Galaxy) : la face HD est écartée si c'est cette carte, et une jaquette choisie à la main n'est jamais
  remplacée par la version HD de GameTDB.
- « Retirer la boîte complète en 3D » sur une boîte faite d'un scan choisi à la main retire aussi la face découpée :
  la jaquette officielle d'origine revient.

### Version 1.25 — boîte 3D depuis un scan complet choisi à la main
- « Choisir une jaquette… » reconnaît un **scan complet** (dos + tranche + face) aux proportions du boîtier de la console
  (PS3, Switch, Wii, Wii U, DS, 3DS) : il est découpé comme un scan GameTDB. La face devient la jaquette, la tranche et
  le dos font la boîte 3D. Une image simple (face seule) reste une jaquette simple, comme avant.
- Une jaquette déjà choisie qui est un scan complet est convertie en boîte 3D au démarrage, sans la rechoisir.

### Version 1.24 — bibliothèque d'émulation toujours à jour
- Correction : quand la gestion automatique ajoutait un dossier, un jeu ou un émulateur pendant qu'un autre onglet était
  affiché, l'onglet Émulateurs ne le voyait pas en revenant (il gardait l'ancienne bibliothèque jusqu'au redémarrage).
  Il rattrape maintenant tout changement manqué dès qu'on y revient.

### Version 1.23 — jeux déplacés retrouvés
- La recherche des dossiers de jeux descend jusqu'à 3 niveaux (au lieu d'un seul) sous les disques, les dossiers de jeux,
  Documents, Bureau, **Téléchargements** et le dossier qui contient l'émulateur : un jeu rangé par exemple dans
  `C:\Emulateurs\Rom Emulateur\Switch rom` est retrouvé. Dossiers système, AppData et raccourcis de dossiers ignorés.
- Seuls les dossiers dont le nom contient « ROM » ou « ISO » et qui contiennent des jeux de l'émulateur sont ajoutés ; un
  sous-dossier d'un dossier déjà suivi n'est pas ajouté en double. Mises à jour et DLC restent exclus de la bibliothèque.
- Le bouton **Actualiser** de l'onglet Émulateurs lance aussi cette recherche tout de suite (la gestion automatique la fait
  au démarrage puis toutes les 15 minutes). Un jeu rangé dans un dossier au nom quelconque s'ajoute toujours avec
  « Ajouter un dossier ».

### Version 1.22 — profil d'image FPS corrigé (CS2)
- Le profil **FPS** (onglet Dolby Vision) ne bleuit plus l'écran : blanc neutre 6500 K au lieu de 6800 K (qui baissait
  le rouge et le vert de 4 à 5 %), saturation ramenée de 125 % à 115 % (elle accentuait la dominante bleue).
- Réglé pour les FPS rapides et précis comme CS2 : zones sombres éclaircies (28) sans délaver le noir, gamma 96,
  contraste 106 % pour détacher les silhouettes, luminosité du moniteur au maximum, HDR de Windows coupé (CS2 est en SDR).
  Revenir au profil Défaut rend l'image et l'état HDR d'origine.

### Version 1.21 — titres aérés, installeur public
- Les titres de chaque onglet sont décalés de 18 px vers le bas : ils ne collent plus aux indicateurs du haut de la fenêtre.
- Installeur `AstraHub-Setup.exe` autonome (runtime .NET inclus, rien d'autre à installer), pour partager l'app.

### Version 1.20 — fente sur toute l'épaisseur, plus longue
- La fente pour le pouce est creusée des deux côtés de la bordure d'ouverture (coque avant et coque arrière, à travers
  la jointure), entre les deux arrondis d'arêtes qui restent entiers.
- Fente 2,4× plus longue : 86,4 mm sur PS3, 69,1 mm sur Switch ; bouts adoucis sur une longueur fixe.

### Version 1.19 — fente creusée dans la bordure d'ouverture
- La fente pour le pouce ne mord plus sur la face ni sur le dos : elle est creusée dans la bordure d'ouverture, sous
  l'arrondi de l'arête avant (coque avant), qui reste entier. Bord supérieur légèrement chanfreiné, comme un plastique moulé.
- Fente 1,2× plus longue : 36 mm sur PS3, 28,8 mm sur Switch.
- Plastique transparent dessiné dans un ordre constant : plus de petits tirets parasites dans la fente.

### Version 1.18 — coins arrondis, fente rectangulaire, transparence corrigée
- **Coins et arêtes arrondis** sur tous les boîtiers 3D (PS3, Switch, Wii, Wii U, DS, 3DS) : rayon des coins de 5 mm
  (4,5 mm DS/3DS) et arêtes plus douces, comme les vrais boîtiers.
- **Fente pour le pouce rectangulaire** sur le côté d'ouverture (PS3 : 30 × 2,4 mm ; Switch : 24 × 2,2 mm), sur la coque
  avant seulement, avec des bouts juste adoucis (elle était ovale).
- **Transparence aux coins corrigée** : la face et le dos ont maintenant la forme exacte du boîtier (coins arrondis, fente)
  au lieu d'un rectangle découpé ; le plastique ne se chevauche plus mal derrière les coins.

### Version 1.17 — vue libre de la boîte, survol plus doux
- **« Voir la boîte en grand »** : glisser fait tourner la boîte dans tous les sens (360° autour de l'axe vertical, jusqu'à
  ±90° vers l'avant ou l'arrière pour voir le dessus et le dessous) ; la molette zoome jusqu'à 4×, vers le point visé ;
  le clic droit glissé déplace la vue ; un double-clic revient à la vue de départ.
- **Survol des boîtes 3D** : mouvement plus lent et plus doux (suivi amorti deux fois et demie plus lent), inclinaison
  ramenée à 18° (au lieu de 32°), avancée réduite pour ne plus déborder sur les jeux voisins, et plus de voile sombre sur
  la boîte (le bouton « Jouer » reste). La vitrine se balance plus doucement. Les jaquettes simples ne changent pas.

### Version 1.16 — côtés transparents des boîtiers Switch
- Le côté d'ouverture, le dessus et le dessous du boîtier Switch étaient rouges : ils sont maintenant en plastique
  transparent, comme le liseré. Seule la tranche (celle du scan officiel) est en couleur.

### Version 1.15 — liseré transparent des boîtiers Switch
- Boîtier Switch : la jaquette est sous un plastique transparent qui la dépasse d'environ 2,5 mm tout autour (d'après
  une photo de boîtier réel).

### Version 1.14 — boîte complète en 3D, au choix, pour chaque jeu
- **Clic droit → « Installer la boîte complète en 3D »** (et « Retirer la boîte complète en 3D ») pour les jeux PS3,
  Switch, Wii, Wii U, DS et 3DS. AstraHub télécharge le **scan officiel complet** de la jaquette (GameTDB « coverfull » :
  dos + tranche + face ; version française d'abord, puis anglaise, puis les autres). Sans scan, rien n'est inventé : un
  message le dit et la jaquette reste simple. Plus aucun scan n'est téléchargé sans qu'on le demande.
- **Fidèle à l'original** : la tranche est **repérée dans le scan** (ses deux bords nets, au centre), puis mesurée ;
  l'épaisseur du boîtier et les proportions de la jaquette viennent de cette mesure, propre à chaque jeu. Seul le plastique
  autour (liserés, coins, arêtes, encoche, couleur) vient des dimensions du boîtier de chaque console : PS3 transparent
  avec encoche ; Switch rouge, 105 × 170 × 11 mm, sans encoche ; Wii blanc et Wii U bleu (format DVD, 135 × 190 × 14 mm) ;
  DS / 3DS transparents. Contrôle : sur Zelda Tears of the Kingdom (Switch), tranche mesurée à 10,2 % de la largeur de
  face pour 10,6 % attendus, face à 0,619 de large pour 1 de haut (0,620 attendu).
- God of War Collection garde sa boîte (déjà installée). Correction : un boîtier sans encoche faisait disparaître la face.

### Version 1.13 — jaquettes en français d'abord
- **Version française d'abord** : pour chaque jaquette (GameTDB, haute définition, scans complets, RetroArch), l'ordre
  est désormais français, puis anglais, puis les autres régions, quelle que soit la région du jeu. Les jaquettes déjà
  téléchargées sont revérifiées une fois : la version française les remplace si elle existe (les jaquettes choisies à
  la main ne sont jamais touchées).
- **Boîtier réel seulement avec l'illustration officielle** : le boîtier modélisé ne s'affiche que pour un jeu dont la
  vraie tranche a été trouvée (scan complet de la jaquette). Sans elle, la jaquette reste comme avant. Pour l'instant :
  PS3 uniquement (pas de scans complets publics pour la PS4 et la PSP ; la Switch attendra).

### Version 1.12 — boîtier PS3 réaliste, retourner la boîte
- **Forme réelle du boîtier PS3** (133 × 167 × 14 mm selon les fiches des fabricants de boîtiers) : coins arrondis
  (3,2 mm), arêtes adoucies sur toute l'épaisseur, **deux coques** qui se rejoignent au milieu du côté d'ouverture
  (jointure sombre), **encoche pour le pouce** au milieu de ce côté, sur la coque avant.
- **Plastique transparent** : la jaquette (150 mm de haut) est sous le plastique, qui la dépasse en haut, en bas et côté
  ouverture ; ces liserés sont gris translucide, avec un reflet en diagonale et une arête claire qui accroche la lumière.
  Côté tranche, la jaquette fait le tour du boîtier : pas de liseré. Les arêtes du plastique sont translucides, plus
  claires au bord.
- **Retourner la boîte** : bouton « Voir la boîte » dans la vitrine (et clic droit → « Voir la boîte en grand… ») ;
  la boîte s'affiche en grand, se fait tourner en la glissant à la souris, et « Retourner la boîte » la montre de dos.
  Jaquette, tranche et dos y sont en haute définition (environ 1 000 pixels de haut) : le texte du dos se lit.
- **Fiche du jeu** à côté (GameTDB, en français quand elle existe) : résumé, développeur, éditeur, date de sortie,
  genre, joueurs, classification, identifiant. GameTDB n'a de résumé que pour une petite partie des jeux (133 jeux PS3
  sur 10 766, aucun pour God of War Collection) : sinon, le résumé est celui du dos de la boîte. Wikipédia a été
  écarté : sa page renvoie souvent à la série plutôt qu'au jeu, et il limite les requêtes.
- Les autres consoles ne changent pas tant que le boîtier PS3 n'est pas validé.

### Version 1.11 — boîtier PS3 modélisé en 3D (essai)
- **Numéro de version** : le « V1.05 » sous le logo de la barre latérale était écrit en dur ; il suit maintenant le
  numéro de version de l'application à chaque mise à jour.
- **Boîtier PS3 réel** (essai sur la PS3 avant les autres consoles) : chaque jeu PS3 est un boîtier aux dimensions
  réelles (type Blu-ray, plastique transparent, environ 135 × 170 mm, tranche de 14 mm) :
  - face : la jaquette officielle, comme avant ;
  - **tranche (côté gauche) : la vraie tranche du jeu**, découpée dans le scan officiel complet de la jaquette
    (GameTDB « coverfull » : dos + tranche + face), d'après les dimensions réelles de la jaquette PS3 (273 mm de large
    déplié, tranche de 14 mm) ; toutes les régions sont essayées, la tranche étant la même d'un pays à l'autre ;
  - **dos : le vrai dos** de la jaquette (dans la langue du scan trouvé : allemand pour God of War Collection) ;
  - dessus, dessous et côté d'ouverture : le plastique clair du boîtier, seule partie que la jaquette ne couvre pas ;
  - éclairage de face : la face garde exactement ses couleurs, les côtés sont légèrement plus sombres, comme un vrai
    boîtier.
- L'animation est la même ; l'inclinaison au survol monte à 32° pour les boîtiers modélisés (contre 13°), car une tranche
  de 14 mm vue sous un petit angle ne fait que quelques pixels. La vitrine se balance jusqu'à environ 21°.
- Les étagères laissent de la place à gauche : la tranche d'un boîtier incliné n'est plus coupée par le bord.
- Sans scan complet trouvé (ou un scan aux proportions inattendues, refusé plutôt que mal découpé), le boîtier garde
  ses tranches de couleur, comme avant ; nouvelle recherche après 30 jours.
- Les autres consoles ne changent pas tant que le rendu PS3 n'est pas validé.

### Version 1.10 — boîtes officielles et réglages pour 7 consoles de plus
**Base de jaquettes : toujours la boîte officielle**, d'abord par l'identifiant exact du jeu, sinon par son titre :

| Console | Émulateur pris en charge | Jaquette officielle | Identifiant lu dans le jeu |
|---|---|---|---|
| PS Vita | Vita3K | base HexFlow (boîtes par identifiant), puis RetroArch | dossier ux0\app\PCSF00012… |
| PSP | PPSSPP | base HexFlow, puis RetroArch (1 774 boîtes) | PARAM.SFO de l'ISO, ou nom du fichier |
| PS2 | PCSX2 | base utilisée par PCSX2 lui-même (xlenore, par numéro de série), puis RetroArch (8 502) | SYSTEM.CNF de l'ISO, ou nom du fichier |
| Wii U | Cemu | GameTDB, puis RetroArch | meta\meta.xml (jeu décompressé) |
| 3DS | Azahar, Lime3DS, Citra | GameTDB | en-tête de la cartouche .3ds / .cci |
| DS | melonDS, DeSmuME | GameTDB | en-tête de la cartouche .nds |
| PS5 | — | aucune source publique | — |

- Le **boîtier composé** avec les illustrations du jeu (PS Vita, PS4) n'est plus qu'un dernier recours : quand la boîte
  officielle existe, elle le remplace, y compris pour les boîtiers déjà composés (ils sont recherchés de nouveau).
- **Préférence européenne corrigée** pour les jaquettes RetroArch : les codes de région tirés des noms de fichiers
  n'étaient pas reconnus, et la version américaine pouvait passer avant la PAL.
- **PS5** : la console est reconnue (étagère, couleurs), mais aucun émulateur ne fait tourner les jeux PS5 du commerce
  aujourd'hui, et il n'existe pas de base publique de boîtes PS5. Aucune image n'est inventée : « Choisir une jaquette… »
  reste possible. AstraHub sera prêt quand un émulateur sortira.
- Pas de PS4 dans les bases par identifiant (aucune source publique) : RetroArch quand la boîte existe, sinon le
  boîtier composé avec les illustrations du jeu.

**Réglages optimisés** (même interrupteur ; valeurs vérifiées dans le code source de chaque émulateur) :
- **3DS — Azahar / Lime3DS / Citra** : réglages propres au jeu (`config\custom\<identifiant 16 chiffres>.ini`) : Vulkan,
  résolution ×N selon l'écran et la carte (×3 ici), cache des shaders, shaders et affichage asynchrones.
- **Wii U — Cemu** : profil du jeu (`gameProfiles\<identifiant>.ini`, dossier « portable » ou %APPDATA%\Cemu) : Vulkan,
  processeur multicœur recompilé. Si Cemu fournit déjà un profil pour ce jeu (corrections de la communauté), il sert de
  base et ses corrections sont gardées. La définition, dans Cemu, se règle par les « graphic packs » : non modifiée.
- **PS2 — PCSX2** : PCSX2 n'a de réglages par jeu qu'avec la somme de contrôle de son exécutable ; ce sont donc ses
  réglages **généraux** (`PCSX2.ini`, Documents\PCSX2\inis ou mode portable) : Vulkan, résolution ×N (×4 ici),
  textures préchargées, filtrage anisotrope ×16, VU1 sur un cœur séparé (MTVU).
- **PSP — PPSSPP** : réglages généraux (`memstick\PSP\SYSTEM\ppsspp.ini`) : résolution ×N (×6 ici), anisotrope ×16.
- **PS Vita — Vita3K** : réglages généraux (`config.yml`) : Vulkan, résolution ×N, cache des shaders, pipelines en
  arrière-plan.
- Pour les réglages généraux, AstraHub ne remplace que des clés que l'émulateur a lui-même écrites (rien n'est ajouté) ;
  comme pour les autres, chaque valeur d'origine est notée et remise quand on désactive l'option.
- **DS — melonDS** : pas de réglages optimisés. Les valeurs de son rendu 3D et l'emplacement de son fichier n'ont pas
  pu être confirmés dans son code source, et un fichier TOML mal écrit lui ferait perdre ses réglages.
- Dossiers de jeux importés aussi depuis les réglages de Cemu (`GamePaths`) et d'Azahar (`gamedirs`).
- Testé : identifiants lus dans des images ISO, cartouches et meta.xml fabriqués pour le test ; vraies boîtes
  téléchargées (LittleBigPlanet et Uncharted PS Vita, Daxter PSP, Black et Transformers PS2, New Super Mario Bros. DS,
  New Super Mario Bros. 2 3DS, New Super Mario Bros. U Wii U) ; réglages appliqués puis retirés sur de fausses
  configurations Azahar, Cemu, PCSX2, PPSSPP et Vita3K (retour à l'identique). Aucun de ces émulateurs n'est installé
  sur ce PC : le comportement réel en jeu n'a pas été essayé.

### Version 1.09 — correction de l'ombre au survol des jaquettes
- Au survol, un dégradé sombre en bas de la jaquette fait ressortir le bouton « Jouer ». C'était un calque plat posé
  par-dessus : quand la jaquette s'inclinait en 3D, elle ne remplissait plus ce rectangle et le dégradé débordait
  autour du boîtier (zone sombre dans un coin, bande sur un bord). Le dégradé est maintenant dessiné sur la face 3D
  elle-même : il s'incline avec elle et reste à l'intérieur du boîtier. Corrigé dans la bibliothèque des émulateurs et
  dans la bibliothèque de jeux (pochettes en 3D).

### Version 1.08 — émulateurs : gestion automatique
Nouvel interrupteur « Gestion automatique des nouveaux jeux et émulateurs » (activé par défaut, encadré
« Performances »). AstraHub s'en occupe en arrière-plan, même fenêtre réduite dans la zone de notification :
- **Nouvel émulateur installé** : recherche complète au démarrage puis toutes les 15 minutes. Un émulateur reconnu
  (une trentaine, dont shadPS4 pour la PS4 et Vita3K pour la PS Vita) est ajouté avec ses arguments de lancement,
  son icône, ses réglages optimisés (s'ils existent pour lui) et **ses dossiers de jeux**, lus dans ses propres
  réglages (lecture seule) : dossiers de jeux d'Eden et de ses variantes (`qt-config.ini`), `games.yml` de RPCS3,
  `ISOPath` de Dolphin, `Paths` de PCSX2, `installDirs` de shadPS4, jeux installés de Vita3K (`ux0\app`). Les dossiers
  « ROM » / « ISO » qui contiennent ses jeux sont aussi ajoutés. Une notification l'annonce.
- **Nouveau jeu** : les dossiers de jeux sont surveillés en continu ; 8 secondes après une copie, le jeu est repéré,
  sa jaquette officielle est cherchée et gardée tout de suite (la page est prête avant même d'ouvrir l'onglet), ses
  réglages optimisés sont écrits si l'option est active, et une notification l'annonce (« Nouveau jeu dans la
  bibliothèque… jaquette prête »). L'onglet ouvert se met à jour de lui-même, avec l'animation d'arrivée.
- **PS4 (shadPS4) et PS Vita (Vita3K)** : les jeux installés sont listés (dossier avec `sce_sys\param.sfo` ; titre et
  identifiant lus dans le jeu ; mises à jour et contenus additionnels écartés). shadPS4 est lancé avec le `eboot.bin`
  du jeu, Vita3K avec `-r <identifiant>` (option vérifiée dans le code source de Vita3K). Il n'existe presque pas de
  jaquettes publiques pour ces consoles (20 jaquettes PS4 chez RetroArch, aucune chez GameTDB) : AstraHub prend la
  vraie boîte quand elle existe, sinon il compose un boîtier avec les **illustrations officielles fournies par le jeu
  lui-même** (`sce_sys\icon0.png` et `pic1.png`) sous le bandeau de la console. Sur ce PC, le jeu Vita installé
  « Uncharted: Golden Abyss » (données Vita3K trouvées dans AppData) a ainsi son boîtier.
- **Ce qu'AstraHub ne fait pas** : il ne télécharge ni micrologiciel, ni BIOS, ni clés (`prod.keys`, firmware PS4 /
  PS3 / Vita…). Ces fichiers appartiennent aux fabricants des consoles et ne peuvent pas être distribués ; il faut les
  extraire de sa propre console, comme l'expliquent les guides de chaque émulateur. AstraHub n'installe pas non plus
  les émulateurs eux-mêmes : il repère ceux que vous installez.
- Testé : faux émulateurs shadPS4 et Vita3K (dossiers lus dans leur configuration, lanceur Qt de shadPS4 écarté),
  jeu PS4 et jeu Vita factices avec leur param.sfo, mise à jour écartée, premier passage silencieux, puis un jeu copié
  pendant la surveillance : repéré en 8 secondes, annoncé, jaquette prête. Vos vrais réglages n'ont pas été modifiés.
- **Correction (réglages optimisés)** : la copie de sûreté `.astrahub-origine` pouvait être refaite au lancement
  suivant d'un jeu dont AstraHub avait lui-même créé le fichier de réglages ; elle contenait alors les réglages
  optimisés et non l'original. Elle n'est plus faite qu'une fois, avant toute modification, et seulement pour un
  fichier écrit par l'émulateur. Le retour aux réglages d'origine n'était pas touché (il repose sur les valeurs
  notées clé par clé, pas sur cette copie).

### Version 1.07 — émulateurs : meilleur émulateur et réglages optimisés
Deux interrupteurs dans l'encadré « Performances » de la bibliothèque des émulateurs.
- **Meilleur émulateur automatiquement** (activé par défaut) : quand un jeu est disponible dans plusieurs
  émulateurs (Eden, Lichii, Eglantine ; RPCS3 et son ancienne copie), il se lance avec celui qui a le mieux
  fonctionné **pour ce jeu sur ce PC** : chaque partie est mesurée (au moins 5 minutes = réussie ; émulateur fermé en
  moins d'une minute ou jamais apparu = lancement raté). Sans historique, AstraHub prend la **version la plus récente**
  (date de compilation lue dans l'exécutable). La raison du choix est affichée sous « Jouer » et dans le clic droit,
  qui permet toujours de jouer avec un autre émulateur. Il n'existe pas de base publique de compatibilité pour ces
  variantes d'Eden : le choix repose sur vos propres parties, pas sur une liste toute faite.
- **Réglages optimisés pour ce PC** (désactivé par défaut) : AstraHub lit la carte graphique (mémoire vidéo), le
  processeur (cœurs physiques) et la définition de l'écran, et en déduit les réglages, écrits dans les réglages
  **propres à chaque jeu** de l'émulateur (les réglages généraux de l'émulateur ne changent pas) :
  - Eden et ses variantes (`%APPDATA%\eden\config\custom\<identifiant>.ini`) : rendu Vulkan ; résolution adaptée à
    l'écran sans dépasser la carte (×1 graphique intégré ou petite carte, ×2 milieu de gamme au plus, ×3 haut de
    gamme au plus ; ici ×2 pour un écran 1440p) ; shaders compilés en arrière-plan ; caches de shaders ; précision
    GPU rapide ; vidéos et textures ASTC décodées par la carte graphique ; multicœur ; mode TV ; mémoire vidéo
    utilisée largement (8 Go et plus). Valeurs vérifiées dans le code source d'Eden (`settings_enums.h`) et au format
    des fichiers qu'Eden écrit lui-même.
  - RPCS3 (`config\custom_configs\config_<identifiant>.yml`) : PPU et SPU recompilés (LLVM), Vulkan, résolution
    100 à 300 % selon l'écran et la carte (ici 200 %), shaders asynchrones, filtrage anisotrope ×16 (milieu de gamme
    et plus), RSX multicœur (8 cœurs et plus).
  - Appliqué à toute la bibliothèque quand on l'active, puis avant chaque lancement (nouveaux jeux compris). Le jeu
    doit être identifié : identifiant Switch entre crochets dans le nom du fichier, identifiant PS3 lu dans l'ISO.
  - Chaque valeur d'origine est notée (`%LOCALAPPDATA%\AstraHub\emu_reglages.json`) : désactiver remet chaque clé
    comme avant, supprime les fichiers créés par AstraHub, et laisse les réglages que vous avez changés vous-même
    entre-temps dans l'émulateur.
  - Autres émulateurs (Dolphin, PCSX2, Cemu, Ryujinx…) : non pris en charge pour l'instant, ils se lancent avec leurs
    propres réglages.
  - Testé sur des copies de vos vrais fichiers Eden et RPCS3 (appliquer, réappliquer, retirer, réglage modifié à la
    main conservé, retour exact au fichier d'origine) ; vos originaux n'ont pas été modifiés par les tests. Le gain
    réel en jeu dépend de chaque jeu et n'a pas été mesuré ici.

### Version 1.06
- **Bouton thème** : placé à gauche des indicateurs Super Boost et Latency. Carré sombre aux mêmes couleurs que ces
  indicateurs (pas le dégradé d'accent du thème), avec le t-shirt **découpé, donc transparent**, au lieu d'être blanc.
- **Bibliothèque des émulateurs** : l'onglet Émulateurs s'ouvre sur une galerie de vos jeux avec leur **jaquette
  officielle** (la vue « Émulateurs » garde les réglages de chaque émulateur, un clic pour passer de l'une à l'autre).
  - **Rangement** : une étagère par console (Nintendo Switch, PlayStation 3…), avec sa couleur, ses jeux triés par
    titre, un filtre par console et une recherche. En haut, une vitrine met en avant le jeu de la dernière partie
    (« Reprendre »), ou celui sur lequel vous cliquez, sur un fond flou tiré de sa jaquette.
  - **Animation** : chaque jeu est un boîtier en 3D (Viewport3D) dont les tranches, aux couleurs de la console
    (rouge Switch, noir PS3…), apparaissent quand il s'incline vers la souris. Les boîtiers arrivent en cascade, un
    reflet de lumière les traverse, et celui de la vitrine se balance doucement tout seul.
  - **Un jeu = un boîtier** : le même jeu vu par plusieurs émulateurs (Eden, Lichii, Eglantine) ou en plusieurs
    fichiers (.nsp et .xci) n'apparaît qu'une fois ; les mises à jour et contenus additionnels Switch ne sont pas
    affichés. Double-clic : jouer avec l'émulateur de la dernière partie ; clic droit : jouer avec un autre
    émulateur, ouvrir l'emplacement, choisir une jaquette, relancer la recherche.
  - **Jaquettes** : GameTDB (base utilisée par Dolphin) pour Switch, PS3, Wii, GameCube, Wii U, 3DS et DS ; serveur
    de vignettes de RetroArch (bases No-Intro / Redump) pour PS1, PS2, PSP et les consoles rétro. Le jeu est
    reconnu par son **identifiant officiel** lu dans le fichier quand c'est possible (PARAM.SFO à l'intérieur de
    l'ISO PS3, en-tête des disques Wii / GameCube, cartouches DS / 3DS), sinon par son titre, comparé à la base des
    titres de la console (téléchargée une fois par mois). Seules ces bases publiques sont téléchargées : aucun nom de
    jeu ni aucune information personnelle n'est envoyé. Le titre officiel remplace le nom du fichier.
  - Un jeu vendu seul uniquement en téléchargement n'a, chez GameTDB, qu'une carte « Nintendo eShop » générique :
    AstraHub l'écarte et prend la boîte physique qui contient le jeu (Super Mario Galaxy → boîte « Super Mario Galaxy
    + Super Mario Galaxy 2 »).
  - Sans jaquette trouvée (ou hors ligne), le jeu reçoit une jaquette provisoire dessinée aux couleurs de sa console
    (bandeau, titre), remplacée dès que la vraie arrive ; une recherche infructueuse est retentée après 7 jours.
  - Testé sur ce PC : les 6 jeux (5 Switch, God of War Collection PS3) ont leur jaquette officielle, trouvée en
    moins de 2 secondes ; PS4, PS Vita et Xbox n'ont pas de source publique de jaquettes reconnue par AstraHub et
    reçoivent la jaquette provisoire (« Choisir une jaquette… » permet d'en mettre une).
  - Les jaquettes restent dans `%LOCALAPPDATA%\AstraHub\covers\roms` ; l'option « Télécharger les pochettes » des
    Paramètres s'applique aussi à elles.

### Version 1.05
- **Logo** : le logo d'origine (carré en dégradé violet → cyan) avec l'éclair **découpé, donc transparent**, au
  lieu d'un éclair blanc. Le même dessin sert partout : icône de l'exécutable, de la fenêtre, de la zone de
  notification et logo dans l'application (auparavant, l'application affichait un autre éclair, tiré de la police
  d'icônes de Windows, et suivait la couleur du thème).
- **Logo aux couleurs du thème** : le logo de l'application, l'icône de la fenêtre (barre des tâches, Alt+Tab,
  fenêtre réduite) et celle de la zone de notification sont redessinés aux couleurs du thème choisi (même dessin,
  éclair transparent). Les raccourcis qui lancent AstraHub (Bureau, menu Démarrer, épinglés) prennent la même icône,
  enregistrée dans `%LOCALAPPDATA%\AstraHub\icones` ; avec le thème d'origine, ils reprennent l'icône de l'exécutable.
  Le fichier `AstraHub.exe` lui-même garde son icône violette (une icône d'exécutable est fixe).
- **Bouton thème** : déplacé en haut, à droite des indicateurs Super Boost et Latency, à la même hauteur. Les
  prochains raccourcis carrés s'ajouteront à côté.
- **Pochettes en 3D** (bibliothèque et lancement rapide) : chaque pochette est posée sur un plan vu en
  perspective (Viewport3D de WPF) qui s'incline vers la souris (jusqu'à 11°), se rapproche légèrement, projette une
  ombre et porte un reflet de lumière qui suit le pointeur ; elle revient à plat en douceur quand la souris s'en
  va. Au repos, le plan est exactement de face : l'image est identique à l'ancienne. Le voile sombre au survol est
  remplacé par un dégradé en bas de la carte, pour que la pochette reste visible. Les jeux sans pochette (icône
  seule) gardent l'affichage à plat.
### Version 1.0.4 (révision et corrections)
- **Profil Shopping** : il ne réglait que la luminosité matérielle du moniteur, que beaucoup d'écrans ignorent en
  HDR ; l'image restait donc identique au profil Défaut. Il règle maintenant l'image elle-même : plus lumineuse,
  tons moyens éclaircis, contraste 108 %, couleurs 106 %, blanc neutre.
- **Cartes coupées au survol** (Dolby Vision, Dolby Atmos) : agrandies au survol, elles touchaient le bord gauche
  de la zone d'affichage, et la lueur de la carte sélectionnée était tronquée. Marge ajoutée, ainsi que pour les
  vignettes du tableau de bord et de la bibliothèque.
- **Optimisation** : les pages ne s'abonnent aux mises à jour des services (mesures chaque seconde, Super Boost,
  bibliothèque…) que lorsqu'elles sont affichées. Auparavant, une page masquée continuait de les recevoir, et
  chaque changement de thème laissait les anciennes pages en mémoire, toujours abonnées.
- **Réglages conservés d'une session à l'autre** : le Super Boost reste actif après la fermeture d'AstraHub (et
  même après un redémarrage de Windows, les services qu'il arrête étant de nouveau arrêtés au démarrage), le
  profil Dolby Vision reste appliqué et revient au démarrage, le thème Dolby Atmos est réappliqué au démarrage.
  Deux options permettent de revenir à l'ancien comportement (tout restaurer en quittant AstraHub) : « Garder le
  Super Boost actif… » dans l'onglet Super Boost, « Garder le profil… » dans l'onglet Dolby Vision. Le mode
  Latency, lui, persistait déjà.
- **Enregistrement plus robuste** : si Windows refuse de remplacer un fichier de données, trois méthodes de repli
  sont tentées ; la fermeture enregistre les réglages juste après la restauration du système, chaque étape
  étant isolée. Un journal de secours (`%TEMP%\AstraHub-diagnostic.log`) note à chaque démarrage et fermeture
  si l'enregistrement a réussi et l'état des modes.
- Numérotation : « 1.0.4 » suit votre nommage.
- **Zone de notification** : la croix de la fenêtre réduit AstraHub à côté de l'horloge au lieu de le quitter
  (option dans Paramètres → « Fermeture de la fenêtre »). Clic sur l'icône : réafficher ; clic droit : menu
  avec Super Boost et Latency (coche = actif, un clic bascule), et « Quitter AstraHub ». Relancer AstraHub
  alors qu'il tourne déjà réaffiche simplement sa fenêtre, sans nouvelle invite UAC.
- **Quitter** ferme AstraHub complètement, mais Dolby Atmos et Dolby Vision restent actifs : le son n'a besoin
  d'aucun processus (égaliseur gardé par Equalizer APO, son spatial par Windows) ; l'image est maintenue par un
  **gardien d'image** (même exécutable, lancé avec `--gardien-image`, sans fenêtre, environ 50 Mo), qui repose
  le profil quand Windows le réinitialise (veille, changement de mode, certains jeux) et s'arrête dès
  qu'AstraHub est rouvert ou que le profil Défaut est choisi. Le Super Boost et Latency suivent leurs options.
- **Signatures sonores (Dolby Atmos)** : Musique, Jeux et Film reposent désormais sur des filtres paramétriques
  ciblés (cloches et plateaux, comme dans Equalizer APO), plus précis et plus marqués que les dix bandes d'avant :
  - Jeux : grave sous 120 Hz −7 dB (grondements, explosions), 300 Hz −3 dB, 2,5 kHz +6 dB (pas), 4,5 kHz +5 dB
    (tirs, rechargements), 7,5 kHz +2 dB, aigu dès 12 kHz −2 dB : pas et tirs 14 dB au-dessus des grondements ;
  - Musique : courbe en V (grave +5 dB, 50 Hz +2 dB, 250 Hz et 2,8 kHz −1,5 dB, brillance +4 dB) ;
  - Film : grave +6 dB, 300 Hz −2,5 dB, dialogues 2 kHz +4 dB, présence 5 kHz +1,5 dB, ambiances +2 dB.
  Le thème Défaut est inchangé (plat). Un curseur **Intensité** (0 à 150 %) dose la signature, les dix bandes
  servent de réglage fin par-dessus, et la **courbe de réponse** réelle est affichée. La compensation
  anti-saturation est automatique : elle laisse 3 dB de marge pour garder du volume (si vous entendez de la
  saturation, baissez le préampli). Les anciennes retouches de Musique, Jeux et Film, faites sur les anciennes
  courbes, sont remises à zéro une fois ; celles du thème Personnalisé sont conservées.
- `AstraHub.exe --quitter` demande à l'instance en cours de quitter (utilisé par `build.ps1` et `install.ps1`).
- Si l'état d'origine de l'image est perdu alors qu'un profil est encore affiché, AstraHub le reconnaît et
  reconstitue l'image neutre comme origine, au lieu d'appliquer le profil une seconde fois par-dessus. Pour Windows, 1.0.4 est numériquement inférieur à 1.0.23 ; cela
  n'empêche pas l'installation, mais un outil qui compare les versions la verrait comme plus ancienne.
### Nouveautés de la version 1.0.23
- **Barres d'état en haut de la fenêtre** : « Super Boost » et « Latency », visibles depuis tous les onglets,
  vertes avec l'heure d'activation quand le mode est actif, grises sinon ; un clic ouvre l'onglet concerné.
- **Thème sonore « Personnalisé »** : une courbe libre et le son spatial de votre choix, gardés d'une session
  à l'autre. Chaque thème a désormais son propre choix de son spatial (garder l'origine, désactivé,
  automatique, ou un format précis).
- **Configuration d'exemple d'Equalizer APO** : à l'installation, Equalizer APO active un exemple (préampli de
  -6 dB et filtres de démonstration) qui s'ajoute aux thèmes. L'onglet le signale et propose de le désactiver
  (deux lignes mises en commentaire, copie de `config.txt` gardée à côté).
- **Drivers : recherche approfondie.** La recherche ne se limite plus à Windows Update. Elle interroge aussi :
  - le **catalogue Microsoft Update**, où les fabricants publient leurs pilotes et où l'on trouve des versions
    que Windows Update ne propose pas encore à ce PC. Pour chaque composant, AstraHub cherche par identifiant
    matériel, ne garde qu'une version strictement plus récente que l'installée, visant ce Windows, et dont la
    fiche déclare exactement ce composant. À l'installation, le paquet est téléchargé depuis les serveurs de
    Microsoft, son empreinte SHA-256 comparée à celle du catalogue, puis installé par l'outil de Windows
    (`pnputil`) ; Windows garde le dernier mot.
  - le **site officiel d'AMD** pour une Radeon RX : la page du modèle est lue, et toute version d'AMD Software
    plus récente est proposée, « WHQL (recommandée) » ou « Optional » (non certifiée, signalée comme telle).
    L'installateur est téléchargé depuis `drivers.amd.com`, sa signature AMD vérifiée, puis ouvert : c'est
    lui qui installe.
  - Les pilotes trouvés ainsi demandent toujours votre confirmation, avec un avertissement dédié, et ne sont
    jamais installés par le mode automatique.
  - Limites : le catalogue n'a pas d'interface de programmation, ses pages sont lues comme le ferait un
    navigateur et la recherche peut cesser de fonctionner si Microsoft les modifie. NVIDIA et Intel ne sont
    pas interrogés (bouton vers leur page officielle). Un pilote publié seulement sur le site d'un fabricant
    de carte mère n'est pas trouvé.
### Dolby Atmos (son) — version 1.0.22
Thèmes sonores **Défaut, Musique, Jeux, Film**, égaliseur 10 bandes avec préampli, son spatial, sortie par
défaut, volume et muet. Chaque thème règle une courbe d'égalisation et un mode de son spatial ; un thème
retouché garde vos valeurs (« Réinitialiser ce thème » revient aux valeurs prévues).

| Fonction | Moyen | Condition |
|---|---|---|
| Sortie par défaut, volume, muet | Core Audio de Windows | aucune |
| Son spatial (Dolby Atmos, DTS, Windows Sonic, désactivé) | `Windows.Media.Audio` | Windows 10 2004 ; licence valide pour Dolby Atmos et DTS |
| Thèmes, amplificateur, sons faibles, limiteur (depuis la 2.40) | moteur de son d'AstraHub (`tools/son`), un effet audio de Windows | branché sur la sortie, en administrateur |
| Thèmes seulement | Equalizer APO, piloté par AstraHub | Equalizer APO installé et branché sur la sortie |

- **Dolby Atmos** est un format de son spatial fourni par l'application Dolby Access et sa licence, pas par
  AstraHub. Les thèmes Jeux et Film essaient Dolby Atmos, puis DTS, puis Windows Sonic, et gardent le premier
  que Windows accepte ; le refus (licence absente, par exemple) est affiché tel que Windows le donne.
- **Windows n'a pas d'égaliseur système**, et son volume s'arrête à 100 %. Depuis la 2.40, AstraHub ajoute son
  propre module au moteur audio de Windows, sortie par sortie, avec « Brancher AstraHub ». Il s'ajoute aux
  effets déjà en place (DTS, Dolby, Realtek…). « Débrancher », ou la désinstallation, remet les valeurs
  d'origine, notées avant tout changement. Le son est coupé une à deux secondes à chaque fois, et AstraHub
  refuse de le faire pendant une partie.
- **À savoir** : Windows n'accepte d'ordinaire dans son moteur audio que des modules signés par Microsoft. Si
  besoin, AstraHub lève cette règle pour le son (`DisableProtectedAudioDG`), l'annonce avant et la remet au
  débranchement ; de rares films protégés peuvent refuser de se lire entre-temps. Un programme qui prend la
  sortie pour lui seul (mode exclusif, ASIO) ne passe par aucun effet.
- **Equalizer APO** reste pris en charge sur les sorties où il est branché : AstraHub y écrit son propre fichier
  (`astrahub.txt`) et ajoute une seule ligne `Include:`, sans toucher au reste. Les thèmes y agissent, pas
  l'amplificateur. « Retirer d'Equalizer APO » supprime les deux.
- Le thème Défaut remet l'égaliseur à plat et le son spatial que vous aviez avant le premier changement.

### Drivers (pilotes) — version 1.0.22
- **Mises à jour** : recherche dans le catalogue de Windows Update (pilotes signés par Microsoft) pour les
  composants de ce PC, par l'agent Windows Update lui-même. Chaque mise à jour porte une étiquette :
  **Stable**, **Bêta / préversion** (marquée bêta par l'éditeur, ou annoncée beta, preview, insider, RC dans
  son titre) ou **Facultatif** (Windows ne l'installe pas de lui-même).
- **Avant toute installation** : une confirmation liste les pilotes ; pour une bêta ou un pilote facultatif,
  elle affiche un avertissement explicite et demande une seconde validation (« Installer quand même »).
- **Installation automatique** : interrupteur **désactivé par défaut**. Activé, AstraHub vérifie au démarrage
  puis toutes les six heures et n'installe seul que les pilotes stables sélectionnés d'office par Windows
  Update ; bêta et facultatifs restent soumis à votre accord.
- **Pilotes installés** : liste des pilotes des fabricants pour les composants présents (version, date).
- **Carte graphique** : AMD, NVIDIA et Intel publient leurs pilotes récents, bêta comprises, sur leur site ;
  ils n'arrivent pas, ou tard, dans Windows Update. AstraHub affiche la version installée et ouvre la page
  officielle, mais ne télécharge pas ces pilotes à votre place.
- Installer un pilote demande les droits administrateur ; un redémarrage peut être nécessaire. Retour
  arrière : Gestionnaire de périphériques → Propriétés du composant → Pilote → Restaurer le pilote.
### État du SSD — version 1.0.21
Une carte par disque fixe, dans Performances → Monitoring :

- **État** : Bon / À surveiller / Critique, d'après les alertes du disque lui-même (réserve de blocs sous le
  seuil du fabricant, fiabilité dégradée, lecture seule, température hors limites, erreurs de données, usure).
- **Durée de vie** restante (100 − usure mesurée par le disque), **température**, heures de fonctionnement,
  volume de données écrites, erreurs de données, réserve de blocs.
- **Espace** utilisé et libre de chaque volume du disque ; orange à partir de 90 %, rouge à partir de 95 %.
- **Activité** en direct : pourcentage d'occupation, débits de lecture et d'écriture.

Sources, toutes en lecture seule : journal « SMART / Health » des disques NVMe (`IOCTL_STORAGE_QUERY_PROPERTY`,
sans droits administrateur), attributs SMART pour les disques SATA (droits administrateur requis, valeur
d'usure selon le fabricant), compteurs « PhysicalDisk » de Windows pour l'activité. Santé et espace sont
relus toutes les 5 secondes, l'activité chaque seconde. La durée de vie est l'estimation du fabricant, pas
une prévision de panne.
### Émulateurs — version 1.02
Un onglet qui regroupe vos émulateurs et leurs jeux, avec un bouton « Jouer » par jeu.

- **Détection** : « Détecter » (lancé seul à la première ouverture) cherche une trentaine d'émulateurs connus
  par le nom de leur exécutable (RPCS3, Eden, yuzu, Ryujinx, Cemu, Dolphin, PCSX2, DuckStation, PPSSPP, Azahar,
  melonDS, mGBA, Project64, Snes9x, Xenia, xemu, MAME, RetroArch…) dans Program Files, AppData, le Bureau,
  Documents, Téléchargements, vos dossiers de jeux et la racine des disques. Les variantes de yuzu sous un
  autre nom sont reconnues au fichier `eden-cli.exe` / `yuzu-cmd.exe` qui les accompagne.
- **Ajout manuel** : n'importe quel `.exe` peut être ajouté ; nom, console, arguments et extensions sont
  modifiables. Retirer un émulateur de la liste ne supprime rien sur le disque.
- **Dossiers de ROM** : un ou plusieurs par émulateur. Les dossiers nommés « ROM », « Roms… », « ISO… » qui
  contiennent des jeux de l'émulateur sont proposés d'office. Les fichiers sont listés par extension
  (5 niveaux de sous-dossiers, 20 000 jeux au plus) ; les étiquettes `[…]` et `(…)` sont retirées du titre.
- **RPCS3** : en plus des `.iso`, les jeux en dossier (`PS3_GAME`) et les jeux installés dans `dev_hdd0`
  sont listés, avec leur titre lu dans `PARAM.SFO`.
- **Lancement** : arguments propres à chaque émulateur, avec `{rom}`, `{romname}`, `{romdir}`, `{emudir}`.
  L'émulateur démarre sans droits administrateur, même si AstraHub est élevé ; Super Boost au lancement en
  option. Il n'y a pas de pochettes pour les ROM (aucune source locale fiable).
- Les arguments par défaut viennent de la ligne de commande documentée de chaque émulateur. Seuls ceux de
  RPCS3 et d'Eden ont été exécutés ici ; RetroArch demande en plus d'indiquer le cœur (`-L …`).

### Thèmes — version 1.02
Le petit bouton carré « T-shirt », au-dessus des onglets, ouvre le choix du thème : Nébuleuse (d'origine),
Océan, Émeraude, Braise, Sakura, Or noir, Graphite. Le changement est immédiat et mémorisé. Les prochains
raccourcis de ce type s'ajoutent dans le même panneau (`QuickBar` dans `MainWindow.xaml`).

Un thème, ce sont quatre couleurs (fond, carte, deux accents) ; toutes les autres nuances en sont dérivées
par `ThemeService`. Tous les thèmes sont sombres. Les couleurs de signalisation (vert, orange, rouge) et
l'anneau des jauges du tableau de bord ne changent pas.
## Ce qui a été vérifié sur ce PC

Exécuté réellement, en mode non élevé :

- compilation sans erreur ni avertissement, publication de `publish\AstraHub.exe` ;
- détection : 12 jeux Steam + 8 jeux des dossiers (dont RimWorld dans « x86 game »), pochettes ;
- libérateur de RAM : 26,7 Go → 21,3 Go mesurés ;
- mods : import zip/dossier, activation, conflits, ordre, désactivation, restauration à l'identique,
  échec propre sur fichier verrouillé (dossier de jeu factice) ;
- Super Boost : activation, bascule de plan d'alimentation, registre, 60 préférences GPU, reprise après
  « plantage » simulé, retour à l'état d'origine identique valeur par valeur ;
- lanceur : priorité Haute et affinité 4 cœurs constatées par le processus lancé, boost automatique au
  lancement puis restauré à sa fermeture ;
- gardien de fenêtres : fenêtre de test interceptée et fermée ;
- réglages Windows anti pop-up : appliqués puis restaurés à l'identique ;
- fusion du bloc anti-pub testée sur le contenu de votre vrai `hosts`.

Exécuté réellement, en mode administrateur (invite UAC validée) :

- relance élevée d'AstraHub au démarrage : l'instance élevée s'ouvre et analyse la bibliothèque ;
- anti-pub : 190 domaines écrits dans le vrai `hosts`, contenu existant intact ; `doubleclick.net` et
  `pagead2.googlesyndication.com` ne sont plus résolus par Windows pendant le blocage, puis le sont de
  nouveau après désactivation ; `hosts` revenu identique à l'octet près (5 029 octets) ;
- stratégies navigateur : 8 valeurs écrites sous `HKLM\SOFTWARE\Policies`, puis retirées avec les clés
  créées (registre identique à l'état d'avant) ;
- nettoyage profond : liste de veille 7,4 Go → 832 Mo ;
- Super Boost : SysMain, WSearch et BITS arrêtés puis redémarrés, application témoin fermée puis relancée
  sans droits administrateur, registre revenu à l'état d'origine ;
- lanceur depuis AstraHub élevé : exécutable, script `.cmd` et raccourci `.lnk` démarrés **non élevés**,
  priorité et affinité appliquées ;
- vrai jeu Steam (Probably Stolen) lancé par `steam.exe -applaunch` depuis AstraHub élevé : processus du
  jeu détecté en 6 s, **non élevé**, priorité Haute appliquée, fermeture détectée. Steam doit être
  connecté : sur son écran de connexion, il garde la commande et lance le jeu après la connexion.

Version 1.01, exécuté réellement sur ce PC (RX 7900 XT, ROG XG27AQWMG en HDR, 280 Hz) :

- profils d'image : table gamma relue identique à la table calculée pour chaque profil ; saturation du
  pilote AMD relue (88, 125, 100, 106) ; nuance réglée puis remise ; retour à l'origine valeur pour valeur,
  y compris après un plantage simulé ;
- curseurs aux extrêmes : chaque curseur seul est accepté par Windows ; tout au plus sombre est refusé ;
- HDR de Windows : coupé puis réactivé ;
- mode latence : FreeSync 1 → 0, VSR 1 → 0, Anti-Lag activé sur les deux cartes, synchronisation verticale
  passée à « toujours désactivée », `VRROptimizeEnable=0` écrit ; puis retour exact à l'état d'origine ;
- fréquence d'affichage : 240 → 280 Hz par le mode latence, puis fréquence précédente rétablie ;
- dans la fenêtre : profil FPS choisi, curseurs déplacés, profil réinitialisé, interrupteur Latency cliqué
  (activation puis désactivation), image d'origine revenue à la fermeture de l'application.

Version 1.02, exécuté réellement sur ce PC :

- détection : 5 émulateurs trouvés en moins d'une seconde (RPCS3 et son ancienne copie, Eden, Lichii,
  Eglantine), dossiers de ROM proposés, 6 jeux Switch et 1 jeu PS3 listés ;
- lancement réel par le service puis par le bouton « Jouer » : Eden a démarré Super Mario Galaxy et Super
  Mario Galaxy 2 (titre du jeu dans la fenêtre d'Eden, processus non élevé), RPCS3 a démarré God of War
  Collection (environ 30 images par seconde affichées) ; les émulateurs ont ensuite été refermés ;
- chemin transmis à l'identique à l'émulateur, espaces, crochets et apostrophe compris (émulateur factice) ;
- jeux PS3 en dossier et installés : lus sur des fichiers `PARAM.SFO` fabriqués pour le test ;
- thèmes : fenêtre ouverte et refermée par clics réels, thèmes Émeraude, Sakura et Braise appliqués, toutes
  les pages parcourues sous deux thèmes sans erreur au journal, retour à Nébuleuse.

Version 1.0.21, exécuté réellement sur ce PC (Samsung SSD 980 PRO 2 To, NVMe) :

- santé lue sans droits administrateur : état Bon, 93 % de durée de vie, 36 à 37 °C, 8 630 h, 237 To écrits,
  aucune erreur de données, réserve de blocs 100 % ;
- espace de C: identique à celui annoncé par Windows (1,57 To utilisés sur 1,82 To) ;
- activité : au repos 0 %, puis pendant une écriture de test de 1,5 Go en 6 s (soit 253 Mo/s réels), débit
  mesuré de 233 à 258 Mo/s et activité de 11 à 20 % ; fichier de test supprimé ;
- carte rendue avec ces données réelles dans une fenêtre de test (`docs/ssd.png`).

Version 1.0.22, exécuté réellement sur ce PC (casque HyperX Cloud II Wireless, Dolby Access et DTS installés) :

- son : 2 sorties listées, volume 100 → 93 → 100, muet basculé puis rétabli, sortie par défaut changée puis
  rétablie ;
- son spatial : passage à Windows Sonic, désactivation, retour à DTS Headphone:X ; Dolby Atmos et DTS:X Ultra
  refusés par Windows (« la licence de ce format ne couvre pas cette sortie »), refus affiché tel quel ;
- thèmes : Musique coupe le son spatial, Film retombe sur DTS Headphone:X après le refus de Dolby Atmos,
  Défaut rétablit le format d'origine ;
- égaliseur : fichier et ligne d'inclusion écrits puis retirés dans un dossier de configuration simulé,
  contenu existant intact ;
- pilotes : 40 pilotes de fabricants listés en 34 ms ; recherche Windows Update réelle en 8 à 14 s, 1 mise à
  jour proposée et étiquetée « Facultatif » ; installation refusée proprement sans droits administrateur ;
  interrupteur automatique désactivé par défaut, et rien n'est installé tant qu'il l'est ;
- les deux onglets rendus avec ces données dans une fenêtre de test (`docs/dolby-atmos.png`, `docs/drivers.png`).

Version 1.0.23, exécuté réellement sur ce PC :

- recherche approfondie : 2 pilotes plus récents trouvés dans le catalogue Microsoft en 6 s (audio AMD
  10.0.1.41 → 10.0.1.42, Bluetooth MediaTek 1.1044.0.556 → 1.1146.2.576), que Windows Update ne proposait
  pas ; un pilote réseau plus récent mais publié pour un autre sous-système a été écarté ;
- paquet du catalogue téléchargé depuis les serveurs de Microsoft, empreinte SHA-256 identique à celle
  annoncée, puis supprimé sans installation ;
- site officiel AMD : versions 26.11.1 (Optional) et 26.10.1 (WHQL) lues sur la page de la RX 7900 XT ;
  rien n'est proposé car la 26.11.1 est déjà installée ; signature d'un exécutable AMD reconnue, exécutable
  non signé refusé ;
- Equalizer APO est maintenant installé : le fichier `astrahub.txt` du thème Film et sa ligne d'inclusion
  sont présents dans sa vraie configuration ; la désactivation de l'exemple a été testée sur une copie de
  cette configuration ;
- fenêtre principale, onglets Dolby Atmos et Drivers rendus dans une fenêtre de test (`docs/barres-etat.png`).

Version 1.0.4, vérifié :

- profil Shopping : table gamma calculée différente de l'origine (milieu de gamme à 56,6 % au lieu de 50,2 %)
  et de chacun des autres profils ;
- cartes Dolby Vision et Dolby Atmos sélectionnées et agrandies à 103 % : à 7 px du bord gauche, lueur entière
  (`docs/survol-cartes.png`) ;
- 12 onglets visités puis 5 changements de thème : nombre d'abonnés aux services inchangé ; tableau de bord
  désabonné quand il est masqué, réabonné quand il revient ;
- journal de l'application : une seule erreur enregistrée, provenant d'un banc de test et non de l'application.

**Non vérifié** :

1. l'effet des stratégies dans les navigateurs eux-mêmes (seule l'écriture du registre est vérifiée) ;
2. le parcours à la souris des écrans en mode administrateur (les fonctions ont été appelées par un banc
   de test, pas par clics dans la fenêtre) ;
3. les jeux protégés par un anti-triche (aucun n'a été lancé) ;
4. **l'effet visible des profils d'image** : la table gamma agit après la capture d'écran, seul votre œil
   peut juger le rendu, d'autant qu'en HDR les curseurs agissent plus fort qu'en SDR ;
5. la luminosité du moniteur par DDC/CI : en HDR, cet écran accepte la commande mais ne l'applique pas
   (AstraHub le signale) ; non essayé en SDR ;
6. le gain de latence lui-même (aucune mesure d'« input lag » n'a été faite) et les onglets 1.01 sur un PC
   sans carte AMD (les réglages AMD y sont annoncés indisponibles, chemin non exécuté) ;
7. les émulateurs autres que RPCS3 et Eden (aucun n'est installé ici) : leurs arguments par défaut n'ont pas
   été exécutés ; Lichii et Eglantine sont détectés mais n'ont pas été lancés ;
8. un vrai jeu PS3 en dossier ou installé dans `dev_hdd0` (aucun sur ce PC) ;
9. la carte SSD pour un disque SATA, un disque dur ou plusieurs disques (un seul SSD NVMe ici) : la lecture
   des attributs SMART SATA et les seuils « À surveiller / Critique » n'ont pas été exécutés sur un cas réel ;
10. **l'égaliseur sur le son réel** : Equalizer APO n'est pas installé ici, seule l'écriture de ses fichiers
    est vérifiée ;
11. **l'installation d'un pilote** et le mode automatique activé : aucun pilote n'a été installé pendant les
    essais (ce serait une modification du système que vous n'aviez pas demandée) ; le téléchargement,
    l'installation et la demande de redémarrage passent par l'agent Windows Update mais n'ont pas été exécutés ;
12. Dolby Atmos actif : la licence Dolby Access de ce PC ne couvre pas le casque, Windows le refuse ;
13. l'installation d'un pilote du catalogue (décompression, `pnputil`) et le téléchargement puis l'ouverture
    de l'installateur AMD : non exécutés, pour la même raison ;
14. les barres d'état à l'état « actif » : vues seulement à l'état inactif (le Super Boost de la session de
    l'utilisateur était en cours, aucun mode n'a été activé pendant les essais).

## Limites et risques

- **Anti-triche** : les jeux protégés (EAC, BattlEye, Vanguard…) peuvent refuser le changement de priorité
  ou d'affinité ; AstraHub l'inscrit au journal et continue. Ne moddez pas un jeu en ligne compétitif.
- **Mods et mises à jour** : si Steam met à jour un jeu pendant que des mods sont actifs, la sauvegarde
  contient l'ancienne version des fichiers. Désactivez les mods avant une mise à jour, ou utilisez
  « Vérifier l'intégrité des fichiers » dans Steam en cas de doute.
- **Antivirus** : la modification de `hosts` peut être signalée ou annulée. La liste de base ne contient
  aucun domaine Microsoft pour éviter l'alerte « HostsFileHijack » de Defender.
- **Applications fermées par le boost** : fermées sans demander ; n'ajoutez à la liste que des programmes
  sans travail non enregistré. Les applications du Store ne sont pas relancées par AstraHub (Windows le
  fait à la demande).
- **Préférence GPU** : sans effet sur un PC à une seule carte graphique (cas de ce PC).
- **Compte standard élevé avec un autre compte admin** : les réglages « utilisateur » (Mode Jeu, anti
  pop-up Windows) s'appliqueraient alors au compte administrateur, pas au vôtre.
- **Jeux Xbox / Game Pass** (`C:\XboxGames`) : non ajoutés par défaut, leurs exécutables ne se lancent pas
  toujours directement.
- Le gardien de fenêtres et le suivi des jeux s'arrêtent quand AstraHub est fermé (pas d'icône de zone de
  notification dans cette version).

## Données

Tout est dans `%LOCALAPPDATA%\AstraHub` : `settings.json`, `library.json`, `mods\`, `adblock\`, `covers\`,
`picture_state.json` et `latency_state.json` (présents seulement tant qu'un profil ou le mode latence est actif),
`astrahub.log`. Avant de désinstaller, désactivez l'anti-pub et les protections anti pop-up dans
l'application, ainsi que le mode latence, pour que tout soit remis en l'état.

## Arborescence

```
AstraHub/
  AstraHub.csproj, app.manifest        projet, manifeste (DPI, asInvoker)
  App.xaml(.cs)                        démarrage, élévation UAC, instance unique, restauration à la sortie
  MainWindow.xaml(.cs)                 fenêtre, navigation latérale, indicateurs, notifications
  Themes/Theme.xaml                    thème sombre, boutons, interrupteurs, animations
  Controls/Controls.cs                 jauge circulaire, mini-courbe, convertisseurs
  Controls/Dialogs.cs                  boîtes de dialogue
  Controls/ViewEvents.cs               abonnement des pages aux services, limité à leur affichage
  Core/Native.cs                       déclarations Win32
  Core/Admin.cs                        UAC, lancement non élevé, utilitaires de processus
  Core/RegBackup.cs                    sauvegarde / restauration de valeurs de registre
  Core/Amd.cs                          pilote AMD par ADLX (FreeSync, VSR, Anti-Lag, V-Sync, saturation, nuance)
  Core/Screens.cs                      table gamma, DDC/CI, HDR, fréquence d'affichage, souris
  Core/Disks.cs                        disques : modèle, volumes, santé SMART (NVMe et SATA)
  Core/Audio.cs                        sorties audio, volume, son spatial
  Core/InstanceSignal.cs               instance unique : réafficher ou quitter l'instance en cours
  Core/AppIcon.cs                      logo aux couleurs du thème : fenêtre, notification, raccourcis
  Core/Store.cs                        chemins, JSON, journal
  Models/Models.cs                     jeux, réglages, options
  Services/SystemMonitor.cs            CPU, RAM, GPU en temps réel
  Services/DiskMonitor.cs              disques : activité, espace et santé en continu
  Services/RamCleaner.cs               libérateur de RAM
  Services/SteamScanner.cs             lecture VDF/ACF, bibliothèques Steam
  Services/LibraryService.cs           analyse des dossiers, fusion, pochettes, icônes
  Services/GameLauncher.cs             lancement, priorité, affinité, suivi
  Services/ModManager.cs               mods : magasin, déploiement, sauvegarde, restauration
  Services/BoostService.cs             Super Boost, services Windows, plans d'alimentation
  Services/AdBlockService.cs           anti-pub (hosts), listes
  Services/PopupProtection.cs          réglages anti pop-up, gardien de fenêtres
  Services/PictureService.cs           profils d'image, calcul de la table gamma, restauration
  Services/LatencyService.cs           mode latence minimale, sauvegarde et restauration
  Services/EmulatorService.cs          émulateurs : détection, analyse des ROM, lancement, PARAM.SFO
  Services/ConsoleCatalog.cs           consoles : couleurs, proportions des boîtiers, sources de jaquettes
  Services/DiscIds.cs                  identifiants officiels lus dans les jeux (ISO PS3, disques Wii/GameCube, DS/3DS)
  Services/RomCovers.cs                jaquettes des émulateurs : bases GameTDB / libretro, correspondance, cache
  Services/EmuLibrary.cs               bibliothèque des émulateurs : regroupement par jeu et par console
  Controls/CoverArt.cs                 chargement des jaquettes, jaquette provisoire aux couleurs de la console
  Services/ThemeService.cs             thèmes de couleurs
  Services/TrayService.cs              icône et menu de la zone de notification
  Services/AudioService.cs             thèmes sonores, réglages par sortie, Equalizer APO
  Services/SoundEngine.cs              moteur de son : brancher, débrancher, réglages, état en direct
  Services/EqCurve.cs                  filtres paramétriques, réponse en fréquence, compensation
  Controls/ResponseCurve.cs            courbe de réponse de l'égaliseur
  Controls/TiltCover.cs                pochette en 3D qui s'incline vers la souris
  Services/DriverService.cs            pilotes installés, recherche et installation par Windows Update
  Services/DriverSources.cs            catalogue Microsoft Update, site officiel AMD, téléchargement vérifié
  Views/                               Tableau de bord, Bibliothèque, Réglages du jeu, Mods, Émulateurs, Sécurité, Boost, Dolby Vision, Dolby Atmos, Latency, Drivers, Paramètres
build.ps1, install.ps1                 compilation en .exe, installation / désinstallation
installer/AstraHub.iss                 script Inno Setup (facultatif)
tools/son/                             module audio (C++), contrôles et script de compilation
tools/make-icon.ps1                    génération de l'icône
publish/AstraHub.exe                   exécutable compilé
```

## Version Mac

Le dossier `AstraHubMac/` contient AstraHub pour macOS (interface Avalonia), avec ses propres numéros de version.
Elle est construite et testée sur un vrai Mac par GitHub (`AstraHub --diagnostic` lit tous les services sans rien
changer ; étiquette `mac-vX.Y`), puis son image disque (Apple Silicon et Intel) est ajoutée à la dernière release
Windows. L'app Mac cherche ses mises à jour dans ces images, quelle que soit la release qui les porte.

### Mac 1.0 — première version
- macOS 12 ou plus récent, puces Apple et Intel ; même style et même menu que sur Windows, sept thèmes (le logo du
  Dock prend les couleurs du thème tant qu'AstraHub est ouvert).
- **Tableau de bord** : processeur, mémoire, carte graphique (utilisation lue dans le pilote) et disque en direct ;
  consommation processeur, carte graphique et moteur neuronal mesurée par macOS à la demande.
- **Jeux** : bibliothèque Steam et applications classées « Jeux », jaquettes, journal du temps de jeu, **mods**
  (.zip ou dossier, activation par jeu, fichiers d'origine gardés et remis).
- **Performances** : Super Boost (Économie d'énergie coupée, Haute puissance, Spotlight en pause, mémoire inactive
  libérée, applications de synchronisation fermées puis rouvertes) ; Latency (accusés TCP immédiats, souris sans
  accélération, AWDL coupé en option ; coupé proprement si un redémarrage du Mac remet les réglages réseau).
- **Image et son** : Dolby Vision (Défaut, Film, Shopping, Lecture, FPS et Personnalisé à curseurs, par la table de
  couleurs de macOS) ; Dolby Atmos (sortie audio, fréquence, volume, balance, sourdine, par Core Audio).
- **Entretien** : nettoyage (caches, journaux, rapports, Xcode, Corbeille) et Réseau (test, comparatif et choix des
  DNS). **Paramètres** : mises à jour depuis GitHub.
- Pas d'équivalent sur Mac, par choix d'Apple : réglages du pilote graphique, saturation et HDR, égaliseur et son
  spatial du système, pilotes. Émulateurs, sauvegardes et mode canapé arriveront dans une prochaine version Mac.
