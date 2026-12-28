# Contrôle d'AstraBlocker sur YouTube

À lancer avant chaque version qui touche AstraBlocker, ou quand YouTube change :

```powershell
node --test tools/AstraBlockerYouTube/playback.test.cjs tools/AstraBlockerYouTube/modules.test.cjs
dotnet run --project tools/AstraBlockerYouTube -c Release
dotnet run --project tools/AstraBlockerYouTube -c Release -- --etendu --panneau
```

Les tests Node simulent des réponses incomplètes, des lectures concurrentes, des annulations et des écrans figés.
Ils exécutent le script de l’extension sans connexion réseau.

Le programme lance un Chrome sans fenêtre avec un profil temporaire neuf. Il n'utilise jamais le profil de
l'utilisateur et aucun compte n'est connecté. Il y charge `AstraHub/Assets/astrablocker` et ouvre cinq vidéos
publiques. Pour chacune, il vérifie que :

- `page.js` est chargé ;
- le temps de lecture avance ;
- le compteur des images présentées progresse encore en fin de lecture ;
- aucune pub n’est détectée lors des relevés espacés de deux secondes ;
- il n'y a ni erreur du lecteur ni message anti-bloqueur ;
- aucune couche n'a été mise à l'écart.

Il ouvre aussi une page de recherche, qui doit afficher ses résultats sans pub visible.

Le code de sortie est le nombre de contrôles en échec. Le profil est supprimé à la fin.

## Quand le lancer

- Avant chaque version qui embarque AstraBlocker.
- Une fois par semaine, même sans nouvelle version : YouTube change son site sans prévenir. Un échec signale qu'il
  faut corriger `AstraHub/Assets/astrablocker/reglages-youtube.js` (sélecteurs, clés, étiquettes) avant que les
  utilisateurs ne le voient.
- Le lancer sur un PC normal. Les serveurs d'intégration continue (GitHub Actions) sont souvent pris pour des robots
  par YouTube, ce qui donne de faux échecs.

En cas d'échec, relancer une fois pour écarter un incident réseau. Ensuite, comparer avec `--sans-extension` :
- si la vidéo échoue aussi sans l'extension, c'est YouTube ou le réseau ;
- sinon, c'est AstraBlocker.

Options :

- `--extension <dossier>` : utiliser un autre dossier d'extension ;
- `--sans-extension` : faire une mesure de référence sans extension ;
- `--secondes N` : durer N secondes par vidéo (24 par défaut) ;
- des identifiants de vidéo en fin de ligne remplacent la liste par défaut.

## Contrôles 1.7

Avec la 1.7.2, ajouter `--carte` pour simuler dans Chrome une publicité dont la vidéo disparaît
avant l’activation du bouton Ignorer. Le contrôle vérifie la coupure et la restitution du son, le rejet
du bouton masqué et de celui de l’annonceur, puis un clic unique après activation.
La boucle de 250 ms traite les annonces sans observateur permanent. Le test tolère un délai de
800 ms et vérifie aussi qu’aucun bouton n’est recherché hors publicité pendant le scénario.
La simulation ne mesure pas le délai avant que YouTube autorise le passage d’une annonce réelle.

L’option `--etendu` sélectionne un Short, un direct, une vidéo avec demande de qualité 2160p
et une playlist. Le banc signale les scénarios non atteints, y compris si le direct devient indisponible.
L’option `--panneau` vérifie le diagnostic, l’enregistrement d’une règle, le rejet d’une valeur invalide
et le rétablissement du filtrage initial dans le profil temporaire. Réserver cette option à la version 1.7.

Les mesures JS et de durée des tâches concernent la page entière. La première peinture concerne aussi
l’interface. La mesure de lecture repère le premier élément vidéo en cours de lecture avec une image
et un temps positif, à 100 ms près. La qualité peut varier entre deux passages. Pour comparer deux
versions, alterner leur ordre, répéter les mesures et contrôler la résolution.

Un profil déconnecté ne reproduit pas toutes les réponses du serveur. L’absence de publicité aux relevés
ne prouve pas qu’une publicité aurait été proposée. La coupure en milieu de vidéo et le gel du lecteur
sont simulés par les tests Node. Une playlist détectée indique que la liste est chargée.

## Règles du fil indépendantes d’AstraHub

Sur YouTube, ouvrir AstraBlocker puis **Règles locales du fil**. Coller un objet JSON et appliquer.
Les ajouts sont conservés dans le stockage local de l’extension. Les onglets YouTube ouverts reçoivent
les changements pour les prochains contenus. Actualiser le fil pour retraiter les éléments déjà affichés.
Le bouton de réinitialisation efface les ajouts. Aucun téléchargement de code ni permission supplémentaire.

Exemple de format avec une clé fictive pour le test.

```json
{"badges":["Contenu sponsorisé"],"cles":["testPromoRenderer"]}
```

Les étiquettes sont comparées en entier, avec 24 caractères au maximum. Les clés sont des noms
alphanumériques de composants terminés par Renderer. Limite de 64 entrées au total. Ces ajouts
concernent le fil et les étiquettes des Shorts. Une évolution du protocole vidéo nécessite une
nouvelle version du code.

## Méthodes iPhone et diagnostic (1.7.3)

L’interrupteur **Méthodes iPhone** du panneau coupe le relais et la récupération dans tous les onglets YouTube.
Le filtrage des réponses, du fil et le passage des pubs restent actifs. À essayer en premier quand une vidéo se bloque.
**Copier le diagnostic** place dans le presse-papiers les versions et les compteurs de l’onglet, sans vidéo, adresse ni compte.

YouTube réutilise les cases de son fil. Une case masquée pour une pub est rendue dès qu’elle mène à un autre contenu
sans étiquette publicitaire.

## Décisions du moteur

Le classement des clients de récupération est propre à l’onglet. Une réponse exploitable augmente
la note du client et un échec la réduit. Deux échecs successifs suspendent ce client cinq minutes.
Trois échecs consécutifs du relais ou de la récupération suspendent la méthode cinq minutes.
Le panneau compte une lecture lorsque le temps et les images progressent après intervention.
Une reprise locale est tentée en cas de gel. Une lecture à durée inconnue repart sans position imposée.
Le rechargement de secours reste limité à une fois par vidéo et par session d’onglet.
Le seuil de détection d’une image figée passe de 5 à 12 secondes pendant la transition de qualité
ou en cas de données insuffisantes. Le seuil reste borné si la qualité oscille.

## Repères pour la relecture de la 1.7.0

- Cinq vidéos publiques, 16 secondes par vidéo et par version, en profil temporaire. Les cinq lectures
  progressaient avec la 1.6.1 et la 1.7.0. Médiane de première peinture de 788 ms puis 800 ms.
  Le tas JS médian de la page était de 126 puis 130 Mio environ. Résolutions et collectes mémoire
  variables, sans preuve de gain de vitesse ou de RAM. Ne pas présenter ces chiffres comme le coût de l’extension.
- Sur la recherche musique, cinq annonces visibles lors d’un passage sans extension, zéro avec la 1.7.
  Les annonces servies peuvent varier entre les passages.
- Le premier direct choisi était indisponible même sans extension. Le scénario utilise désormais
  la page de direct de France 24. Le test Shorts recherche la vidéo active parmi les lecteurs préchargés.
- Un passage 4K a déclenché une reprise et seulement 6,3 secondes de progression sur 16.
  Après ajustement, deux sessions de 24 secondes ont atteint 3840 × 2160 avec respectivement
  19,8 et 18,7 secondes de progression, sans incident ni reprise, une fois avec relais iOS.
  La cause exacte de l’incident initial reste incertaine.
  Conserver les tests de bascule et de délai maximal en cas de changement du détecteur.

## Accélérateur (1.27)

Une extension ne peut accélérer ni le moteur de Chrome ni la connexion. Elle peut enlever de l'attente et du travail inutile. Seul ce qui a été mesuré utile est resté.

- `avance.js` : la souris s'arrête 90 ms sur un lien du même site, ou le bouton s'enfonce : le texte de la page suivante est demandé (« speculation rules », `prefetch`). Rien n'y tourne avant le clic. `preparable.lien` écarte tout lien qui agit (déconnexion, panier, suppression…), `preparable.site` les banques, messageries, box et applications. 20 pages au plus par page.
- `calme.js` : les animations CSS sans fin s'arrêtent à plus de 400 px de l'écran et repartent avant d'y revenir. Vitesse nulle, jamais `pause()` : le site garde la main. Les départs d'une image sont traités ensemble (un par un, 1000 animations bloquaient la page 9 s). Une vitesse demandée n'est pas lisible tout de suite (`pending`) : ne jamais la relire pour décider.
- `acceleration.js` : un site qui refuse (401, 403, 405, 429, 503) ou chez qui 25 pages préparées n'ont jamais servi est laissé tranquille 7 jours.
- Écarté après mesure : mise en veille des onglets (aucun gain, retour plus lent), pages entièrement préparées (pas plus rapides, scripts lancés avant le clic), consigne par en-tête `Speculation-Rules` (le navigateur vérifie alors chaque lien : +300 ms sur une page de 6000 liens).

Réglage du panneau : « Accélérateur » (`vite` dans le stockage). « Ce site marche mal » sait aussi le couper sur un seul site (groupe `vitesse`).

## Éviter l'AV1 (1.28.0)

Pilote AMD Adrenalin 26.12.1, cartes RX 7000 : une vidéo AV1 décodée par la carte rejoue d'anciennes images dès qu'une autre vidéo tourne. Reproduit sans AstraBlocker (jusqu'à 80 images fautives sur 106) ; aucune faute avec l'AV1 au processeur, le H.264 ou le VP9.

- `sansav1.js` (dans la page) répond « non » à l'AV1 dans `isTypeSupported`, `canPlayType`, `decodingInfo` et `isConfigSupported`. YouTube envoie alors du VP9, jusqu'en 4K. La 8K n'existe qu'en AV1.
- Sans choix de l'utilisateur, actif seulement si la carte est « amd rdna-3 » (WebGPU, lu à l'installation et au lancement). Réglage `av1` : `{ carte, on }`, `on` passe avant `carte`.
- **Réglage temporaire, à supprimer quand AMD aura corrigé son pilote.** En attendant une nouvelle version, une réparation signée avec `coupe: ["av1"]` l'éteint pour tous.
- Pour le supprimer : `sansav1.js`, son nom dans `Files` (`AstraBlocker.cs`), `av1` dans `fond.js`, `enquete.js`, `reparations.js`, `panneau.html` et `panneau.js`, les deux tests « éviter l'AV1 » et les listes de groupes dans `modules.test.cjs`, la clé `av1` du stockage, cette section.
- Limite : une vidéo imposée par `<source type="…av01…">` n'est pas concernée, la page ne pose alors aucune question.

## Corrections 1.28.1 (audit de GPT, reproduites avant correction)

- Accélérateur : 20 pages préparées au plus par page ouverte (le compteur oubliait les anciennes, 34 sur 34 survols). L'interrupteur et la mise au repos d'un site sont relus à chaque lien, donc valables dans une page déjà ouverte.
- « Ce site marche mal » : si aucune protection ne suffit seule, tout est coupé puis chacune est remise à son tour. Seules les vraies coupables restent coupées (avant : toutes). Les listes ne comptent comme cassées que si elles suffisent seules.
- Lecteurs intégrés : une exception ne vaut que chez le site concerné. Le navigateur n'écartant un script que selon l'adresse du cadre, `fond.js` rend les protections au même lecteur dès qu'il s'ouvre ailleurs (`coupeIci`). Limite : elles y arrivent un instant après le début de la page.
- Encart « Sponsorisé » isolé dans un article : retiré si tous ses liens sont déclarés `nofollow` ou `sponsored` par le site ; l'intertitre qui suit reste.

## Service jamais bloqué par les listes (1.28.2)

- Le tri des listes (à l'installation, puis chaque jour) occupait le service de fond 2 à 7 secondes d'affilée : une fausse alerte était arrêtée en retard. `souffler()` (`listes.js`) rend la main toutes les 12 ms. Plus long blocage mesuré : 2 076 ms avant, 260 à 290 ms après (l'envoi des règles au navigateur, en une seule fois pour que l'ancien jeu reste en place).
- `compilerListes`, `rangerTiroirs` et `compilerAvancees` sont donc asynchrones. Résultat identique, vérifié sur les vraies listes.
- OISD a une copie de secours, le dépôt officiel sur GitHub.

## Choix, comptes et liens honnêtes (1.29.0, feuille de route de GPT)

- **Sites** : `suffixes.js` contient la Public Suffix List (MPL 2.0), consultée sur place. `siteOf` : site indépendant (`moi.github.io`). `domaineOf` : propriétaire du nom (`github.io`). Les pages n'ont qu'une version courte, écrite entre `// <suffixes …>` et `// </suffixes>` : la longue, dans chaque cadre, doublait la mémoire. Mise à jour : `node suffixes.cjs <public_suffix_list.dat> <dossier de l'extension>`.
- **Masquage** : 588 règles fines rangées sous un indice que la page doit contenir (classe, identifiant, serveur d'un lien), 164 sans indice, posées dans la page principale seulement. `[class]… > div` est refusé : une seule règle de cette forme coûtait 23 ms par page.
- **Règles de l'utilisateur** : `caches` (masqués) et `sources` (bloquées sur ce site seulement), YouTube compris. Elles n'apprennent plus rien à AstraBlocker. `avantRegles` garde l'état d'avant, par site, pour l'annulation. La fenêtre du sélecteur est fermée à la page : vu de `window`, tout clic y a la même cible, c'est `root.elementFromPoint` qui dit quel bouton est dessous.
- **Cookies** : `cookie` = le site a fermé lui-même son bandeau après le refus ; `cookieAttente` = refus cliqué, sans confirmation ; `cookieMasque` = bandeau caché, rien accepté ; `cookieEchec` = resté à l'écran.
- **Comptes** : `net::ERR_BLOCKED_BY_CLIENT` (webRequest) au lieu de `onRuleMatchedDebug` : une règle qui laisse passer n'est plus comptée, et cela marche hors du mode développeur. Les anciens totaux mélangés sont dans `avant` et `cookieAvant` ; AstraHub reçoit toujours les mêmes sommes. Données économisées : 50 Ko par demande arrêtée, le quart bas de 12 sites chargés avec et sans l'extension (médiane 116 Ko).
- **Liens** : `propre.js`. Un paramètre inconnu est gardé ; un lien signé, de connexion, de paiement ou de téléchargement n'est jamais touché, à la main comme en route (règle 900 de `liens.json`).

## Retours fiables, mode lecture et mémoire (1.30.0)

- **Listes** : chaque version gardée contient aussi le texte des listes d'où viennent les règles avancées (`fines`) : un retour en arrière remet les deux. Pendant les deux jours d'attente (`gel`), ni l'alerte de panne ni un changement de version ne reprend les nouvelles listes ; seul l'utilisateur le peut. Des listes tombées sous 60 % de leur taille sont refusées, qui que ce soit qui les demande.
- **Choix de l'utilisateur** : `choix.listes`, `choix.avancees`, `choix.bouclier` changent à chaque bascule. Un travail long compare ce numéro avant chaque écriture et s'arrête ; la bascule range derrière lui (`seulListes`).
- **Interrupteur d'un site** : couper `journal.fr` coupe aussi ses sous-domaines. Le panneau dit par quel réglage (`offPar`), et réactiver retire ce réglage-là.
- **Règles avancées** : reçues même quand les listes publiques sont coupées (`majAvancees`) ; `pause` et `echec` sont dits dans le panneau.
- **Mode lecture** (`lecture.js`) : injecté seulement à la demande. Ne reprend que ce que le site affiche : un texte caché, flouté ou coupé pour les abonnés le reste.
- **Mémoire** (`memoire.js`, clé `memoire`) : raisons, confiance, dernière demande arrêtée, contradictions. Un serveur appris seulement pour son pistage est rejugé après 30 à 365 jours, trois à la fois, scripts toujours bloqués ; il est repris à sa première mauvaise réponse. Une régie est abandonnée si elle livre du contenu utile, si trois sites lui demandent leur mise en page, si deux sites en ont besoin d'après l'utilisateur, ou si plus rien ne la demande depuis six mois. « Ce site marche mal » essaie d'abord ce qui a été appris (`appris[h].non` : sites où elle n'est plus bloquée).

## Pages lourdes et cadres intégrés (1.30.1)

- **Lectures de la page** : `cookies.js`, `chasseur.js`, `relais.js` et `alertes.js` la consultent juste après un affichage (`ensuite`), avec un délai de secours, et ne recopient plus son texte entier pour le mesurer (`depasse` compte et s'arrête). Frandroid porte 2,1 millions de caractères de données dans ses scripts.
- **Cadres intégrés** (vidéo, message) : `cookies.js` n'y jette qu'un coup d'œil toutes les 500 ms (`parleDeCookies`, `isoleParle`) et ne surveille pour de bon que si le cadre parle de cookies ou vient d'un gestionnaire connu. Un cadre invisible n'est plus traité. L'arrivée d'un composant isolé n'est signalée par rien : il faut le relire, sinon son bandeau reste.
- **Mesures** (jeu ouvert, sans carte graphique, 20 Minutes, Frandroid, Allociné, Clubic) : scripts des pages sur Frandroid 365 → 288 ms. Total processeur en première visite, médiane de 5 tours : 1.30.0 9,60 s, 1.30.1 9,57 s, uBlock Origin 9,46 s, écart dans le bruit. Pages déjà visitées, processus des pages seulement : 4,78 / 4,75 / 4,93 s. Sur Frandroid, uBlock reste devant : 3,17 s contre 3,42 s en première visite.

## Logo (1.30.2)

La gardienne et son bouclier, en `icon16`, `icon32`, `icon48` et `icon128`. Dessins d'origine dans `design/logo-astrablocker` : un par famille de tailles, les petits sont simplifiés. Ne pas réduire le grand.

## Réparations signées

`astrablocker/reparations.json` est lu par l'extension toutes les six heures. Depuis la 1.26.0, il n'a d'effet que s'il est signé.

1. Modifier le fichier (`coupe`, `doux`, `laisser`, `bloquer`, `masquer`, `montrer`, `youtube`).
2. `node tools/AstraBlockerYouTube/signer.cjs signer astrablocker/reparations.json` : le contenu est vérifié, « n » augmente, la signature est ajoutée.
3. Publier le fichier. Toute retouche après la signature l'annule : il faut signer de nouveau.

Pour retirer une réparation : vider les listes, signer, publier. La clé privée reste hors du dépôt, chiffrée par Windows pour un seul compte. La même clé signe les mises à jour d'AstraHub : voir plus bas ce qui change si elle est perdue ou volée.

## Mises à jour d'AstraHub signées

AstraHub n'installe une version que si un fichier `AstraHub-Setup-<version>.exe.sig` l'accompagne, signé par l'auteur pour cette version, cette taille et cette empreinte (`AstraHub/Services/UpdateSignature.cs`). Le setup est construit et signé sur l'ordinateur de l'auteur, jamais sur GitHub : qui vole le compte GitHub peut mettre un faux setup en ligne, pas le faire installer par AstraHub.

1. Mettre à jour les numéros de version et les notes, enregistrer dans git, envoyer l'étiquette `v<version>`. GitHub teste, compile et prépare la release en brouillon.
2. `powershell -ExecutionPolicy Bypass -File tools/Preparer-Version.ps1` : construit le setup et le zip depuis le même code et signe le setup. Il refuse s'il reste des changements non enregistrés. `-Essai` permet un essai avec les changements en cours.
3. Les deux commandes affichées à la fin ajoutent les fichiers au brouillon, puis le publient. Publiée sans son `.sig`, une version n'est installée par personne.

Limites : les versions jusqu'à la 2.32.2 ne vérifient pas la signature, et un setup téléchargé à la main depuis GitHub n'est pas vérifié non plus.

La clé :

- **Copie de secours** : `powershell -ExecutionPolicy Bypass -File tools/Sauver-Cle.ps1 -Vers <fichier>`, protégée par une phrase secrète. Sans elle, une panne ou une réinstallation de Windows laisserait les AstraHub installés sans mise à jour possible, sauf réinstallation à la main.
- **En changer** : ajouter la nouvelle clé publique à `UpdateSignature.Keys` et à `CLES_REPARATIONS`, publier cette version signée par l'ancienne clé, puis retirer l'ancienne à la version suivante. Volée : le faire tout de suite.
