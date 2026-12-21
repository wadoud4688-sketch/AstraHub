# Diagnostic réseau en jeu • 2.30

[Consignes de reprise](../../COLLABORATION.md)

Mesurer le temps de réponse, les variations et les sondes sans réponse. Distinguer une sonde réseau d’une mesure du serveur du jeu. Documenter les données manquantes. Aucun changement de pilote, de registre ou de pare-feu.

Points d’entrée possibles : NetworkService, NetworkView, PlayTracker et JournalView. Tester les délais irréguliers, les interruptions et la fin de session.

Suite envisagée selon validation : chronologie des incidents et comparaison des connexions.

## État

Premier lot livré dans Connexion. Suivi volontaire pendant 30 minutes maximum, une sonde toutes les deux secondes vers la passerelle initiale et 1.1.1.1. Le jeu est identifié via le journal. Le début de partie réinitialise les valeurs et la fin arrête le suivi. Sans jeu détecté, le suivi reste manuel. Dernier bilan en mémoire uniquement. La gigue moyenne exclut les intervalles traversant une interruption.

Le graphique garde jusqu’à 901 paires de sondes en mémoire. Chaque point représente une paire, à cadence nominale de deux secondes. Le survol donne l’heure et les deux valeurs. Une réponse manquante interrompt sa courbe et place un repère rouge. Les valeurs sont réinitialisées avec le bilan.

Tests Windows `--network-session` sur données synthétiques, `--experience-images` avec pic et trous, et `--network-loopback` sur le PC hôte réussis. Restent la session réelle en jeu, le changement d’adaptateur et la distinction entre blocage ICMP et connexion perturbée.
