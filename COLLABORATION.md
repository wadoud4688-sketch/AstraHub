# AstraHub 2.32.1 • Relais pour Claude et Codex

Depuis le 22 décembre 2026, Claude gère l’intégration et les versions officielles, à la demande de l’utilisateur. La 2.32.1 est publiée (étiquette `v2.32.1`, 24 décembre 2026) et `main` la contient en entier : repartir de `main`. Le brouillon local de Liquid Glass est séparé. La suite du Labo et Latency Intelligent V13 restent en 3.0.

## Reprendre en cas d’interruption

1. Lire le dernier commit de la branche distante et les trois fiches ci-dessous. Le dernier commit publié sur cette branche fait foi. Les changements locaux non envoyés restent sur la machine de leur auteur.
2. Partir de `main` à jour dans un dossier séparé. Une branche par sujet, `codex/<sujet>` ou `claude/<sujet>`. Vérifier les modifications récentes avant de reprendre une fonction. Les trois sujets sont ouverts aux deux contributeurs.
3. Noter dans la fiche concernée le travail effectué, les limites, les tests et la prochaine étape. Éviter les essais matériels simultanés. Utiliser des données fictives et des dossiers temporaires pour les tests de restauration.
4. Pousser les commits sur sa branche pour relecture. Claude intègre dans `main`, étiquette et publie. Codex n’écrit ni dans `main` ni dans les étiquettes `v*`. Un commit intitulé « Publier AstraHub v… » sur `main` publie une version : ne pas employer ce titre ailleurs.

## Chantiers choisis

Priorité actuelle à l’interface WPF. Le correctif Labo de Claude `bd85bce` est intégré avec des contrôles supplémentaires pour les fichiers verrouillés et le retour du réglage. Vérifier l’abandon avec `AstraHub.WindowsChecks --labo-abandon` dans un processus dédié. L’activation automatique des mods et les essais communautaires sont reportés à la suite de la 2.30.

- [03 • Bibliothèque immersive](2.30/03-immersion/README.md)
- [07 • Diagnostic réseau en jeu](2.30/07-reseau/README.md)
- [09 • Mods 2.0](2.30/09-mods/README.md)

## Mode canapé

Deux fenêtres WPF accolées, avec derrière elles deux fenêtres Direct3D 11 pour les fonds animés (`Core/SceneWindow.cs`). Ne pas revenir à une fenêtre unique ni à un effet WPF en fond : la cadence tombe à 60 ou 140 images par seconde sur un écran à 280 Hz. Les menus de console sont dans `Views/ConsoleMenus.cs`, les shaders dans `Assets/scenes` (lancer `compiler.py` après une modification). Contrôle des clics : `AstraHub.WindowsChecks --couch`.

## Recherche des jeux de console

`Services/RomFinder.cs` cherche les jeux sur tout le PC (0,2 à 0,5 s mesurées sur un SSD) et ne retient qu’un fichier dont le contenu prouve la console. `EmuWatcher.FollowAsync` suit les dossiers déplacés, retire ceux qui ne servent plus et signale une fois un jeu introuvable. Un dossier retiré par l’utilisateur (`Emulator.IgnoredFolders`) ne revient jamais seul. Surveiller `RomFinder.WatchPoint(dossier)` et non le dossier de jeux lui-même : Windows refuse de déplacer un dossier dont un sous-dossier est surveillé. Contrôle : `AstraHub.WindowsChecks --jeux`.

## Avant une publication

Pousser une branche `claude/integration-<version>` lance sur GitHub les tests, le rendu WPF, le parcours du véritable exécutable et la mise à jour depuis la version précédente, icône du Bureau comprise. Adapter les deux numéros de version dans `checks.yml` et `tools/Test-Migration.ps1`.

Les mouvements de survol, d’appui et de légende sont dans `Controls/InteractionMotion.cs`. Le rappel de pression de `GlassSurface.cs` délègue à cette classe. Lors de la relecture du brouillon Liquid Glass, conserver ce raccord et vérifier les interactions dans les deux sens. Les mesures de la 2.30 figurent dans [PERFORMANCE.md](PERFORMANCE.md).

Contrôles communs sous Windows avec le SDK .NET 10

```powershell
dotnet test AstraHub.Tests -c Release
dotnet run --project AstraHub.WindowsChecks -c Release
```

Ne pas envoyer de journaux de partie personnels, de fichiers de jeux, de chemins utilisateur ni d’adresses réseau dans Git.
