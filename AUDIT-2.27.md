# AstraHub 2.27 • audit de non-régression

Périmètre du code Windows depuis la candidate 2.26 `efbd0cc`. Les mesures de consommation et les conditions des comparaisons figurent dans [PERFORMANCE.md](PERFORMANCE.md).

## Journal et capteurs

Le parcours normal de fermeture appelle une fois `Play.Dispose`. Le test de robustesse appelle volontairement deux fois cette méthode, puis tente de réactiver le journal. Il simule une partie admissible de deux minutes dans un répertoire temporaire, sans lancer de jeu. Avant correction, le rappel de fin s’exécutait deux fois et le fichier de test contenait deux entrées. Après correction, le rappel s’exécute une fois et la relecture retrouve une seule partie. La pause du journal pendant une partie conserve la surveillance nécessaire à sa clôture. L’arrêt définitif libère les parties actives et interdit le réarmement du minuteur.

Les contrôles Windows couvrent également 50 changements du journal, les limites de fraîcheur du relevé de puissance et le changement de nom d’un processus. La mesure sur Cyberpunk de la première étape précède le correctif de double arrêt.

## Interface

Le parcours local vérifie le cache avec 80 copies, la disparition et le remplacement de fichiers, la pause et la reprise de la vitrine, les reflets différés et 20 cycles de retrait des fiches et jaquettes. Le test de chargement traite 2 000 jeux. Les essais à 280 Hz ne montrent pas de gain de fluidité au premier plan. Le 95e centile proche de 20 ms reste à examiner sur des transitions longues et en navigation réelle.

## Suite des essais locaux

Les nouveaux contrôles couvrent la grille et la liste de 2 000 jeux, le dernier élément, le redimensionnement, la suppression et le réajout, la recherche vide, la restauration du défilement, le seuil à 280 Hz et la réutilisation de la surface du bandeau. Les [mesures comparatives](PERFORMANCE.md) isolent un défaut du limiteur de la vitrine. Quelques intervalles longs subsistent pendant les changements de page.

## Candidate 2.27

Les [contrôles du commit `934178f`](https://github.com/wadoud4688-sketch/AstraHub/actions/runs/50394968532) ont réussi sous Linux et Windows, y compris le parcours de l’exécutable et la migration de la 2.26 vers la 2.27 sur une machine Windows jetable. Les 31 tests locaux et les contrôles WPF passent également.

Sur le PC de jeu, une copie isolée a reconnu le processus de Path of Exile 2 au premier plan. Après environ 70 secondes de suivi, deux appels de fermeture du journal ont produit un seul rappel de fin et une seule session à la relecture. Le jeu est resté ouvert. Ce contrôle couvre l’arrêt du suivi en cours de partie.

Les [mesures de la candidate](PERFORMANCE.md) détaillent le coût du bandeau seul, les temps de trame en jeu et les transitions à 280 Hz.

## Limites

Les contrôles automatisés ne couvrent pas toutes les configurations matérielles, les pilotes ou les scénarios de jeu. Les transitions hors écran présentent encore quelques intervalles longs. Le coût du bandeau sur les 1 % low reste à isoler sur une scène reproductible. La migration locale du profil réel et la publication ne font pas partie de cette validation.
