# AstraHub 2.30 • Relais pour Claude et Codex

Développement sur `codex/experience-v230`, issu du commit 2.29 `2adf158`. La 2.29 reste à valider. Le brouillon local de Liquid Glass est séparé. La suite du Labo et Latency Intelligent V13 restent en 3.0.

## Reprendre en cas d’interruption

1. Lire le dernier commit de la branche distante et les trois fiches ci-dessous. Le dernier commit publié sur cette branche fait foi. Les changements locaux non envoyés restent sur la machine de leur auteur.
2. Partir de cette branche dans un dossier séparé. Pour Claude, créer une branche `claude/<sujet>`. Vérifier les modifications récentes avant de reprendre une fonction. Les trois sujets sont ouverts aux deux contributeurs.
3. Noter dans la fiche concernée le travail effectué, les limites, les tests et la prochaine étape. Éviter les essais matériels simultanés. Utiliser des données fictives et des dossiers temporaires pour les tests de restauration.
4. Pousser les commits sur sa branche pour relecture. Codex gère l’intégration et les versions officielles. Aucune publication de version depuis cette branche.

## Chantiers choisis

Priorité actuelle à l’interface WPF. Le correctif Labo de Claude `bd85bce` est intégré avec des contrôles supplémentaires pour les fichiers verrouillés et le retour du réglage. Vérifier l’abandon avec `AstraHub.WindowsChecks --labo-abandon` dans un processus dédié. L’activation automatique des mods et les essais communautaires sont reportés à la suite de la 2.30.

- [03 • Bibliothèque immersive](2.30/03-immersion/README.md)
- [07 • Diagnostic réseau en jeu](2.30/07-reseau/README.md)
- [09 • Mods 2.0](2.30/09-mods/README.md)

Les mouvements de survol, d’appui et de légende sont dans `Controls/InteractionMotion.cs`. Le rappel de pression de `GlassSurface.cs` délègue à cette classe. Lors de la relecture du brouillon Liquid Glass, conserver ce raccord et vérifier les interactions dans les deux sens. Les mesures de la 2.30 figurent dans [PERFORMANCE.md](PERFORMANCE.md).

Contrôles communs sous Windows avec le SDK .NET 10

```powershell
dotnet test AstraHub.Tests -c Release
dotnet run --project AstraHub.WindowsChecks -c Release
```

Ne pas envoyer de journaux de partie personnels, de fichiers de jeux, de chemins utilisateur ni d’adresses réseau dans Git.
