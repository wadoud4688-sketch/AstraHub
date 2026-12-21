# Contrôle d'AstraBlocker sur YouTube

À lancer avant chaque version qui touche AstraBlocker, ou quand YouTube change :

```powershell
node --test tools/AstraBlockerYouTube/playback.test.cjs
dotnet run --project tools/AstraBlockerYouTube -c Release
```

Les tests Node simulent des réponses incomplètes, des lectures concurrentes, des annulations et des écrans figés.
Ils exécutent le script de l’extension sans connexion réseau.

Le programme lance un Chrome sans fenêtre avec un profil temporaire neuf. Il n'utilise jamais le profil de
l'utilisateur et aucun compte n'est connecté. Il y charge `AstraHub/Assets/astrablocker` et ouvre cinq vidéos
publiques. Pour chacune, il vérifie que :

- `page.js` est chargé ;
- le temps de lecture avance ;
- le compteur des images présentées progresse encore en fin de lecture ;
- aucune pub n’est détectée lors des relevés espacés de deux secondes ;
- il n'y a ni erreur du lecteur ni message anti-bloqueur ;
- aucune couche n'a été mise à l'écart.

Il ouvre aussi une page de recherche, qui doit afficher ses résultats sans pub visible.

Le code de sortie est le nombre de contrôles en échec. Le profil est supprimé à la fin.

## Quand le lancer

- Avant chaque version qui embarque AstraBlocker.
- Une fois par semaine, même sans nouvelle version : YouTube change son site sans prévenir. Un échec signale qu'il
  faut corriger `AstraHub/Assets/astrablocker/reglages-youtube.js` (sélecteurs, clés, étiquettes) avant que les
  utilisateurs ne le voient.
- Le lancer sur un PC normal. Les serveurs d'intégration continue (GitHub Actions) sont souvent pris pour des robots
  par YouTube, ce qui donne de faux échecs.

En cas d'échec, relancer une fois pour écarter un incident réseau. Ensuite, comparer avec `--sans-extension` :
- si la vidéo échoue aussi sans l'extension, c'est YouTube ou le réseau ;
- sinon, c'est AstraBlocker.

Options :

- `--extension <dossier>` : utiliser un autre dossier d'extension ;
- `--sans-extension` : faire une mesure de référence sans extension ;
- `--secondes N` : durer N secondes par vidéo (24 par défaut) ;
- des identifiants de vidéo en fin de ligne remplacent la liste par défaut.

Limite : sans compte, YouTube n'applique pas ses mesures contre les bloqueurs. Ce contrôle prouve que rien n'est
cassé. Le comportement sur un compte « repéré » se vérifie à la main.
