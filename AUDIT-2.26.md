# AstraHub 2.26 — audit avant publication

Contrôle local du 18 décembre 2026 sur Windows x64, branche `perf/gaming-idle`, base `fb01e0f`. Comparaison avec `v2.25`. Les numéros de version restent en 2.25 jusqu’à la préparation de la publication.

## Corrections et contrôles

- **Profils.** Une erreur de lecture pouvait conduire à enregistrer des valeurs par défaut. Le démarrage vérifie les réglages et la bibliothèque avant de les enregistrer. Un fichier absent reste accepté. Un fichier illisible interrompt le lancement avec le code 2, un diagnostic et, en mode interactif, un message. La récupération des services attend alors un démarrage avec un profil lisible.
- **Bibliothèque.** Le test WPF a reproduit la disparition d’un jeu après masquage, recherche et changement de page. Les rafraîchissements synchronisent maintenant le tri et les filtres. Le retour sur une liste inchangée conserve les cartes.
- **Suivi FPS.** Un rappel de minuterie en attente pouvait accéder à une trace libérée. L’arrêt est synchronisé avec les relevés. Le rapport reste accessible à la clôture du journal de jeu. Le test répète 50 fois le démarrage et l’arrêt sans jeu.
- **Contrôle automatisé.** Lecture explicite du journal en UTF-8. Cinq lancements en arrière-plan vérifient le code de sortie et les empreintes des deux fichiers après réglages tronqués, Boost nul, jeu nul, doublon ou bibliothèque verrouillée.

## Résultats sur le PC

31 tests réussis, y compris les interruptions de processus et la restauration sur fichiers temporaires. Compilation Release sans avertissement. Contrôles WPF réussis, dont le rendu de Super Boost à deux tailles, 2 000 jeux, le retour de veille et 20 cycles sans fiche ni jaquette retenue. Les deux fichiers du profil installé ont été chargés en lecture seule et leurs empreintes sont restées identiques.

L’exécutable autonome testé utilise un répertoire et des signaux interprocessus isolés. La mise à jour des extensions et l’enregistrement du pont navigateur sont désactivés dans cette copie. Les 80 jeux et leurs images sont synthétiques. Le binaire standard et son installeur Inno Setup ont aussi été compilés sans les installer.

| Parcours | Observation |
|---|---|
| Accueil accessible via UI Automation | 1 004 ms au premier essai, puis 664 et 644 ms |
| 12 cycles Jeux, Performances, Accueil | 36 sélections, puis 15 sélections rapides et panneau d’alimentation validés |
| Fenêtre réduite après navigation | 245 à 247,7 Mio résidents, 160,2 à 164,1 Mio privés, 0 à 0,08 % CPU sur trois intervalles de 5 s |
| Moteur lancé seul | 97,8 Mio résidents, 35,1 Mio privés |
| Retour en zone de notification après affichage | 219,5 puis 231,3 Mio résidents |
| Autres parcours | Rendu logiciel persistant puis désactivé, double lancement, fermeture avec et sans fenêtre, nouvelle analyse et 80 jeux conservés |

Ces relevés courts ne garantissent ni un démarrage sous 750 ms ni un plafond de 100 Mio après affichage. La première ouverture de Jeux a pris 832 ms avec les jaquettes synthétiques.

## Cyberpunk 2077 — 18 décembre 2026

Partie en ville, caméra fixe, Radeon RX 7900 XT, pilote Windows 32.0.32031.5009 et écran 280 Hz. La configuration enregistrée indique FSR 3 avec génération d’images. PresentMon fourni par AMD a enregistré les présentations DXGI du jeu dans les six passages. Chaque capture dure 16 secondes, dont 14 conservées après retrait de la première et de la dernière seconde. Le 1 % low suit la convention de l’overlay, soit 1 000 divisé par le 99e centile des intervalles en millisecondes.

| Passage | Images | FPS | 1 % low | 1 % low des changements d’affichage détectés |
|---|---:|---:|---:|---:|
| Sans AstraHub | 1 339 | 95,63 | 86,67 | 66,23 |
| Suivi et overlay | 1 333 | 95,22 | 88,05 | 68,79 |
| Suivi seul | 1 314 | 93,87 | 85,26 | 77,61 |
| Suivi seul | 1 340 | 95,75 | 87,53 | 80,98 |
| Suivi et overlay | 1 312 | 93,71 | 84,84 | 77,59 |
| Sans AstraHub | 1 321 | 94,39 | 86,07 | 78,10 |

Le suivi et l’overlay WPF ont tourné sans élévation grâce aux permissions ETW du compte. Capteurs AMD en lecture seule, GPU à 100 % et 56 °C pendant les fenêtres retenues avec suivi. Le premier essai interrompu par le démarrage de l’interface complète est exclu. Les six passages utilisent un programme de test sans démarrage des autres services.

Écart moyen avec suivi et overlay par rapport au jeu seul de −0,55 FPS, inférieur à la variation entre les deux références. Deux passages par configuration ne suffisent pas à établir un coût stable. Les changements d’affichage relevés par PresentMon ne permettent pas de compter indépendamment toutes les images interpolées. Le coût de l’application complète, les déplacements, les combats et les longues sessions restent à contrôler.

Limite de la référence « sans AstraHub » : le processus du premier essai interrompu était encore présent pendant les six passages, sans fenêtre et après arrêt du suivi et fermeture des services consignés dans son journal. Il a été terminé après les mesures. Refaire une série sans ce processus pour confirmer le coût absolu.

## Avant diffusion

Vérifier sur une installation de test la migration depuis 2.25, le démarrage automatique, les permissions et la désinstallation. Mesurer une partie prolongée avec overlay, cadence réelle sur écran 280 Hz, pilotes AMD et restauration des réglages système. Les tests de crash emploient des services simulés pour les opérations sensibles. Les intégrations navigateur et les cas nécessitant une élévation restent à valider séparément.
