# AstraHub 2.28 • audit de non-régression

## Contrôles locaux

- Compilation Release sans avertissement, version produit 2.28, 44 tests .NET réussis. Vérifications WPF des deux modes de Super Boost à 1080 × 720 et 1440 × 900, bibliothèque, navigation, abonnements et animations.
- Relecture locale du journal précédent sur sept fiches, dont cinq références sans couverture suffisante pour une recommandation GPU. Aucune modification du profil nécessaire.
- Quarante relevés VRAM, RAM et volume hors jeu. Les comparaisons Cyberpunk, la validation directe du mode adaptatif et les limites des mesures figurent dans [PERFORMANCE.md](PERFORMANCE.md).

## Points corrigés et limites

La capacité vidéo correspond à la carte identifiée. Une configuration ambiguë ne produit pas de diagnostic VRAM. Le disque suivi correspond au volume de l’exécutable, qui peut différer du volume des données. Une faible quantité de RAM disponible ou des défauts de page isolés ne prouvent pas un recours au fichier d’échange.

Les contrôles synthétiques couvrent les cartes de capacités différentes, les processus aux identifiants proches, les compteurs absents, les volumes secondaires, les témoins insuffisants et la conservation des données après fusion. La validation physique locale porte sur une configuration AMD. Les seuils de diagnostic et les gains du boost restent à vérifier sur d’autres PC.

## Contrôles de distribution

Les [vérifications de la candidate d2d6f63](https://github.com/wadoud4688-sketch/AstraHub/actions/runs/50551784133) ont réussi sous Windows et Linux. La migration a contrôlé six fichiers par version, la relance et la fermeture de chaque version ainsi que la conservation du profil après désinstallation.

La vérification Windows hébergée installe la version publiée 2.27, met à niveau le profil fictif vers la 2.28 puis désinstalle le logiciel. Elle contrôle les versions, les fichiers, les permissions et la conservation du profil. Le flux de publication teste également le véritable exécutable autonome avant de distribuer les fichiers.
