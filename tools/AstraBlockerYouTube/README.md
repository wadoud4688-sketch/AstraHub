# Contrôle d'AstraBlocker sur YouTube

À lancer avant chaque version qui touche AstraBlocker, ou quand YouTube change :

```powershell
node --test tools/AstraBlockerYouTube/playback.test.cjs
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
