# AstraHub • Feuille de route vers la 3.0

| Version | Priorité | État |
|---|---|---|
| 2.25 | Corrections critiques et restauration fiable | Publiée |
| 2.26 | Tests automatisés et prévention des régressions | [Publiée](https://github.com/wadoud4688-sketch/AstraHub/releases/tag/v2.26) |
| 2.27 | Optimisation des performances internes | [Publiée](https://github.com/wadoud4688-sketch/AstraHub/releases/tag/v2.27) |
| 2.28 | Diagnostic matériel approfondi | [Publiée](https://github.com/wadoud4688-sketch/AstraHub/releases/tag/v2.28) |
| 2.28.1 | Navigation, interactions et diagnostic des saccades | [Correctif Windows](https://github.com/wadoud4688-sketch/AstraHub/releases/tag/v2.28.1) |
| 2.29 | Interactions, thèmes et fiabilité des essais | [Publiée](https://github.com/wadoud4688-sketch/AstraHub/releases/tag/v2.29) |
| 2.30 | Mode canapé par console, bibliothèque immersive, diagnostic réseau en jeu et Mods 2.0 | Contrôles de sortie |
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

Le [bilan de la 2.28](AUDIT-2.28.md) couvre le diagnostic VRAM, RAM et volume du jeu, le mode adaptatif de Super Boost et la migration depuis la 2.27. La refonte du Labo reste le prochain chantier.

Identifier les limites CPU et GPU, les baisses de fréquence liées à la température, les limites de puissance et les causes probables des micro-saccades. Justifier les recommandations par les mesures disponibles.

Le rapport de partie rapproche les charges CPU et GPU et compte les relevés où les saccades coïncident avec un GPU très chargé. Les seuils sont des indices de charge système. La sonde inclut les autres applications et ne permet pas de déduire une limite par cœur. Le Labo ne déduit plus une limite CPU de la seule moyenne GPU.

Le Labo vérifie la couverture des relevés avant de proposer un essai ciblé. L’enquêteur compare la fréquence des saccades selon la charge du GPU. Les anciens journaux restent consultables et les essais exploratoires restent accessibles quand la charge est indéterminée. Les seuils et les contrôles sont décrits dans [PERFORMANCE.md](PERFORMANCE.md).

Le Labo sépare les alertes de température et les limites CPU. Le comparatif Cyberpunk couvre la puissance de la carte entière, la fréquence et les saccades avec et sans bandeau. La limite AMD affichée est un réglage lu en fin de suivi. Une preuve de limitation effective demande un indicateur supplémentaire du pilote. Le démarrage en arrière-plan signale les erreurs de profil. Restent à mesurer la RAM de longue durée, la fluidité au premier plan et le coût du bandeau sur un parcours strictement reproductible.

La progression automatique de l’histoire est conservée sur [une branche dédiée](https://github.com/wadoud4688-sketch/AstraHub/tree/codex/story-progress) pour une version ultérieure.

## 2.29 • Labo

La 2.28.1 est [publiée](https://github.com/wadoud4688-sketch/AstraHub/releases/tag/v2.28.1). Les essais Latency restent sur leur branche dédiée. Reprendre le test prolongé de navigation en fin de 2.29.

Le Labo compare les essais, signale les gains insuffisants et restaure le réglage précédent en cas de régression. L’utilisateur choisit les essais.

- [x] Conserver les mesures et la raison du verdict lors d’une restauration différée. Permettre une nouvelle tentative depuis la fiche du jeu.
- [x] Dater les exclusions à la minute, ignorer les doublons et conserver les 12 dernières raisons par essai.
- [ ] Reprendre le parcours complet sur une vraie partie avec le chantier Labo de la 3.0.

### À voir

- [ ] Labo automatique et sélection dynamique des profils. Les modes normal et canapé proposent déjà des profils. Conserver cette idée pour une réévaluation ultérieure, hors du périmètre de la 2.29.

### Fin de 2.29 • Animations et interactions

- [x] Harmoniser les dialogues, la fenêtre des réglages de jeu, les notifications internes et la carte de fin de partie. Vérifier le remplacement des messages et le rendu sans animation.
- [x] Intégrer le correctif de Claude pour les applications fermées pendant Super Boost adaptatif. Vérifier les identifiants réutilisés et le départ du dernier participant.
- [ ] Poursuivre la vérification des interactions page par page, y compris les interrupteurs.
- [x] Prototyper un survol inspiré du Liquid Glass sur les boutons, onglets, interrupteurs, menu latéral, lignes de bibliothèque et cartes sans jaquette. Conserver le reflet existant des jaquettes 3D.
- [x] Vérifier les contrastes de base, les repères de focus et le rendu statique des interactions sur les 21 combinaisons de thèmes.
- [x] Comparer les présentations du survol à 280 Hz et vérifier l’arrêt au repos sur le banc WPF. Voir [les mesures](PERFORMANCE.md).
- [x] Comparer avec le compteur AMD ADLX. La charge globale est mesurable, le coût GPU du processus reste indéterminé.

## 2.30 • Trois chantiers en parallèle

Le [guide de reprise](COLLABORATION.md) relie les trois dossiers de suivi. Chaque dossier distingue le travail vérifié des prochaines étapes.

- [x] [Immersion](2.30/03-immersion/README.md) • Décor par jeu et bandeau interactif aux couleurs de la jaquette.
- [x] [Réseau](2.30/07-reseau/README.md) • Suivi volontaire avec courbes box et Internet et repères des réponses manquantes.
- [x] [Mods 2.0](2.30/09-mods/README.md) • Profils ordonnés, aperçu des conflits, historique et protection des fichiers modifiés.
- [ ] Valider les trois parcours sur de vraies sessions et étendre les fonctions selon les retours.

## 3.0 • Optimisation adaptative et expérience premium

Reprendre et finaliser le Labo, notamment les recommandations personnalisées par jeu et par configuration et leur validation en partie.

Réserver Latency intelligent V13 à la 3.0. Comparer aux V11 et V12 dans les mêmes scènes et en combat, vérifier les pertes de FPS sur 5 et 30 secondes (plafond de 3 %), la compatibilité des pilotes et la restauration après interruption avant toute intégration.

Adapter les recommandations au matériel et aux jeux. Unifier les pages, améliorer la lisibilité des données techniques, la personnalisation et la navigation à la manette. Vérifier la fluidité sur écran à haute fréquence et le temps d’ouverture des onglets.
