# Bibliothèque immersive • 2.30

[Consignes de reprise](../../COLLABORATION.md)

Commencer par une ambiance visuelle propre au jeu sélectionné, construite à partir de sa jaquette locale. Garder les textes lisibles, un repli sans image et la navigation clavier. Éviter toute animation permanente en arrière-plan.

Points d’entrée possibles : LibraryView, GameView, HomeTop et les contrôles de jaquette. Tester les trois modes d’apparence et la bibliothèque de 2 000 jeux.

Suite envisagée selon validation : panoramas personnalisés, collections et accueil personnalisable.

## État

Premier lot livré. « Personnaliser le décor » dans la fiche du jeu choisit un JPEG ou PNG horizontal. Seul le chemin est conservé dans la bibliothèque. La fiche, l’accueil, le journal et les mods utilisent cette image au prochain chargement, puis le décor automatique si elle manque. La jaquette reste indépendante.

Le troisième bouton de présentation active la vue immersive. La sélection suit le survol, le focus et les flèches du bandeau. La teinte vient de la jaquette ou du panorama, avec repli sur le thème. Le bandeau libère ses images à la sortie.

Tests Windows `--panorama` et `--experience-images` sur images synthétiques, dont sélection rapide et rendu à 820 et 1140 px. Reste à vérifier sur bibliothèque personnelle. Ne pas modifier le Liquid Glass dans ce lot.
