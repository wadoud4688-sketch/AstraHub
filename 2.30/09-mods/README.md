# Mods 2.0 • 2.30

[Consignes de reprise](../../COLLABORATION.md)

Commencer par les conflits de fichiers, la protection des originaux et la visibilité sur les propriétaires des fichiers. Préserver les installations existantes. Utiliser des archives de test locales et des répertoires isolés.

Points d’entrée possibles : ModManager et ModsView. Vérifier les collisions de chemins Windows, la restauration et les fichiers modifiés après installation.

Suite envisagée selon validation : profils par jeu, retour à une configuration sans mods et historique des changements.

## État

Premier lot implémenté dans ModManager et ModsView. Les profils mémorisent la liste ordonnée des mods actifs par jeu. Un profil vide rend les fichiers d’origine pour les mods gérés par AstraHub. Les conflits de destination sont visibles dans « Voir les conflits » et avant activation ou chargement. L’aperçu indique les 100 premiers chemins partagés et leurs priorités. Un changement de profil vérifie les fichiers déployés et les sauvegardes avant de remplacer les fichiers. Les modifications externes bloquent ce changement.

Les contrôles de RecoveryTests utilisent un jeu fictif et des dossiers temporaires. Ils couvrent les différences de casse, l’ordre, la persistance, le profil vide, la suppression d’un mod et une modification externe de même taille. Le banc Windows `--experience-images` affiche les trois écrans à deux largeurs hors écran.

Prochaines vérifications : mod réellement installé sur une copie de jeu, interruptions pendant la copie, très grands packs, changements de priorité manuels. La protection des modifications externes ajoutée pour les profils ne couvre pas encore toutes les opérations individuelles. Le diagnostic porte sur les chemins des fichiers, sans analyse des incompatibilités internes entre scripts.
