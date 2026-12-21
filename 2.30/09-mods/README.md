# Mods 2.0 • 2.30

[Consignes de reprise](../../COLLABORATION.md)

Commencer par les conflits de fichiers, la protection des originaux et la visibilité sur les propriétaires des fichiers. Préserver les installations existantes. Utiliser des archives de test locales et des répertoires isolés.

Points d’entrée possibles : ModManager et ModsView. Vérifier les collisions de chemins Windows, la restauration et les fichiers modifiés après installation.

Suite envisagée selon validation : profils par jeu, retour à une configuration sans mods et historique des changements.

## État

Premier lot implémenté dans ModManager et ModsView. Les profils mémorisent la liste ordonnée des mods actifs par jeu. Un profil vide rend les fichiers d’origine pour les mods gérés par AstraHub. Les conflits de destination sont visibles dans « Voir les conflits » et avant activation ou chargement. L’aperçu indique les 100 premiers chemins partagés et leurs priorités. Un changement de profil vérifie les fichiers déployés et les sauvegardes avant de remplacer les fichiers. Les modifications externes bloquent ce changement.

« Historique » propose les 20 dernières configurations actives par jeu, avec aperçu des priorités et des conflits avant application. Le journal conserve les identifiants et leur ordre, sans archiver les fichiers des mods supprimés. Une configuration incomplète ne peut pas être rechargée.

Les modifications externes bloquent aussi les redéploiements individuels, la suppression d’un mod actif et la restauration. Les contrôles de RecoveryTests sur jeu fictif couvrent les différences de casse, les priorités, la persistance, le profil vide, les suppressions, un fichier modifié de même taille, la limite de 20 entrées et la reprise après sauvegarde manquante.

Le contrôle Windows `--mods-copy <dossier-jeu> <chemin-relatif>` duplique les fichiers ordinaires dans un dossier temporaire, sans lancer le jeu. Choisir un fichier texte existant et prévoir la place pour la copie. Deux mods de test remplacent ce fichier. Le contrôle vérifie la priorité, l’historique rouvert, la protection contre une modification externe et la restauration. Les 183 fichiers de la copie et de l’installation source correspondent aux empreintes SHA-256 initiales.

## Chargement dans RimWorld 1.6

Le banc Windows facultatif `--rimworld-copy <installation>` exécute une copie temporaire d’une installation de confiance sans mods locaux. Prévoir la taille du jeu en espace libre. Le profil de test est séparé avec [le paramètre de test de RimWorld](https://rimworldwiki.com/wiki/Modding_Tutorials/Testing_mods). Le banc configure lui-même la liste active du jeu, ce que le gestionnaire générique d’AstraHub ne fait pas.

Deux mods XML locaux modifient la masse de l’acier et du bois. Un troisième module de contrôle compilé dans le dossier temporaire lit les définitions du moteur puis demande la fermeture de la copie. Le premier démarrage a donné 0,25 et 0,2. Après retour au profil de base, le second a donné 0,5 et 0,4. Les empreintes des 2 096 fichiers initiaux ont été vérifiées. Garder le rendu actif en mode batch car l’option sans rendu provoquait des exceptions Unity.

Restent à vérifier les extensions tierces et le coût des comparaisons pour de très grands packs. Les conflits concernent les chemins de fichiers, sans analyse de compatibilité des scripts.

## Coupure pendant une copie

Branche `claude/mods-coupure`. Un arrêt du PC ou d’AstraHub pendant la copie laissait un fichier à moitié écrit, pris ensuite pour une modification de l’utilisateur. La restauration était refusée. Reproduit par test sur l’ancien code, avec et sans fichier d’origine.

- Un fichier absent, d’origine ou partiellement copié est reconnu bloc par bloc. Un fichier réellement modifié bloque toujours l’opération.
- `Interrupted` est inscrit au journal avant de toucher au jeu. La page Mods propose alors « Terminer la copie ».
- Les sauvegardes et les originaux remis en place sont écrits jusqu’au disque avant l’étape suivante.
- Les dossiers à créer sont inscrits au journal avant la copie et retirés après une coupure.

Tests : processus enfant tué au milieu d’un fichier, pendant la copie puis pendant la restauration, avec reprise et avec retour à l’origine. Une vraie coupure de courant n’a pas été testée.
