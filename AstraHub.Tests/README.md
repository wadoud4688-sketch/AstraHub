# Vérifier la restauration

Depuis la racine du dépôt avec le SDK .NET 10, lancer `dotnet test AstraHub.Tests/AstraHub.Tests.csproj -c Release`. Sous Windows, compiler aussi avec `dotnet build AstraHub/AstraHub.csproj -c Release`.

Les tests xUnit compilent les fichiers de production du stockage, du Super Boost, des mods et des sauvegardes. Ils utilisent des dossiers temporaires, un pilote AMD simulé et des options qui désactivent les appels système. Les tests sont séquentiels car ils partagent les adaptateurs de test. L’application WPF est compilée séparément pour vérifier son intégration.

## Validation avant diffusion Windows

1. Utiliser un compte de test et des copies de jeux. Comparer les réglages avant et après Super Boost avec et sans élévation.
2. Sur un PC AMD compatible, relever la limite de puissance initiale. Vérifier le retour à cette valeur après désactivation, fermeture et reprise après interruption. Ne pas débrancher le matériel.
3. Vérifier les libellés sur l’accueil, dans Super Boost et dans la zone de notification, puis le bouton Réessayer après une restauration incomplète.
4. Restaurer une archive antérieure à cette modification, puis une nouvelle archive. Vérifier la progression, la copie de sécurité et les fichiers de mods.
5. Mesurer la durée des sauvegardes sur de gros dossiers. Le calcul SHA-256 ajoute une lecture des fichiers.

Les contrôles automatiques ne prouvent pas le comportement du pilote réel, du registre ou des services Windows.

Sous Windows, le test de reprise utilise une sous-clé temporaire unique de HKCU et la supprime après vérification. Il est ignoré sur Linux. La commande `dotnet run --project AstraHub.WindowsChecks -c Release` vérifie le rendu WPF hors écran de Super Boost à deux dimensions sans appliquer de réglages.
