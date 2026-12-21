# Diagnostic réseau en jeu • 2.30

[Consignes de reprise](../../COLLABORATION.md)

Mesurer le temps de réponse, les variations et les sondes sans réponse. Distinguer une sonde réseau d’une mesure du serveur du jeu. Documenter les données manquantes. Aucun changement de pilote, de registre ou de pare-feu.

Points d’entrée possibles : NetworkService, NetworkView, PlayTracker et JournalView. Tester les délais irréguliers, les interruptions et la fin de session.

Suite envisagée selon validation : chronologie des incidents et comparaison des connexions.

## État

Premier lot livré dans Connexion. Suivi volontaire pendant 30 minutes maximum, une sonde toutes les deux secondes vers la passerelle initiale et 1.1.1.1. Le jeu est identifié via le journal. Le début de partie réinitialise les valeurs et la fin arrête le suivi. Sans jeu détecté, le suivi reste manuel. Dernier bilan en mémoire uniquement. La gigue moyenne exclut les intervalles traversant une interruption.

Le graphique garde jusqu’à 901 paires de sondes en mémoire. Chaque point représente une paire, à cadence nominale de deux secondes. Le survol donne l’heure et les deux valeurs. Une réponse manquante interrompt sa courbe et place un repère rouge. Les valeurs sont réinitialisées avec le bilan.

Tests Windows `--network-session` sur données synthétiques, `--experience-images` avec pic et trous, et `--network-loopback` sur le PC hôte réussis. Le contrôle volontaire `--live-network <PID>` utilise le processus choisi pour borner le test, sonde la passerelle et 1.1.1.1 et rend le graphique à chaque paire. Deux séries de 30 paires avec un jeu ouvert ont reçu toutes les réponses. La seconde a aussi rendu la page Connexion à 820 et 1140 px. La sonde renvoie des millisecondes entières. Le suivi indique désormais « < 1 ms » pour une réponse à zéro et distingue les réponses absentes.

Les boutons de période affichent la session ou la dernière minute. Le 95e percentile est calculé séparément pour chaque cible sur les réponses de la période visible, avec un minimum de 20 réponses. Le résumé reste celui de la session entière.

Le contrôle `--live-network-long <PID>` a réalisé 90 paires de sondes en trois minutes, jeu au premier plan sur les 90 relevés. Ce contrôle ne confirme ni la présence en combat ni la latence du serveur de jeu. La détection automatique du jeu reste testée par simulation. Restent le changement d’adaptateur et la distinction entre blocage ICMP et connexion perturbée.
