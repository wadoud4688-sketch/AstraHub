# Contrôle d'AstraBlocker sur YouTube

À lancer avant chaque version qui touche AstraBlocker, ou quand YouTube change :

```powershell
dotnet run --project tools/AstraBlockerYouTube -c Release
```

Le programme lance un Chrome sans fenêtre avec un profil temporaire neuf. Il n'utilise jamais le profil de
l'utilisateur et aucun compte n'est connecté. Il y charge `AstraHub/Assets/astrablocker` et ouvre cinq vidéos
publiques. Pour chacune, il vérifie que :

- `page.js` est chargé ;
- le temps de lecture avance ;
- une image est décodée ;
- aucune pub ne passe à la fin ;
- il n'y a ni erreur du lecteur ni message anti-bloqueur ;
- aucune couche n'a été mise à l'écart.

Le code de sortie est le nombre de vidéos en échec. Le profil est supprimé à la fin.

Options :

- `--extension <dossier>` : utiliser un autre dossier d'extension ;
- `--sans-extension` : faire une mesure de référence sans extension ;
- `--secondes N` : durer N secondes par vidéo (24 par défaut) ;
- des identifiants de vidéo en fin de ligne remplacent la liste par défaut.

Limite : sans compte, YouTube n'applique pas ses mesures contre les bloqueurs. Ce contrôle prouve que rien n'est
cassé. Le comportement sur un compte « repéré » se vérifie à la main.
