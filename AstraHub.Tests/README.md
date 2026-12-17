# Vérifier la restauration

Depuis la racine du dépôt avec le SDK .NET 10, lancer `dotnet test AstraHub.Tests/AstraHub.Tests.csproj -c Release`. Sous Windows, compiler aussi avec `dotnet build AstraHub/AstraHub.csproj -c Release`.

Les tests xUnit compilent les fichiers de production du stockage, du Super Boost, des mods et des sauvegardes. Ils utilisent des dossiers temporaires, un pilote AMD simulé et des options qui désactivent les appels système. Les tests sont séquentiels car ils partagent les adaptateurs de test. L’application WPF est compilée séparément pour vérifier son intégration.

## Interruption du processus

La commande `dotnet test AstraHub.Tests -c Release --filter "FullyQualifiedName~AbruptExit"` lance trois fois le programme de test dans un dossier temporaire. Le parent attend que le processus enfant lui transmette la valeur du pilote simulé puis arrête uniquement cet enfant. Les trois points d’arrêt sont la première écriture avant confirmation, le boost actif et l’écriture de restauration avant confirmation.

Le parent recrée le service à partir du journal de production et de la valeur simulée. Il vérifie la priorité de la restauration en attente sur l’option « garder actif », la valeur d’origine, la suppression du journal et l’absence de reprise au démarrage suivant. Le test utilise un pilote fictif et ne reproduit pas une perte physique d’alimentation du disque.

Deux contrôles complémentaires couvrent un fichier temporaire tronqué à côté du journal valide et une restauration partielle dans une clé Windows temporaire. Le contrôle Windows vérifie aussi le type de la valeur restaurée.

## Validation avant diffusion Windows

1. Utiliser un compte de test et des copies de jeux. Comparer les réglages avant et après Super Boost avec et sans élévation.
2. Sur un PC AMD compatible, relever la limite de puissance initiale. Vérifier le retour à cette valeur après désactivation, fermeture et reprise après interruption. Ne pas débrancher le matériel.
3. Vérifier les libellés sur l’accueil, dans Super Boost et dans la zone de notification, puis le bouton Réessayer après une restauration incomplète.
4. Restaurer une archive antérieure à cette modification, puis une nouvelle archive. Vérifier la progression, la copie de sécurité et les fichiers de mods.
5. Mesurer la durée des sauvegardes sur de gros dossiers. Le calcul SHA-256 ajoute une lecture des fichiers.

Les contrôles automatiques ne prouvent pas le comportement du pilote réel, du registre ou des services Windows.

Sous Windows, le test de reprise utilise une sous-clé temporaire unique de HKCU et la supprime après vérification. Il est ignoré sur Linux. La commande `dotnet run --project AstraHub.WindowsChecks -c Release` vérifie le rendu WPF hors écran de Super Boost à deux dimensions sans appliquer de réglages.
