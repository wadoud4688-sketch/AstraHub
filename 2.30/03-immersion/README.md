# Bibliothèque immersive • 2.30

[Consignes de reprise](../../COLLABORATION.md)

Commencer par une ambiance visuelle propre au jeu sélectionné, construite à partir de sa jaquette locale. Garder les textes lisibles, un repli sans image et la navigation clavier. Éviter toute animation permanente en arrière-plan.

Points d’entrée possibles : LibraryView, GameView, HomeTop et les contrôles de jaquette. Tester les trois modes d’apparence et la bibliothèque de 2 000 jeux.

Suite envisagée selon validation : panoramas personnalisés, collections et accueil personnalisable.

## État

Premier lot livré. « Personnaliser le décor » dans la fiche du jeu choisit un JPEG ou PNG horizontal. Seul le chemin est conservé dans la bibliothèque. La fiche, l’accueil, le journal et les mods utilisent cette image au prochain chargement, puis le décor automatique si elle manque. La jaquette reste indépendante.

Le troisième bouton de présentation active la vue immersive. La sélection suit le survol, le focus et les flèches du bandeau. La teinte vient de la jaquette ou du panorama, avec repli sur le thème. Le bandeau libère ses images à la sortie.

Tests Windows `--panorama` et `--experience-images` sur images synthétiques. Le contrôle `--live-library <library.json>` lit le profil sans le sauvegarder et compare son empreinte avant et après. Sur une bibliothèque réelle de 17 entrées, les rendus WPF à 820 et 1140 px ont chargé 15 jaquettes et 12 panoramas. Les deux autres entrées utilisent des icônes. Les couleurs peu saturées sont reprises avec un dégradé discret après essai du panorama. 14 jaquettes donnent une teinte et une conserve le thème. Le gris neutre reste neutre.

Le bandeau affiche le rang du jeu dans la sélection filtrée. Les flèches gauche et droite fonctionnent quand le bandeau a le focus. Jouer appelle le lanceur existant et se désactive pendant le lancement et quand le jeu est en cours. Les contrôles couvrent le compteur, le changement de sélection et les états du bouton, sans lancer un jeu depuis le profil personnel.

Le survol attend 65 ms sur la même carte. Quitter la carte annule la sélection en attente. La navigation directe démarre le chargement immédiatement. Le décor reste visible pendant le chargement puis disparaît en fondu sur 165 ms. Le mode statique conserve le remplacement sans animation. Voir [les mesures et les limites](../../PERFORMANCE.md).

Le survol des jaquettes 3D de la bibliothèque et des jeux récents suit désormais la cadence disponible sur le moniteur accéléré. Le retour à plat dure au plus 260 ms de temps d’animation. La vue en liste soulève seulement la miniature. La grille révèle le bouton et la légende au survol ou au focus clavier. Le mode canapé garde son propre réglage.

Le banc Windows `--interaction-bench` anime un exemple de jaquette avec une trajectoire synthétique puis mesure le repos. Il contrôle aussi l’appui du bouton et la position finale de la légende. Il reste à juger le comportement en utilisation prolongée. Les dessins du verre et le brouillon de Claude restent séparés de la logique de mouvement.
