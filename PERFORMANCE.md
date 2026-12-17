# AstraHub Windows • audit de performance 2.26

Base étudiée, 2.25. Les fréquences ci-dessous sont celles du code. Elles ne permettent pas de déduire un gain de FPS ou une consommation sur un PC de jeu.

## Travail suspendu ou différé

| Composant | Comportement observé en 2.25 | Modification proposée |
|---|---|---|
| GameStats | Réveil toutes les 500 ms même sans demande, avec construction de la liste des parties | Arrêt après le premier constat d’inactivité. Réveil lors d’une partie, d’une demande de mesures ou d’un changement de réglage |
| EmuWatcher | Détection après 15 s puis toutes les 15 min et après modification des dossiers | Report du démarrage des analyses automatiques si une partie est détectée. Regroupement des demandes, priorité à la plus complète |
| SystemMonitor et DiskMonitor | Première lecture possible avant la construction de la fenêtre | Minuteries initialement arrêtées, activation selon la visibilité réelle |

L’affichage en jeu, SmartCap et les tests précis conservent leurs demandes de mesures indépendantes. Le report des analyses ne coupe pas une analyse déjà démarrée. Quand le journal est désactivé, un jeu lancé hors d’AstraHub peut échapper à la détection.

## Mesures reproductibles

Le contrôle Windows vérifie que le compteur de GameStats reste stable pendant trois secondes sans partie ni client. Les chiffres de mémoire et de CPU concernent le processus de contrôle, avec les ressources WPF chargées. Ils ne représentent pas une session complète d’AstraHub.

Pour comparer les versions sur une machine de jeu, conserver la même bibliothèque, le même pilote et les mêmes options. Répéter trois fois chaque scénario après une minute de stabilisation.

1. Mesurer cinq minutes sur le tableau de bord, puis cinq minutes dans la zone de notification.
2. Relancer la même scène de jeu, une fois avec les mesures désactivées et une fois avec l’affichage en jeu. Vérifier la réactivation après Alt+Tab.
3. Relever le temps processeur du processus, sa mémoire privée et résidente, l’activité GPU par moteur, les temps de trame et les 1 % low. Comparer les médianes et la dispersion.
4. Ajouter une ROM pendant la partie. Vérifier que la recherche différée se termine après la fermeture du jeu et qu’une seule notification est émise.
5. Contrôler les objets conservés après vingt ouvertures et fermetures de la bibliothèque, du tableau de bord et de la vue des émulateurs.

## Points à mesurer ensuite

- Coût de la lecture de la catégorie GPU Engine et des capteurs de puissance avec le tableau de bord sur un second écran.
- Temps de décodage et mémoire des jaquettes sur une grande bibliothèque.
- Activité de PictureService avec le profil automatique et de PlayTracker pour les jeux lancés hors d’AstraHub.
