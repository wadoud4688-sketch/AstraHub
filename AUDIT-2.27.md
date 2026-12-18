# AstraHub 2.27 • audit de non-régression

Périmètre du code Windows depuis la candidate 2.26 `efbd0cc`. Les mesures de consommation et les conditions des comparaisons figurent dans [PERFORMANCE.md](PERFORMANCE.md).

## Journal et capteurs

Le parcours normal de fermeture appelle une fois `Play.Dispose`. Le test de robustesse appelle volontairement deux fois cette méthode, puis tente de réactiver le journal. Il simule une partie admissible de deux minutes dans un répertoire temporaire, sans lancer de jeu. Avant correction, le rappel de fin s’exécutait deux fois et le fichier de test contenait deux entrées. Après correction, le rappel s’exécute une fois et la relecture retrouve une seule partie. La pause du journal pendant une partie conserve la surveillance nécessaire à sa clôture. L’arrêt définitif libère les parties actives et interdit le réarmement du minuteur.

Les contrôles Windows couvrent également 50 changements du journal, les limites de fraîcheur du relevé de puissance et le changement de nom d’un processus. La mesure sur Cyberpunk de la première étape précède le correctif de double arrêt.

## Interface

Le parcours local vérifie le cache avec 80 copies, la disparition et le remplacement de fichiers, la pause et la reprise de la vitrine, les reflets différés et 20 cycles de retrait des fiches et jaquettes. Le test de chargement traite 2 000 jeux. Les essais à 280 Hz ne montrent pas de gain de fluidité au premier plan. Le 95e centile proche de 20 ms reste à examiner sur des transitions longues et en navigation réelle.

## Suite des essais locaux

Les nouveaux contrôles couvrent la grille et la liste de 2 000 jeux, le dernier élément, le redimensionnement, la suppression et le réajout, la recherche vide, la restauration du défilement, le seuil à 280 Hz et la réutilisation de la surface du bandeau. Les [mesures comparatives](PERFORMANCE.md) isolent un défaut du limiteur de la vitrine. Quelques intervalles longs subsistent pendant les changements de page.

## Limites

Les contrôles automatisés ne couvrent pas toutes les configurations matérielles, les pilotes ou les scénarios de jeu. Le test de migration des installeurs concerne exclusivement les révisions 2.25 et 2.26 épinglées dans le workflow. La branche 2.27 conserve les métadonnées 2.26 en attendant la préparation de sa propre candidate.
