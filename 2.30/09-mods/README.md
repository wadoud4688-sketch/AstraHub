# Mods 2.0 • 2.30

[Consignes de reprise](../../COLLABORATION.md)

Commencer par les conflits de fichiers, la protection des originaux et la visibilité sur les propriétaires des fichiers. Préserver les installations existantes. Utiliser des archives de test locales et des répertoires isolés.

Points d’entrée possibles : ModManager et ModsView. Vérifier les collisions de chemins Windows, la restauration et les fichiers modifiés après installation.

Suite envisagée selon validation : profils par jeu, retour à une configuration sans mods et historique des changements.

## État

Premier lot implémenté dans ModManager et ModsView. Les profils mémorisent la liste ordonnée des mods actifs par jeu. Un profil vide rend les fichiers d’origine pour les mods gérés par AstraHub. Les conflits de destination sont visibles dans « Voir les conflits » et avant activation ou chargement. L’aperçu indique les 100 premiers chemins partagés et leurs priorités. Un changement de profil vérifie les fichiers déployés et les sauvegardes avant de remplacer les fichiers. Les modifications externes bloquent ce changement.

« Historique » propose les 20 dernières configurations actives par jeu, avec aperçu des priorités et des conflits avant application. Le journal conserve les identifiants et leur ordre, sans archiver les fichiers des mods supprimés. Une configuration incomplète ne peut pas être rechargée.

Les modifications externes bloquent aussi les redéploiements individuels, la suppression d’un mod actif et la restauration. Les contrôles de RecoveryTests sur jeu fictif couvrent les différences de casse, les priorités, la persistance, le profil vide, les suppressions, un fichier modifié de même taille, la limite de 20 entrées et la reprise après sauvegarde manquante.

Restent à vérifier sur copie de jeu les interruptions pendant la copie et le coût de la comparaison SHA-256 pour de très grands packs. Les conflits concernent les chemins de fichiers, sans analyse de compatibilité des scripts.
