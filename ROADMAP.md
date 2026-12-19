# AstraHub • Feuille de route vers la 3.0

| Version | Priorité | État |
|---|---|---|
| 2.25 | Corrections critiques et restauration fiable | Publiée |
| 2.26 | Tests automatisés et prévention des régressions | [Publiée](https://github.com/wadoud4688-sketch/AstraHub/releases/tag/v2.26) |
| 2.27 | Optimisation des performances internes | [Publiée](https://github.com/wadoud4688-sketch/AstraHub/releases/tag/v2.27) |
| 2.28 | Diagnostic matériel approfondi | En cours sur `codex/diagnostic-2.28` |
| 2.29 | Refonte et amélioration du Labo | Prévue |
| 3.0 | Optimisation adaptative et expérience utilisateur premium | Objectif final |

La [PR nº 2](https://github.com/wadoud4688-sketch/AstraHub/pull/2) a été fusionnée pour la 2.26. Chaque optimisation doit avoir une justification technique, une méthode de vérification et, lorsque c’est possible, une procédure de restauration.

## 2.25 et 2.26 • Fiabilité

- Préserver les fonctionnalités existantes et la restauration des réglages après un arrêt brutal ou une restauration interrompue.
- Pour chaque correction, ajouter si possible un test qui reproduit le défaut et empêche son retour.
- Compiler en Release et vérifier les modifications importantes sur le véritable exécutable Windows en local, avec un profil isolé.
- Couvrir le démarrage, la bibliothèque, le rendu WPF, la navigation, la réduction, le passage dans la zone de notification, le retour à l’écran, la fermeture et la relance.

## 2.27 • Performances internes

Mesurer les coûts des minuteries, capteurs, images et animations. En jeu, différer le travail inutile en conservant les mesures demandées et les optimisations actives.

1. **Minuteries et capteurs.** Arrêt du journal au repos quand il est désactivé, mutualisation des relevés de puissance et réutilisation des instantanés de processus.
2. **Images et animations.** Cache de jaquettes optimisé, reflets masqués interrompus et abonnements du zoom retirés au déchargement. Comparatif local sur 2 000 jeux et écran 280 Hz consigné dans [PERFORMANCE.md](PERFORMANCE.md). Suivre les intervalles longs au premier plan en vérifiant que l’écran est allumé.

| Indicateur | Cible à vérifier sur le matériel |
|---|---|
| CPU au repos | Moins de 0,5 % |
| CPU d’AstraHub en jeu | Moins de 0,2 % en moyenne |
| RAM en arrière-plan | Moins de 100 Mo, en distinguant mémoire résidente et privée |
| GPU en arrière-plan | Proche de 0 % |
| Démarrage à chaud | Moins de 2 secondes |
| Navigation | Aucun blocage perceptible |

Le [bilan de la candidate](AUDIT-2.27.md) complète les [mesures locales](PERFORMANCE.md). La bibliothèque est virtualisée, les jaquettes 3D sont créées au survol et la fermeture du bandeau libère sa fenêtre native. Les essais sur Path of Exile 2 alternent les périodes avec et sans bandeau.

Deux points restent à confirmer pour quantifier le gain en conditions reproductibles. Refaire les transitions au premier plan avec de vraies jaquettes et comparer les temps de trame sur un parcours de jeu identique. Les cibles ci-dessus restent des objectifs matériels.

## 2.28 • Diagnostic matériel

### Progression de l’histoire

La bibliothèque recherche les sauvegardes locales des cartes affichées via SaveFinder, y compris les chemins du catalogue déjà disponible sur le PC. Les lectures sont séquentielles, hors du fil d’interface, à l’ouverture et après la fin d’une partie détectée. Aucun téléchargement de code et aucune écriture dans les sauvegardes.

Le lecteur générique reconnaît des pourcentages explicites de campagne en JSON, XML ou INI. En JSON il accepte aussi les chapitres terminés et leur total dans un même objet de campagne. La recherche se limite à trois niveaux de sous-dossiers, 1 024 entrées et 2 Mio pour le fichier candidat le plus récent. La barre reste masquée si la donnée manque, si les valeurs se contredisent ou si le format est illisible. Les sauvegardes binaires propriétaires et la progression distante seule ne sont pas couvertes.

Cyberpunk 2077 conserve son lecteur dédié, avec douze jalons de la campagne principale définis par AstraHub d’après les [groupes de quêtes](https://github.com/oliveibb/cyberpunk2077moddingdocumentation/blob/main/for-mod-creators-theory/references-lists-and-overviews/reference-quest-ids.md). Chaque jalon a le même poids.

Le test facultatif `dotnet run --project AstraHub.WindowsChecks -c Release -- --story` vérifie les deux vues avec les métadonnées locales de Cyberpunk 2077. L’option `--story-library` compte les jeux reconnus dans la bibliothèque locale.

### Diagnostic en jeu

Identifier les limites CPU et GPU, les baisses de fréquence liées à la température, les limites de puissance et les causes probables des micro-saccades. Justifier les recommandations par les mesures disponibles.

Le rapport de partie rapproche les charges CPU et GPU et compte les relevés où les saccades coïncident avec un GPU très chargé. Les seuils sont des indices de charge système. La sonde inclut les autres applications et ne permet pas de déduire une limite par cœur. Le Labo ne déduit plus une limite CPU de la seule moyenne GPU.

Le Labo vérifie la couverture des relevés avant de proposer un essai ciblé. L’enquêteur compare la fréquence des saccades selon la charge du GPU. Les anciens journaux restent consultables et les essais exploratoires restent accessibles quand la charge est indéterminée. Les seuils et les contrôles sont décrits dans [PERFORMANCE.md](PERFORMANCE.md).

À poursuivre sur une partie de huit minutes mesurées au premier plan avec un jeu dont les réglages sont pris en charge. Vérifier le rapport complet et la proposition, puis étudier les fréquences, la température et la puissance.

## 2.29 • Labo

Comparer les réglages avant et après sur plusieurs essais. Signaler les gains inférieurs à la marge d’erreur, restaurer automatiquement les réglages précédents en cas de régression et mémoriser les préférences par jeu.

## 3.0 • Optimisation adaptative et expérience premium

Adapter les recommandations au matériel et aux jeux. Unifier les pages, améliorer la lisibilité des données techniques, la personnalisation et la navigation à la manette. Vérifier la fluidité sur écran à haute fréquence et le temps d’ouverture des onglets.
