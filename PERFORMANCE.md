# AstraHub Windows • performances

## 2.30 • Cartes, boutons et transitions courtes

Le parcours Windows Release `--interaction-bench` fait parcourir à une jaquette de 140 × 210 une trajectoire synthétique de 1,8 s par passage. Il compte les changements d’angle observés séparément des appels de présentation Direct3D. Sur ce PC, Windows indique 280 Hz et WPF le niveau 2.

| Mode, deux passages | Changements 3D | Présentations | Intervalles > 16 ms |
|---|---:|---:|---:|
| Cadence interne limitée à 60 | 162 | 324 | 5 |
| Adapté à l’écran | 323 | 325 | 3 |
| Adapté sans ombre | 322 | 324 | 2 |

La carte change plus souvent d’angle à cadence de présentation comparable. Une seconde et deux dixièmes au repos ont donné zéro présentation. Le faible écart sur les ombres ne justifie pas de les retirer. Le retour des cartes actives utilise le temps écoulé sur 260 ms, avec contrôle du repos à 450 ms. Le banc contrôle aussi la légende après son fondu, les dimensions du bouton et son retour après appui.

Le premier essai avant interruption atteignait 957 intervalles Direct3D pour 24 navigations. La première mesure après reprise en donnait 334. Pour comparer à conditions plus proches, la référence `4ab77f1` a été recompilée séparément et alternée avec la nouvelle version. Résultats de `--navigation-shell`, 2 000 jeux fictifs, 24 navigations par ligne.

| Ordre | D3D > 16 ms | Maximum D3D | Première présentation p95 | Intervalle WPF p95 |
|---|---:|---:|---:|---:|
| Référence | 9 / 336 | 28,03 ms | 12,57 ms | 13,41 ms |
| Nouvelle | 6 / 337 | 27,84 ms | 12,36 ms | 13,31 ms |
| Nouvelle | 5 / 332 | 37,88 ms | 22,20 ms | 13,29 ms |
| Référence | 6 / 337 | 52,33 ms | 12,52 ms | 13,39 ms |

Deux premières présentations dépassent 16 ms au troisième passage. Ces séries courtes ne prouvent pas de gain global. Le nombre de présentations varie fortement entre sessions malgré le même réglage de l’écran. Aucun paramètre pilote ou Windows modifié.

## 2.30 • Navigation et bibliothèque immersive

Sur Windows à 280 Hz, WPF niveau 2, le parcours Release `--transitions-home` alterne 24 fois entre Accueil et une bibliothèque de 2 000 entrées fictives par passage, hors écran. Le premier passage de référence a donné 8 intervalles WPF de plus de 16 ms sur 1 016. Deux répétitions avant et deux après la modification ont donné les résultats suivants.

| Passage | Premier rappel p95 (ms) | Intervalle p95 (ms) | Intervalles > 16 ms |
|---|---:|---:|---:|
| Avant 1 | 13,64 | 3,99 | 5 / 1 156 |
| Avant 2 | 13,34 | 4,03 | 6 / 1 160 |
| Après 1 | 12,03 | 4,07 | 2 / 1 166 |
| Après 2 | 12,41 | 4,14 | 4 / 1 154 |

La fenêtre complète `--navigation-shell` après modification a donné 1 intervalle Direct3D de plus de 16 ms sur 984 présentations, avec un maximum de 22,98 ms et un premier rappel WPF p95 de 6,30 ms. Ces mesures n’établissent ni une accélération générale ni le délai physique de l’écran. Le parcours standard ne mesure pas le décodage de la vue immersive.

Une inversion repart de la position et de l’opacité courantes. La lecture de fréquence est partagée pendant 500 ms sur le même écran. Les contrôles vérifient la continuité lors d’une inversion, le survol annulé, la dernière sélection et la libération du décor précédent.

## 2.29 • Contrôle final à 280 Hz

Sur le parcours Accueil et Jeux avec 2 000 entrées fictives, les 24 transitions ont une première présentation D3D au 95e centile de 6,23 ms, aucune au-dessus de 16 ms. Sur les 905 intervalles D3D, un dépassement à 17,99 ms. Ce passage court ne mesure pas une session de jeu.

Survol isolé, deux passages par variante. Le verre donne 3 intervalles au-dessus de 16 ms sur 1 768 présentations et un 95e centile à 3,84 ms. La référence donne 19 dépassements sur 1 361 présentations. Aucune présentation pendant 1,2 s au repos.

ADLX en lecture seule sur la carte entière donne 26,50 et 18,25 % avec verre, 19,00 et 26,08 % pour la référence, 35 % au repos du banc. Le compteur Windows 3D du processus reste à zéro. La variation de la charge globale ne permet pas de chiffrer le coût GPU propre à AstraHub.

Les 21 combinaisons de palette et de mode ont passé les tests du rendu statique, du retrait du reflet, des repères de focus et du contraste des textes principaux et secondaires sur fond et carte (minimum 4,5 pour 1). Les appuis et changements rapides d’interrupteur utilisent désormais la cible finale même si la précédente animation tourne encore.

## 2.29 • Survols Liquid Glass

### Relief et retour d’appui

Le relief des boutons, onglets et interrupteurs utilise des dégradés neutres partagés. À l’appui, la lumière et l’ombre s’inversent. Les reflets mobiles sont blancs et translucides. L’aperçu conserve les couleurs du thème par défaut de l’application. Le focus clavier reste visible. Le trait horizontal existe uniquement dans le projet de test pour reproduire l’ancien survol.

Le reflet suit les deux coordonnées du pointeur et le reflet opposé s’atténue à mi-hauteur. En mode animations réduites, le reflet reste fixe. Un contrôle du rendu vérifie la neutralité des couleurs, la transparence au centre en mode fixe et le déplacement du reflet sur les deux axes en mode animé.

Sur l’écran 280 Hz, la série avec survol libre compte 2 intervalles de plus de 16 ms sur 1 775 présentations, contre 18 sur 1 348 pour la reproduction de l’ancien survol. Les 95es centiles sont de 3,68 et 3,70 ms avec verre, de 3,69 et 3,71 ms pour la référence. Aucune présentation pendant 1,2 s au repos. Le compteur GPU est resté nul et ne permet pas de quantifier le coût. La comparaison se limite à cette série.

### Protocole et premier prototype

Le banc `dotnet run --project AstraHub.WindowsChecks -c Release -- --glass-bench` utilise le même bouton et reproduit le fond blanc et le trait de l’ancien survol. Il simule un passage toutes les 400 ms sans déplacer la souris. Après chauffe, quatre fenêtres de 3,2 secondes alternent dans l’ordre ancien, verre, verre, ancien. ETW relève les présentations du processus du banc, sans mesurer la réponse physique de l’écran. Les pauses entre passages font partie des intervalles.

| Écran 280 Hz, WPF niveau 2 | Présentations | Intervalles > 16 ms | 95e centile par passage |
|---|---:|---:|---|
| Ancien rendu reproduit, série 1 | 618 | 19 | 8,92 et 9,11 ms |
| Verre, série 1 | 764 | 3 | 9,30 et 9,19 ms |
| Ancien rendu reproduit, série 2 | 609 | 20 | 8,97 et 9,09 ms |
| Verre, série 2 | 767 | 2 | 9,00 et 8,95 ms |

Les deux périodes de repos de 1,2 seconde comptent zéro présentation. Le nouveau rendu génère davantage de présentations et réduit les longs intervalles sur ce parcours. Les 95es centiles sont proches. Impossible de conclure sur la charge GPU, les valeurs brutes du compteur 3D par processus sont restées à zéro. Ces mesures concernent le survol isolé et ne caractérisent pas la navigation complète.

`--glass-preview` ouvre un aperçu interactif isolé. `--glass-images <dossier>` contrôle sept accents dans trois modes et exporte trois rendus avec des reflets simulés. Le contrôle automatique vérifie le changement de pixels, le retour au repos en mode statique et les positions des interrupteurs. Il ne garantit pas la lisibilité de chaque combinaison.

## 2.29 • Comparaison du Labo

Le Labo conserve les 12 dernières exclusions horodatées et ignore les rapports déjà traités, y compris après rechargement. Si le fichier est verrouillé au moment de remettre un réglage, les écarts de FPS et de 1 % low et la raison du verdict restent associés à l’essai. Le bouton « Réessayer la restauration » reprend ce verdict. Une clé manquante maintient la restauration en attente et une valeur externe est préservée.

Le banc Windows simule deux parties de quatre minutes sur un INI temporaire. Par rapport à une référence de 100 FPS et 80 FPS au 1 % low, les mesures synthétiques donnent −5 % et −25 %. Le test verrouille le fichier en écriture, recharge l’état JSON, retire temporairement la clé puis vérifie la restauration et l’historique. Ces chiffres servent uniquement à tester le verdict.

Une référence nécessite huit minutes de jeu. Pour valider un essai, le Labo exige au moins deux parties comparables de trois minutes ou plus et huit minutes cumulées. Le début de la dernière partie traitée est enregistré pour éviter de la compter deux fois. Une empreinte attendue mais absente ou un 1 % low indisponible écarte la partie.

Les FPS moyens sont pondérés par durée. Pour chaque groupe, le Labo retient le plus faible des 1 % low des parties. Ce choix prudent ne calcule pas le centile de toutes les images réunies. Le seuil des FPS est le plus grand écart à la moyenne des références de quatre minutes ou plus, avec un plancher de 4 % et une valeur de repli de 6 %. Celui du 1 % low vaut 1,5 fois ce seuil. Ces seuils sont des heuristiques, sans garantie statistique.

Pour une baisse de qualité visant les performances, le gain doit franchir le seuil sur le cumul et sur au moins deux parties pour le même indicateur. Une baisse du 1 % low atteignant son seuil annule le bénéfice des FPS. Pour une hausse de qualité, la cible doit rester atteinte sans régression mesurable. Après trois écarts de FPS de plus de 60 %, le Labo interrompt l’essai et tente une restauration.

Le contrôle `dotnet run --project AstraHub.WindowsChecks -c Release -- --labo-trials` utilise des rapports synthétiques et un fichier INI temporaire. Il couvre la persistance, les doublons, les variations de contexte, les gains isolés, la restauration différée, les changements externes et deux rendus WPF hors écran.

## 2.33 • Du clic à l’écran

La latence habituelle d’AstraHub part du début du calcul d’une image et s’arrête à son affichage. Elle ne voit ni l’attente entre le clic et le jeu, ni l’image gardée en réserve par la génération d’images. Le test « Du clic à l’écran » (onglet Latency) mesure le trajet complet dans un vrai jeu :

1. heure du clic gauche donnée par Raw Input, sans simuler de clic ;
2. images affichées suivies avec la copie d’écran de Windows (Desktop Duplication) : l’écran, sans son quart du haut ni son quart de gauche, est réduit par la carte graphique, comparé en mémoire et jamais enregistré ;
3. l’image est suivie par pavés de 32 pixels : pour chaque clic, AstraHub note quand chaque pavé change nettement plus que pendant les 600 ms d’avant. Un clic donné pendant que la vue ou la souris bougeait est écarté ;
4. les clics sont rapprochés : seuls comptent les pavés qui réagissent à au moins un clic sur deux et au même moment. La première réaction régulière donne le délai. Si une réaction plus rapide n’est visible que pour une partie des clics, aucun chiffre n’est donné ;
5. moyenne de 20 clics sans les 10 % extrêmes, avec sa marge à 95 %. Sous 10 clics, avec une marge de plus de 12 % ou des délais étalés, aucun chiffre n’est donné. Un écart entre deux tests n’est annoncé que s’il dépasse leurs marges.

Heure donnée par Windows comparée aux événements d’affichage du noyau, sur 481 images : 0,6 ms après l’affichage réel, à 0,1 ms près. C’est donc bien l’affichage qui est chronométré. Coût de la capture à 60 images par seconde : 1 % d’un cœur, aucune image sautée.

Premier essai réel (Cyberpunk 2077, 24/12, génération d’images FSR 4, 102 FPS) : la première version annonçait 110 ms ± 19 en mélangeant deux réactions du jeu, 6 tirs entre 53 et 66 ms et 14 entre 110 et 152 ms. Second essai au calme, 126 FPS : mêmes deux groupes, 7 tirs entre 42 et 59 ms et 13 entre 89 et 154 ms. La première réaction est donc souvent ratée par la comparaison de l’image entière. Les tirs rapides donnent 61 ms à 102 FPS et 51 ms à 126 FPS, soit la même attente de 6,2 à 6,5 images affichées. Le suivi par pavés et le refus des délais étalés viennent de là. Capture pendant le jeu : 98 FPS contre 102 sans, affichage inchangé (bascule immédiate), aucune image sautée.

Troisième essai avec le suivi par pavés, mêmes réglages du jeu, 131 FPS : 50,8 ms ± 2,4, 19 clics gardés sur 21, délais de 40 à 58 ms, 161 pavés dans la première réaction. C’est la valeur des tirs bien vus de l’essai précédent. La mesure habituelle affichait 7,9 ms. Capture : 124 FPS contre 131 sans.

Quatrième essai, même endroit, génération d’images coupée : 47,7 ms ± 2,1 à 62 FPS. L’écart de 3,1 ms reste dans les marges (3,2) : la génération d’images n’allonge pas nettement le délai ici et double les images affichées. À nuancer : sans elle, l’image de ce jeu en fenêtré sans bordure était recomposée par Windows, alors qu’elle allait droit à l’écran avec elle. Le mode d’affichage est maintenant gardé avec chaque test, et la comparaison prévient quand il diffère. Dans tous les essais, le délai vaut un peu plus de trois vraies images : la voie la plus prometteuse est de monter les vraies images par seconde.

Cinquième essai, génération d’images remise, FSR 4 passé de « Qualité » à « Équilibré » : 45,0 ms ± 1,7 à 147 FPS, contre 50,8 ms ± 2,4 à 131 FPS. Soit 5,8 ms de moins (marge de l’écart : 2,9) et 16 FPS de plus, un essai par réglage. Le délai vaut toujours 3,3 vraies images.

Sixième essai, retour à « Qualité », mode Latency activé : 52,1 ms ± 2,4 et 117 FPS pendant les clics, contre 50,8 ms ± 2,4 et 124 FPS sans. Aucun gain mesurable. Latency intelligent a essayé trois limites par Radeon Chill pendant les 32 premières secondes, a fait descendre le jeu à 73 FPS et n’en a gardé aucune : il ne se lance plus avec le mode Latency, il faut l’activer dans son onglet. L’autorisation du minuteur de Windows ne compte qu’après un redémarrage, elle n’est donc pas jugée ici.

Limites : ni la souris elle-même ni le temps de réaction de la dalle ne sont comptés, et le début de l’animation du jeu l’est ; seuls des tests du même jeu, avec la même action, se comparent. Les images ajoutées par le pilote AMD (AFMF) ne passent pas par Windows et ne sont pas vues.

`--clic` contrôle la chaîne sur la vraie carte graphique avec des images fabriquées ; `--clic 8` suit le vrai écran pendant 8 secondes, en lecture seule, et n’affiche que des durées et des comptes.

## Après la 2.28 • Navigation et analyse des saccades

Le parcours local `dotnet run --project AstraHub.WindowsChecks -c Release -- --navigation-shell` ouvre la fenêtre WPF sans activation avec 2 000 jeux fictifs, sans lancer les services de démarrage. Il alterne Accueil et Jeux toutes les 280 ms et simule un appui 80 ms avant chaque navigation. Après deux passages de chauffe, il relève 24 transitions. Le mode `--navigation-present` conserve le parcours sans le menu pour isoler le coût des pages.

La trace ETW isolée mesure les appels de présentation du processus sur les 190 premières ms de chaque transition. Le premier appel peut encore appartenir à l’appui. Le premier rappel WPF après navigation donne un autre repère. Aucun des deux ne mesure directement l’instant où les pixels changent sur la dalle. Les allocations cumulées du fil d’interface sont distinctes de la RAM résidente.

La bibliothèque réutilise la position et la hauteur du défilement avant le retour de son événement Loaded. Accueil et la grille restent attachés lors des allers-retours, avec désabonnement des vues masquées. Les fiches de jeu et les autres onglets sont détachés au départ. Le repère du menu se déplace indépendamment de l’ombre du fond.

### Comparaison locale à 280 Hz, WPF niveau 2

Même banc en Release, dans l’ordre du tableau. La référence reprend le code de la 2.28 avec l’instrumentation ETW. Les valeurs sont propres à ce parcours.

| Série | Premier rappel WPF p95 (ms) | Allocations UI (Kio) | Intervalles D3D > 16 ms / total | Max D3D (ms) |
|---|---:|---:|---:|---:|
| 2.28 | 37,13 | 53 264 | 19 / 1 074 | 43,03 |
| Correctif | 8,11 | 5 668 | 4 / 1 178 | 26,32 |
| Correctif | 6,15 | 5 655 | 1 / 1 170 | 25,13 |
| 2.28 | 40,44 | 53 206 | 23 / 1 059 | 45,30 |

Le premier rappel dépasse 16 ms sur 26 des 48 navigations de référence et sur aucune des 48 navigations corrigées. Pendant le mouvement, 5 intervalles sur 2 348 dépassent encore 16 ms avec le correctif. Le p95 des intervalles WPF est de 3,88 ms sur les deux références et de 3,91 puis 6,77 ms avec le correctif. La réduction des gros pics ne garantit donc pas une cadence constante.

### Lecture du Labo

Le parcours court de la candidate 2.28.1 avec les nouveaux effets de survol a donné un premier rappel WPF p95 de 8,76 ms, 7 intervalles D3D sur 920 au-dessus de 16 ms et un maximum de 33,88 ms sur 24 navigations. La vérification prolongée reste à faire.

Le Labo compare aussi les secondes à ≥ 90 % de CPU ou ≥ 97 % de GPU aux secondes sous ces seuils, selon les mêmes critères que la mémoire et le stockage. Les anciennes sessions ne comptent pas comme témoins quand ces compteurs manquent. Chaque saccade est comptée une seule fois même si plusieurs signaux coïncident. Une écriture du cache de shaders, une lecture ou une sauvegarde ne suffisent plus à écarter un incident en présence d’un autre signal.

Deux relevés de mêmes signaux sont regroupés si l’écart depuis le dernier relevé ne dépasse pas 20 s. Le détail décrit la pire image du groupe. Les observations sont faites à l’échelle de la seconde et peuvent recouvrir plusieurs événements indépendants.

## 2.28 • Diagnostic du Labo

### Mémoire et stockage

Chaque sonde possède son propre dénominateur. Les alertes concernent la VRAM dédiée à partir de 95 %, la RAM sous 6 % disponibles et la latence moyenne du volume de l’exécutable à partir de 80 ms pendant des accès du jeu. Les fichiers peuvent résider sur un autre volume. La VRAM concerne toute la carte. Sur plusieurs GPU, une attribution ambiguë est écartée. La mémoire partagée des GPU intégrés ne sert pas de capacité dédiée.

Le rapport compte les secondes avec saccades avant leur classement. Il faut au moins 30 secondes dans chaque groupe et cinq secondes avec saccades. Le signal est mis en évidence à partir de trois secondes avec saccades sous pression et d’un taux au moins égal au double du taux témoin plus un point. Ces seuils servent au tri et ne constituent pas une preuve de causalité.

Hors jeu sur le PC de validation, 40 relevés par sonde. Pics de 17,5 % de VRAM, 57,3 % de RAM et 0,40 ms pour le volume suivi. Ces valeurs valident la collecte uniquement.

### Super Boost adaptatif

Le mode adaptatif est sélectionné par défaut pour une nouvelle activation. Il ne lance pas Super Boost de lui-même. Les options de lancement par jeu et le déclenchement manuel restent disponibles. Un ancien journal sans champ Adaptive conserve le comportement manuel pour la restauration. Le sélecteur de mode se modifie boost désactivé.

Depuis la 2.33, deux protections sont posées dès le début de la partie, sans essai : le jeu ne peut pas passer en économie d’énergie, et les applications éligibles passent en priorité basse. Elles ne coûtent rien de mesurable et servent au moment où le processeur sature, ce qu’un essai fait dans une scène calme écarterait à tort (voir « Faux jeu 3D »). Le mode efficacité de Windows n’accompagne plus la priorité basse, sauf sur un processeur à cœurs économes, cas non testé.

Le seul réglage essayé est le plan temporaire, sur secteur. Aucun overclocking : la puissance, la fréquence et la tension de la carte ne sont jamais modifiées. L’option qui montait la limite de puissance AMD jusqu’à la 2.32 a été retirée, et une valeur qu’elle aurait laissée est rendue au démarrage. Le plan conserve l’exclusion des X3D à double CCD identifiés par AstraHub. Les actions de démarrage, fermetures, services et vidages de mémoire restent manuels.

| Observation | Décision |
|---|---|
| Témoins voisins séparés de plus de 6 % | Comparaison jetée, la scène a changé |
| Perte du premier plan | Essai suspendu, plan d’origine rendu |
| Capteur ou images indisponibles, génération d’images ou plan modifiés | Comparaison en cours abandonnée, l’essai reprend ensuite |
| Limiteur intelligent de Latency actif | Essais suspendus pour ne pas superposer deux régulations |

Un bloc dure 8 s (2 s de repos, 6 s de mesure). Chaque bloc avec le réglage est comparé à la moyenne de ses deux voisins sans lui. Les écarts s’accumulent, d’une partie à l’autre si besoin, tant que la carte et son pilote ne changent pas. Au moins 6 comparaisons pour les FPS, 12 pour le 1 % low. Un réglage est gardé si son gain dépasse 0,4 % de FPS (ou 1 % de 1 % low) après déduction de l’incertitude, sans recul de l’autre indicateur. Il est écarté quand un gain utile devient improbable, ou après 40 comparaisons. Un réglage gardé est revérifié au bout de 30 jours, un réglage écarté au bout de 14 jours.

**Faux gains.** La règle a été rejouée sur les courbes de 29 vraies parties (2 724 blocs, aucun réglage changé), à partir de chaque bloc. Le premier jet de la 2.33 gardait 5,2 % de réglages sans aucun effet, presque toujours à cause du 1 % low. La règle livrée en garde 0,9 %. Avec un vrai gain ajouté de 5 %, elle le reconnaît dans 81 % des cas, en 6 minutes environ. Avec 3 %, dans 61 % des cas. Un petit gain réel peut donc être écarté : c’est le prix pour ne pas annoncer de gain imaginaire.

**Validation locale.** La commande optionnelle `--adaptive-cyberpunk` de WindowsChecks pose la seule protection d’alimentation sur le jeu au premier plan, la vérifie, puis contrôle le retour à l’état d’origine.

### Faux jeu 3D • ce que chaque réglage apporte vraiment

`AstraHub.WindowsChecks --faux-jeu` lance un jeu D3D11 sans fenêtre (charge réelle sur la carte et le processeur, deux images d’avance) et de fausses applications de fond, puis coupe et remet chaque réglage par blocs. Seuls les processus du banc sont modifiés. Ryzen 7 7800X3D, RX 7900 XT, 24 décembre 2026. La colonne « témoin » est le même essai sans rien changer : tout écart de cette taille est du bruit.

Les deux protections ensemble, telles que livrées, jugées par le vrai moteur d’essais (blocs de 6 s, 6 comparaisons) :

| Scène | FPS | Verdict du moteur |
|---|---:|---|
| Processeur débordé par le fond (16 fils à 100 %) | +52,6 % | gardé |
| Jeu sur 16 fils, fond léger | +1,9 % | gardé |
| Carte au maximum, fond léger | 0,0 % | écarté, sans perte |

Réglage par réglage, blocs de 2,6 s :

| Scène et applications de fond | Réglage | FPS | 1 % low | Délai | Témoin (FPS) |
|---|---|---:|---:|---:|---:|
| Processeur débordé (16 fils à 100 %), 130 FPS | Priorité basse, code livré | +44,4 % (±1,4) | +88 % | −2,78 ms | +0,7 % (±1,8) |
| Même scène, 132 FPS | Mode efficacité seul | −2,3 % (±4,7) | | | +3,9 % (±7,0) |
| Même scène, 132 FPS | Priorité haute du jeu | +44,5 % (±2,8) | | | +3,9 % (±7,0) |
| Jeu sur 16 fils, fond moyen, 152 FPS | Priorité basse | +0,5 % (±1,5) | +1,0 % | −0,02 ms | −1,0 % (±1,4) |
| Même scène | Mode efficacité seul | +1,2 % (±1,1) | +3,5 % | −0,11 ms | −1,0 % (±1,4) |
| Même scène | Alimentation du jeu, blocs courts | +0,1 % (±2,6) | −0,3 % | +0,01 ms | −1,0 % (±1,4) |
| Jeu sur 16 fils, fond léger, 158 FPS | Mode efficacité seul | −1,2 % (±0,7) | | | −0,5 % (±1,3) |
| Carte au maximum, fond léger, 149 FPS | Priorité basse | +0,6 % (±1,5) | non concluant | −0,08 ms | +0,3 % (±0,6) |
| Carte au maximum, fond qui utilise la carte, 130 FPS | Applications un cran plus bas sur la carte | +0,1 % (±0,9) | | | |

Ce qui en a été tiré :

- la priorité basse des applications de fond ne sert que si le processeur est débordé, et là elle change tout. La priorité haute du jeu fait la même chose, avec un risque pour le son et la souris : elle n’est pas utilisée ;
- l’alimentation du jeu gagne 2,2 % avec les blocs de 6 s, trois fois sur trois (témoin : +0,3 %), et rien de visible avec des blocs de 2,6 s. Le faux jeu n’a pas de fenêtre, ce qui explique sans doute le gain : Windows ménage les programmes d’arrière-plan. Sur Cyberpunk 2077 au premier plan, aucun gain (tableau suivant) ;
- le mode efficacité n’ajoute rien sur un processeur à cœurs identiques : retiré ;
- la classe de priorité de la carte graphique est acceptée par Windows mais ne change ni les FPS du jeu ni la part des applications de fond : retirée avant publication ;
- minuteur de Latency (`--faux-jeu minuteur`) : dans un jeu qui a déjà réglé le minuteur à 1 ms, une attente de 1 ms dure 1,99 ms, contre 1,49 ms à 0,5 ms. Tant que Windows 11 n’a pas redémarré avec l’autorisation posée par Latency, la demande d’AstraHub ne change rien dans le jeu ;
- quand la carte est au maximum, aucun réglage de Windows mesuré ici n’ajoute d’image. Restent la résolution de rendu et la fermeture des applications qui utilisent la carte (une application à 60 images/s et 3 ms par image coûtait environ 8,5 % de FPS).

**Plan Super Boost** (`--faux-jeu plan`, blocs de 6 s, 5 comparaisons, plan d’origine « Performances optimales » remis et vérifié) :

| Scène, fond léger | FPS | 1 % low | Délai |
|---|---:|---:|---:|
| Processeur limitant, 209 FPS | +1,0 % (±1,1) | −0,4 % (±5,0) | −0,05 ms (±0,08) |
| Jeu sur 16 fils, 154 FPS | +0,9 % (±0,9) | −1,8 % (±4,5) | −0,05 ms (±0,07) |

Au mieux 1 %, à la limite de ce que la mesure distingue, sur un PC déjà en « Performances optimales ». Le plan reste donc un essai du mode adaptatif, gardé seulement s’il fait ses preuves dans le jeu.

**Puissance de la carte à +15 %**, mesurée une fois avant le retrait de l’option : scène qui charge la carte à 306 W, 283 FPS avec et sans (0,0 % ±0,1 ; 6 comparaisons), même fréquence et mêmes watts. Le faux jeu n’atteint pas les pointes de Cyberpunk 2077 (373 W) : ce résultat ne dit rien des jeux qui tirent davantage. L’option est retirée parce que Super Boost ne fait pas d’overclocking.

### Cyberpunk 2077 • comparaison des réglages isolés

Ryzen 7 7800X3D, RX 7900 XT, écran 2560 × 1440 à 280 Hz. Même processus du jeu et même instance de test Latency v8 pendant la série. Aucun lancement du profil Super Boost complet. La version v9 n’a pas été évaluée.

Sur la scène fixe, chaque mesure utilise les temps entre présentations du jeu recueillis par FrameTrace, après environ 5 s de stabilisation puis 20 s de collecte. Le 1 % low vaut 1 000 divisé par le 99e centile des temps en ms. Une perte de premier plan a imposé de refaire le deuxième témoin. Les valeurs sont arrondies.

| Passage | FPS | 1 % low |
|---|---:|---:|
| Témoin initial | 129,27 | 123,01 |
| Plan Super Boost seul | 128,78 | 122,51 |
| Témoin | 128,53 | 122,32 |
| Alimentation du jeu seule | 128,25 | 122,43 |
| Témoin | 128,44 | 122,25 |
| Priorité basse et mode efficacité sur 17 processus sélectionnés | 127,94 | 121,90 |
| Témoin final | 127,72 | 121,50 |

Les témoins perdent 1,55 FPS du premier au dernier. Les trois écarts à la moyenne des témoins voisins sont inférieurs à 0,25 FPS en valeur absolue. Un passage par réglage ne permet de conclure ni à un gain ni à une régression. Le test éco ne couvre pas toutes les applications. Plan d’origine, politique du jeu et état des 17 processus vérifiés après les essais.

Le benchmark intégré donne une autre mesure. Relecture via `AstraHub.WindowsChecks --cyberpunk <dossier benchmarkResults>` des fichiers summary.json et frames.csv. Le lecteur signale les configurations différentes du premier rapport et écarte les séries incohérentes. Avec génération FSR, la colonne FSR estime le rythme de sortie, sans mesure du balayage de l’écran.

| Passage de la même session | FPS rendus | 1 % low rendu | FPS avec FSR | 1 % low estimé avec FSR |
|---|---:|---:|---:|---:|
| Plan initial | 60,97 | 51,31 | 121,94 | 102,67 |
| Plan Super Boost | 61,70 | 52,08 | 123,40 | 104,17 |
| Alimentation du jeu | 61,25 | 51,68 | 122,50 | 103,41 |

Le passage antérieur à 109,39 FPS appartient à une autre session. Aucun second témoin sur le parcours intégré. Ne pas attribuer les écarts à un réglage sur cette seule base.

Game DVR était déjà désactivé et le jeu utilisait la Radeon dédiée. Mode Jeu, préférence GPU au lancement, arrêts de services et fermetures d’applications restent sans comparaison FPS isolée. Aucun vidage mémoire, changement de protection Windows ou réglage électrique AMD. Les essais de seuils simulent la purge. Avec 605 Mio libres et plus de 10 Gio en attente observés, le nouveau garde-fou évite de vider un cache récupérable. Le seuil de 2 Gio cumulés est une précaution, sans gain FPS démontré.

### Transitions interrompues

Une nouvelle navigation pendant le mouvement divise la distance par deux et réduit sa durée de 190 à 140 ms. Le test WPF inverse le mouvement et vérifie le retour au repos. Sur 96 transitions hors écran, 2 000 jeux fictifs, Cyberpunk ouvert, ordre ancien / nouveau / nouveau / ancien, les intervalles WPF au-delà de 16 ms passent de 7 sur 1 082 à 4 sur 1 078. Les premiers rappels au-delà de 16 ms passent de 1 à 2 sur 48. Les résultats varient entre passages et ne prouvent pas une amélioration générale de la présentation à l’écran.

### Navigation et Super Boost

Les sous-onglets glissent dans le sens de navigation. Les sons de page et d’onglet sont facultatifs, désactivés par défaut et espacés d’au moins 100 ms. Le contrôle Windows vérifie le retour à la position initiale et la libération du cache après des changements rapides. L’option `--navigation-audio` teste séparément la sortie sonore.

Sur le PC de test, dix contrôles rapprochés avec une liste de processus stable ont alloué 212 720 octets sur le thread de mesure contre 4 603 384 pour dix énumérations complètes. Ce résultat concerne uniquement la surveillance des applications de fond. Il ne mesure ni la RAM résidente ni les FPS. Un nouvel identifiant ou une sonde vide déclenche le parcours complet.

Le test Super Boost compare deux fenêtres de 40 secondes sur le même processus, avec au moins 35 secondes mesurées de chaque côté et le même état du mode Latency. Il faut rejouer la même scène et répéter la comparaison pour interpréter les FPS moyens et le 1 % low. Aucun gain en jeu validé sur cette passe.

### Puissance AMD, fréquences et comparaison des parties

Le journal lit le décalage de limite de puissance AMD au début et à la fin du suivi, sur la carte identifiée par ADLX. Le réglage est relatif à la valeur d’usine. Deux valeurs identiques ne permettent pas d’écarter un changement temporaire, ni de savoir si une limitation électrique est active. Aucun calcul de plafond en watts à partir du maximum observé. La lecture ne modifie aucun réglage.

Le Labo écarte des comparaisons les changements connus de carte ou de limite. Les anciens journaux sans mesure initiale restent lisibles. Un capteur absent ne vaut jamais zéro. La puissance de la carte entière et la plage de fréquences à partir de 97 % de charge sont suivies indépendamment. Les comparaisons avec et sans saccades restent limitées aux couples puissance et fréquence du même instantané, avec au moins 5 secondes avec saccades et 30 sans. Pour comparer les fréquences de deux parties, le Labo demande au moins 30 relevés à forte charge dans chacune et vérifie les autres conditions de comparaison.

**Essai Path of Exile sur le PC du joueur.** Trois captures Release successives avec un même journal temporaire, session ETW distincte, sans bandeau de test ni Super Boost. Le jeu reste ouvert. 507 secondes retenues, une minute comptée hors jeu et exclue. Les deux premières captures utilisaient les versions intermédiaires de la collecte. La dernière et la relecture utilisent les contrôles finaux. Deux lectures indépendantes de 40 secondes confirment un décalage de 0 % sur une plage de −10 à +15 %. La température CPU est indisponible.

| Mesure | Résultat |
|---|---:|
| Charge moyenne CPU / GPU | 18,9 % / 98,5 % |
| Puissance moyenne / pic de la carte | 337,4 W / 348 W |
| Fréquence moyenne sur 507 relevés | 2 452 MHz |
| Fréquences sur les 457 relevés à 97 % ou plus | 2 315 à 2 523 MHz |
| Point chaud maximal | 104 °C |
| Décalage de limite AMD aux lectures de début et fin | 0 % |
| Saccades détectées / secondes avec saccades | 39 / 29 |
| À forte charge, 26 secondes avec saccades | 338,5 W · 2 448 MHz |
| À forte charge, 431 secondes sans saccade | 338,5 W · 2 455 MHz |

L’écart moyen de −7 MHz et les puissances identiques après arrondi ne démontrent aucune limitation. Le relevé à la seconde ne résout pas une chute de quelques millisecondes. Les scènes varient et deux saccades coïncident avec l’activité du compilateur pendant les contrôles. Les 111,8 FPS sont pondérés par durée et le 1 % low de 68,1 FPS est le plus faible des trois extraits. Aucun comparatif du coût d’AstraHub sur cette capture.

La relecture via `--labo-journal` refuse la référence à 461 secondes, puis accepte les 507 secondes et propose un essai GPU pour une cible fictive de 120 FPS. Aucun essai appliqué. Le journal utilisateur relu séparément affiche sept cartes et quatre références historiques, sans diagnostic de charge simultanée suffisamment couvert. Les tests Windows vérifient aussi les valeurs manquantes ou aberrantes, les anciens rapports, les changements de carte et de limite, les fusions et le rendu des alertes.

### Début de transition après une pause de rendu

Sur le même PC à 280 Hz, après fermeture du jeu, le moteur 3D principal est relevé entre 0 et 2 %. Avec `--wpf-profile`, 38 intervalles entre rappels WPF sur 1 306 dépassent 16 ms contre 31 sur 1 362 pendant Path of Exile. Aucune pause GC sur les pics au repos. La saturation graphique n’est pas nécessaire à leur apparition. Une demande temporaire de résolution de minuterie à 1 ms dans le processus de test ne résout pas le problème (35 dépassements contre 30 en fenêtre visible). Aucun réglage de minuterie conservé.

Une copie instrumentée temporaire de WindowsChecks avec session ETW distincte relève les débuts et fins des appels Direct3D Present du seul processus de test. Chaque intervalle retenu relie deux débuts de présentation dans les 190 ms suivant le changement de page. La pause entre deux navigations et le délai avant la première présentation ne sont donc pas comptés. Ces appels renseignent sur la soumission des images, sans mesurer leur affichage physique.

Sur deux séries visibles de référence, 30 des 35 dépassements commencent dans les 50 premières ms. Retirer le plafond explicite des deux animations laisse 35 dépassements. Sur une bibliothèque fixe hors écran, le redémarrage de l’animation après une pause suffit à reproduire les pics. Dans une paire de contrôles, 5 sur 370 deviennent 0 sur 445 si un petit élément maintient le rendu actif entre les transitions. Sur les pages alternées, ce témoin continu donne encore 20 dépassements contre 33. La reprise du rendu contribue donc au problème sans expliquer chaque retard. Aucun rendu continu ajouté.

**Modification retenue.** Les cinq boutons du dock et les onglets des familles donnent un retour d’opacité de 160 ms dès l’appui gauche sur une destination inactive. La navigation reste déclenchée par le contrôle à son moment habituel. Aucun délai ajouté, aucun changement de durée de la transition, aucun travail périodique. Désactivé en contraste élevé, animations système coupées, rendu logiciel, niveau graphique insuffisant ou écran à 60 Hz ou moins.

Comparaison sur bouton WPF de style Chip dans une fenêtre visible sans activation, hors jeu. Même accueil et bibliothèque de 2 000 jeux fictifs, quatre séries de 24 transitions dans l’ordre témoin, appui, appui, témoin. Appui simulé par appel direct à la routine environ 80 ms avant la navigation. Les clics physiques et les autres durées d’appui peuvent donner des résultats différents.

| Mesure | Témoin | Avec retour d’appui |
|---|---:|---:|
| Intervalles Direct3D > 16 ms | 36 / 766 | 10 / 911 |
| Dont début dans les 50 premières ms | 29 | 10 |
| Intervalles WPF > 16 ms | 47 / 859 | 7 / 937 |
| Premier rappel WPF > 16 ms | 5 / 48 | 3 / 48 |
| Maximum Direct3D | 37,27 ms | 45,21 ms |

Moins de pics sur ce parcours, avec un maximum plus haut. La première série témoin compte à elle seule 25 dépassements, la dernière 11. Le résultat ne prédit pas un gain identique en jeu. Les contrôles Windows vérifient l’onglet actif, les appuis répétés, l’état de sélection et la restitution de l’opacité.

### Pages résidentes et pauses entre deux rendus

Les modes facultatifs de `AstraHub.WindowsChecks` s’exécutent dans un processus isolé, sans activation de fenêtre, avec 2 000 jeux fictifs, sans import Steam. Utiliser `dotnet run --project AstraHub.WindowsChecks -c Release -- --wpf-profile` pour l’accueil et la bibliothèque, `--wpf-static` pour animer la bibliothèque sans remplacer son contenu ou `--wpf-software` pour le rendu logiciel limité au test. Les sondes, les collectes forcées hors chronométrage et les rappels de diagnostic ne font pas partie de l’exécutable distribué.

Sur le PC du joueur, pendant Path of Exile, le processus installé affiche 301,8 Mio résidents dont 138,0 Mio privés résidents. Windows lui attribue aussi 45,5 Mio de mémoire graphique dédiée et 1,6 Mio de mémoire graphique partagée. Ces chiffres ne s’additionnent pas. Les mesures détaillées ci-dessous concernent uniquement le banc WPF, avec un profil et un historique différents.

Deux séries accélérées encadrent deux séries logicielles. Par série, 24 transitions après chauffe. Relevés en Mio après masquage, libération des cartes et compactage de diagnostic.

| Mémoire | Accélération matérielle | Rendu logiciel |
|---|---:|---:|
| Résidente | 137,3 / 140,3 | 107,8 / 111,3 |
| Pages non partageables | 59,7 / 59,8 | 32,5 / 33,0 |
| Régions privées résidentes | 56,1 / 56,3 | 29,0 / 29,4 |
| Fichiers et sections mappés résidents | 21,0 / 23,1 | 20,7 / 22,8 |
| Images exécutables résidentes | 63,0 / 63,8 | 58,1 / 58,8 |
| Privée engagée | 100,0 / 99,6 | 38,9 / 39,4 |
| Dont segments GC engagés | 4,3 / 4,3 | 4,3 / 4,3 |

VirtualQuery classe les régions, QueryWorkingSetEx relève les pages présentes et leur caractère partageable. Ces relevés successifs ne sont pas atomiques. Les modules nommés Presentation*, WindowsBase*, wpfgfx* ou amd*/ati* ne renseignent que sur leurs propres pages, sans les allocations effectuées pour leur compte. La différence de mémoire privée engagée hors segments GC entre les modes atteint environ 61 Mio. La différence résidente est voisine de 29 Mio. Ce comparatif inclut le cache et la cadence spécifiques au mode accéléré. Il ne permet pas de ventiler chaque allocation entre WPF, Direct3D, pilote et environnement .NET. Avant compactage, les segments GC engagent encore 29,3 Mio en mode accéléré. Aucun compactage supplémentaire ajouté en jeu.

**Intervalles WPF sur écran configuré à 280 Hz.** Sur ce comparatif, 41 intervalles sur 773 dépassent 16 ms en matériel et 118 sur 835 en logiciel. Le rendu logiciel n’est donc pas retenu comme solution mémoire. Sur trois autres séries accélérées pendant Path of Exile, 31 dépassements sur 1 362 intervalles. Dans 30 cas sur 31, une tâche de priorité inférieure au rendu passe en moins de 5 ms après le rappel précédent. Aucun temps de pause GC relevé sur ces pics.

**Contrôle sans changement de contenu.** Deux séries normales encadrent deux séries sur bibliothèque fixe, avec la même animation. 21 dépassements sur 890 en navigation et 14 sur 893 à contenu fixe. Sur les 14 pics à contenu fixe, la tâche de contrôle passe en moins de 5 ms, sans pause GC. Le remplacement de page peut peser sur le premier rappel (jusqu’à 12,60 ms de changement de contenu, contre 0,48 ms au maximum pour lancer l’animation), mais les retards entre rappels existent aussi sans ce travail.

Les lignes WPF associent à chaque seconde Unix le nombre d’intervalles terminés et les dépassements dans les 190 premières ms. Sur les 39 secondes distinctes des quatre séries, 30 ont un relevé simultané exploitable du moteur 3D du jeu, 5 valeurs Windows dépassent 100 % et 4 sont absentes. Seulement 3 secondes valides sous 95 %. La forte charge graphique est une piste. Aucun lien causal établi avec le pilote, le jeu ou l’overclocking. Les sondes ajoutent du travail et ne mesurent pas la présentation physique. Les pauses proches de 100 ms du précédent essai ne se sont pas reproduites dans ce comparatif.

### Mémoire du processus et navigation sur le PC de jeu

Le compteur Windows de mémoire résidente inclut des pages partageables. Avec Cyberpunk, une instance installée atteint 339,5 Mio résidents dont 173,6 Mio privés résidents. Une autre instance, fenêtre présente et Cyberpunk fermé, atteint 327,8 Mio dont 149,6 Mio privés résidents. Le jeu n’est donc pas nécessaire pour atteindre cet ordre de grandeur. L’accès aux compteurs .NET de ces deux instances est refusé. Leur historique diffère de celui de la première observation à 328 Mio. La répartition exacte de cette première observation reste inconnue.

Deux parcours Release isolés de 90 secondes sur Cyberpunk, sans bandeau, avec une seule entrée de bibliothèque, une trace distincte et 86 relevés au premier plan sur 90 par parcours. Ouverture de la fenêtre hors écran à 31 s, bibliothèque à 41 s, masquage à 51 s. Collecte compacte imposée uniquement dans la sonde à 71 s pour estimer ce qui subsiste. Aucun changement de politique de collecte dans l’application.

| Étape | Témoin 77d0893, résident en Mio | Clés PC réutilisées et tampon ETW, résident en Mio |
|---|---:|---:|
| Suivi seul à 30 s | 87,0 | 87,0 |
| Tableau de bord à 40 s | 166,4 | 166,8 |
| Bibliothèque à 50 s | 179,8 | 178,6 |
| Fenêtre cachée à 70 s | 186,3 | 186,4 |
| Fin à 90 s | 167,8 | 168,0 |

En fin de parcours, le tas .NET estimé représente 8,3 et 8,2 Mio. La mémoire privée engagée atteint 109,9 et 111,0 Mio. Le chargement de l’interface explique une marche importante. La collecte seule ne l’annule pas. Les allocations cumulées passent de 26,0 à 25,6 Mio, sans baisse démontrée du résident en jeu. La révision suivante du tableau de bord a été testée après fermeture de Cyberpunk.

La section « À finir » construit désormais les deux listes en une seule lecture et normalise les noms installés uniquement si une comparaison est nécessaire. Le tri de la bibliothèque et l’accueil réutilisent les clés du journal. Les contrôles vérifient le marquage, les dates, les égalités, le changement d’identifiant et les allocations de 10 000 lectures de statistiques et de séquences ETW.

Comparatif Release témoin, candidat, candidat, témoin avec le même banc sur les deux versions. Commande `dotnet run --project AstraHub.WindowsChecks -c Release -- --transitions-visible`, fenêtre sans activation sur écran configuré à 280 Hz, niveau WPF 2. Chaque série alterne 24 fois l’accueil et la bibliothèque après deux passages de chauffe, sur 2 000 jeux fictifs, sans catalogue Steam ni archives. Les allocations UI concernent le fil de la fenêtre. La mémoire résidente est relevée en fin de parcours avant collecte forcée éventuelle.

| Mesure | Témoin | Candidat |
|---|---:|---:|
| Résident en Mio | 181,7 / 178,2 | 161,8 / 162,4 |
| Tas estimé en Mio | 45,1 / 44,8 | 26,0 / 26,0 |
| Allocations UI en Kio | 12 200 / 12 196 | 9 968 / 9 966 |
| Premier rappel p95 en ms | 17,02 / 14,18 | 15,78 / 10,81 |
| Intervalles > 16 ms entre rappels | 66 sur 76 | 67 sur 75 |

Ces relevés montrent moins d’allocations et de mémoire en fin de navigation. Ils ne mesurent ni une fuite à long terme ni les images réellement affichées. Après fermeture du jeu, de nombreux intervalles avoisinent 100 ms, même hors écran avec une page vide (p95 de 103,97 ms) ou l’accueil (`--transitions-home`, p95 de 104,16 ms). Cause non établie. Ne pas conclure à une amélioration de la cadence.

Pendant Cyberpunk, sur le parcours historique `--transitions` hors écran, 93 des 101 dépassements du témoin et 95 des 103 du candidat avec clés réutilisées surviennent en allant vers la page vide. Deux essais distincts ont été écartés. Le fondu linéaire donne 132 dépassements sur 676 contre 101 sur 731. Une horloge commune donne 103 sur 761 contre 101 sur 749. Durée, rendu et cadence des animations conservés.

### Comparatif Cyberpunk avec et sans bandeau

Profil temporaire et copie instrumentée Release avec session ETW distincte, sur la configuration overclockée signalée par le joueur. Le suivi reste actif dans les deux cas. Huit périodes de 65 secondes au premier plan dans l’ordre fermé, ouvert, ouvert, fermé, ouvert, fermé, fermé, ouvert. Les quatre premières secondes de chaque période sont exclues du comparatif et l’état du bandeau est vérifié. Le test ne mesure donc pas le coût instantané de l’ouverture. Aucun réglage du pilote ni du jeu modifié.

| Bandeau de test | Durée retenue | Intervalles | FPS | 1 % low | > 16 ms |
|---|---:|---:|---:|---:|---:|
| Fermé | 244,8 s | 24 681 | 100,81 | 90,51 | 36 |
| Ouvert | 245,2 s | 25 332 | 103,31 | 90,95 | 9 |

Le 1 % low est l’inverse du 99e centile du temps de trame en secondes. Les six premières périodes se situent entre 97,69 et 98,25 FPS, les deux dernières à 109,27 et 118,66 FPS. Cette variation empêche d’attribuer un gain au bandeau. La baisse observée sur PoE 2 ne se reproduit pas sur cette capture de Cyberpunk.

Sur les 504 secondes retenues par le journal, le point chaud atteint 105 °C ou plus sur 391 relevés, avec un maximum de 108 °C. Température CPU indisponible. Aucun signal du compteur de limite CPU. La carte entière consomme en moyenne 327,4 W avec un pic relevé à 345 W. Le décalage de limite AMD de 0 % à la fin du suivi ne renseigne ni sur les fréquences configurées ni sur une éventuelle limitation active.

À charge GPU ≥ 97 %, les 10 relevés avec saccades donnent 338,5 W et 2 450 MHz en moyenne, les 471 autres 338,5 W et 2 447 MHz. Une seconde peut contenir plusieurs saccades et la sonde ne distingue pas un pic de quelques millisecondes. La fréquence moyenne est de 2 446 MHz à partir de 105 °C au point chaud et de 2 455 MHz en dessous. Aucun lien causal établi. La relecture WPF confirme une référence couverte et le Labo propose un essai GPU pour une cible fictive de 120 FPS.

### Mémoire et fiabilité

Le parcours facultatif `dotnet run --project AstraHub.WindowsChecks -c Release -- --transitions` mesure les intervalles WPF hors écran sur 2 000 jeux fictifs, après deux transitions de chauffe. Deux comparatifs de quatre séries de 24 transitions ont été réalisés pendant que Cyberpunk tournait. La mémorisation de la fréquence d’écran pendant une seconde donne 108 intervalles supérieurs à 16 ms sur 915 contre 92 sur 831 à l’origine. Dans un second comparatif, retirer le cache de composition donne 118 sur 698 contre 102 sur 701 avec le cache. Aucune variante retenue. Ces intervalles ne mesurent pas la présentation physique des images.

La copie instrumentée qui conserve aussi les temps de trame passe de 79,9 à 120,1 Mio résidents entre 30 et 540 s. La mémoire privée passe de 37,2 à 65,5 Mio. L’instance installée séparée, sans fenêtre principale visible et avec collecte active, atteignait environ 328 Mio résidents. Ces deux processus ont des historiques et périmètres différents. Le maintien sous 100 Mio et l’absence de fuite à long terme restent à vérifier.

La lecture des trames réutilise un lot par session. Le contrôle de 10 000 lectures vides ne relève aucune allocation sur le fil de test. Le nettoyage retire aussi les anciennes chaînes de présentation après 30 s. La fin de partie peut relancer un nettoyage différé même si le moteur ETW était arrêté.

Les mêmes copies des réglages, de la bibliothèque et du journal ont été relues avec le code de la 2.26, de la 2.27 et de la branche 2.28. Deux cycles d’enregistrement des réglages et de la bibliothèque sont stables à chaque étape. Les trois empreintes originales sont inchangées. Ce contrôle des données ne réinstalle pas le logiciel. Deux démarrages en arrière-plan avec une copie tronquée des réglages puis de la bibliothèque affichent un avis sans activation et quittent avec le code 2 sans écraser les fichiers. Le test déplace la fenêtre hors écran et abrège le délai de fermeture de 30 secondes.

### Cyberpunk 2077 • parcours complet du Labo

Copie Release instrumentée de `d52a129`, profil temporaire, session ETW séparée et bandeau de test désactivé. La partie déjà ouverte a fourni 489 secondes mesurées. Le journal a été fermé puis relu. Le contrôle WPF a confirmé une carte, une référence et une couverture suffisante. Avec un objectif fictif de 120 FPS, le Labo a proposé un essai GPU parmi 17 réglages disponibles. Aucun réglage appliqué.

| Mesure | Résultat |
|---|---:|
| FPS moyens / 1 % low | 117,55 / 62,22 |
| Charge système CPU / GPU | 54,7 % / 97,6 % |
| Relevés avec saccades à charge GPU ≥ 97 % | 11 / 450 (2,4 %) |
| Relevés avec saccades à charge GPU < 97 % | 4 / 39 (10,3 %) |
| Point chaud maximal / relevés ≥ 105 °C | 108 °C / 57 sur 489 |
| Fréquence GPU moyenne à forte charge, point chaud < 105 °C | 2 492 MHz sur 393 relevés |
| Fréquence GPU moyenne à forte charge, point chaud ≥ 105 °C | 2 476 MHz sur 57 relevés |

Température CPU indisponible. Aucune alerte du compteur de limite CPU ni de température GPU globale. Les scènes et les tailles des groupes diffèrent. La fréquence moyenne et les coïncidences de saccades ne prouvent ni un bridage thermique ni un lien causal avec la charge. Ce parcours ne compare pas le coût de l’overlay.

### Températures et limite CPU

Le Labo distingue la température CPU (95 °C), la température GPU (90 °C), le point chaud GPU (105 °C) et les baisses du compteur de limite de performance CPU de Windows. Ces seuils internes servent à trier les observations. Ils ne constituent pas des limites constructeur et ne permettent pas de conclure à un bridage. Le Labo affiche les relevés dépassant ou atteignant chaque seuil rapportés aux seuls relevés disponibles. Il signale les capteurs absents et conserve la lecture des anciens rapports combinés.

Pour AMD, la fréquence et le point chaud proviennent du même instantané [ADLX](https://github.com/GPUOpen-LibrariesAndSDKs/ADLX/blob/main/SDK/Include/IPerformanceMonitoring.h). À partir de 30 relevés dans chaque groupe avec charge GPU ≥ 97 %, le Labo compare les fréquences moyennes sous 105 °C et à partir de 105 °C au point chaud. La puissance, la scène et les autres applications peuvent varier.

Deux contrôles locaux de 40 relevés avec Cyberpunk 2077 ouvert ont donné 39 puis 9 relevés au seuil du point chaud ou au-dessus. Sur le deuxième contrôle, le point chaud allait de 101 à 105 °C, la charge GPU était de 100 % et aucune baisse inhabituelle de limite CPU n’a été détectée. Aucune des séries ne suffit séparément à comparer les fréquences. Le contrôle matériel autonome ne mesure ni les FPS ni la température CPU. Les comparaisons de fréquence et les données manquantes sont aussi testées sur des données synthétiques.

La référence du Labo requiert toujours au moins huit minutes de parties comparables. Une seconde de collecte fournit au plus un couple de charges CPU et GPU. Les relevés simultanés doivent couvrir au moins la moitié des secondes mesurées, avec un minimum de 30 relevés. Une partie ancienne sans ces données contribue à la durée totale mais ne fournit aucun couple. Ces seuils sont des choix de tri à évaluer en jeu.

| Signal | Essai proposé sous l’objectif |
|---|---|
| Incident de mémoire vidéo | Priorité à un réglage de mémoire vidéo disponible |
| CPU ≥ 90 % et GPU < 85 % sur au moins la moitié des relevés valides | Réglage CPU, après vérification des autres applications |
| GPU ≥ 97 % sur au moins 80 % des relevés valides | Réglage GPU |
| Couverture insuffisante ou charge ambiguë | Aucun composant désigné. Possibilité d’afficher un essai exploratoire |

Ouvrir un essai exploratoire affiche le changement envisagé. Seul le bouton de lancement peut appliquer le réglage. Le contrôle de variabilité entre parties, l’historique des essais et le verrouillage en jeu restent en vigueur.

L’enquêteur compte les **relevés avec au moins une saccade** dans chaque plage de charge GPU. Plusieurs saccades pendant le même relevé comptent une seule fois. Avec 30 relevés ou plus dans chaque plage, les taux sont comparables à titre descriptif. Exemple du test synthétique, 8 relevés sur 400 à forte charge (2 %) et 4 sur 80 à charge moindre (5 %). Un simple décompte de 8 contre 4 aurait masqué la différence de durée. Ces mesures système incluent les autres applications et ne permettent pas d’établir une cause.

### Contrôles locaux Windows

- `dotnet run --project AstraHub.WindowsChecks -c Release` vérifie les seuils, les données manquantes, la fusion et la relecture, le choix CPU/GPU/VRAM, l’affichage et le blocage de l’essai en jeu avec des données synthétiques.
- `dotnet run --project AstraHub.WindowsChecks -c Release -- --hardware` lit les capteurs pendant 40 secondes sans mesurer les trames. Avec Path of Exile 2 ouvert, 40 relevés valides, CPU moyen de 23,8 % et GPU moyen de 99,1 %. Le GPU a atteint au moins 97 % sur les 40 relevés.
- `dotnet run --project AstraHub.WindowsChecks -c Release -- --labo-journal "chemin/vers/journal.json"` relit un journal en mémoire et mesure les cartes WPF avec un objectif et des réglages fictifs. L’essai local a produit sept cartes et quatre références historiques, sans relevés simultanés. L’empreinte SHA-256 du journal est restée identique.

## 2.27 • candidate, transitions et Path of Exile 2

Comparaison locale en Release de `949b783` et des modifications intégrées à `934178f`. Les copies instrumentées isolent chaque composant. Les chiffres ci-dessous ne représentent donc pas la consommation totale de la version installée.

### Transitions de la bibliothèque

À 280 Hz, sur 2 000 jeux fictifs sans jaquettes, deux séries de 12 transitions par variante. Fenêtre WPF hors écran sans activation pendant la partie. Mesure des intervalles entre rappels de rendu sur les 190 premières millisecondes. Ce protocole ne mesure pas directement les images affichées à l’écran.

| Variante | Intervalles > 16 ms | 95e centile par série |
|---|---:|---:|
| Initiale | 16 / 460 (3,48 %) | 13,38 et 14,40 ms |
| Création 3D au survol et fondu synchronisé | 3 / 481 (0,62 %) | 15,43 et 12,66 ms |

Raccourcir la transition à 140 ms a produit 34 dépassements. Allonger uniquement le fondu a laissé 16 dépassements. La candidate reporte la création des surfaces 3D jusqu’au premier survol et synchronise le fondu avec le déplacement à haute fréquence. Les contrôles vérifient le premier survol et la place réservée aux deux légendes. Les pics persistent et le 95e centile varie selon la série. À confirmer au premier plan avec de vraies jaquettes.

### Coût du bandeau seul

Quatre processus séparés dans l’ordre avant, après, après, avant. Chaque processus effectue 12 cycles de 8 rendus hors écran, avec les mêmes statistiques et sans collecte ETW. Après fermeture, le bandeau libère la fenêtre native et la surface de dessin.

| Mémoire en Mio | Avant, début → fin | Candidate, début → fin |
|---|---|---|
| Résidente | 38,9 → 63,2 et 38,9 → 63,3 | 38,0 → 59,9 deux fois |
| Privée | 11,9 → 23,1 deux fois | 11,2 → 21,8 et 11,1 → 21,8 |

La hausse résidente après les cycles passe de 24,3–24,4 à 21,9 Mio, soit environ 10 % de moins. Elle inclut aussi l’initialisation du rendu. Cette différence ne suffit pas à caractériser une fuite.

### Path of Exile 2 en partie réelle

Radeon RX 7900 XT, écran 280 Hz, superposition YouTube signalée en parallèle. L’instance installée reste ouverte avec son bandeau désactivé. Les copies Release utilisent un profil isolé, sans tableau de bord, et une session ETW distincte. La collecte reste active même bandeau fermé. Seuls les temps de trame du processus de jeu sont retenus, avec le jeu au premier plan et le bandeau dans l’état attendu. YouTube peut toujours solliciter le GPU.

7 puis 11 périodes de 45 s, alternativement sans puis avec bandeau, soit 13 min 30 s programmées. Exclusion des trois premières secondes environ de chaque période. Les valeurs ne mesurent donc pas la saccade éventuelle à l’activation. Les FPS correspondent au nombre d’intervalles divisé par leur durée cumulée et le 1 % low à 1 000 divisé par le 99e centile en ms.

| Série | Bandeau | Intervalles | Durée retenue | FPS | 1 % low |
|---|---|---:|---:|---:|---:|
| Initiale | Fermé | 18 789 | 164,6 s | 114,12 | 87,14 |
| Initiale | Affiché | 11 035 | 94,7 s | 116,53 | 102,26 |
| Optimisée | Fermé | 24 252 | 249,6 s | 97,18 | 80,35 |
| Optimisée | Affiché | 20 672 | 209,7 s | 98,56 | 65,35 |
| Optimisée, 8 dernières périodes | Fermé | 15 603 | 165,9 s | 94,03 | 80,98 |
| Optimisée, 8 dernières périodes | Affiché | 16 115 | 168,6 s | 95,60 | 73,87 |

Les huit dernières périodes évitent les compilations et contrôles WPF locaux. Sur cet extrait équilibré, 62 intervalles dépassent 16 ms sans bandeau et 118 avec. Parmi ces 118 intervalles, 89 se concentrent dans une période dont le 1 % low tombe à 26,69 FPS. Les scènes diffèrent et le parcours n’est pas reproductible. Impossible d’attribuer cet écart au bandeau ou de conclure à un gain de FPS.

À 300 s, après trois cycles et bandeau fermé, la mémoire résidente passe de 108,1 à 92,8 Mio, la privée de 53,5 à 41,1 Mio et les allocations managées cumulées de 28,2 à 17,3 Mio. À 495 s, la copie optimisée atteint 103,2 Mio résidents et 51,6 Mio privés, puis 101,5 et 49,7 Mio après 12 s de repos. L’enregistrement des trames contribue aux allocations. Le maintien sous 100 Mio sur la durée reste à vérifier.

## 2.27 • cadence, bibliothèque et fermeture du bandeau

Essais locaux Release depuis `799b0de`, Radeon RX 7900 XT, écran à 280 Hz. Cyberpunk était fermé. Les copies instrumentées utilisent des données fictives et une session ETW séparée de l’instance installée.

### Jaquette 3D et transitions

Sur une période de 3,57 ms, le filtre précédent rejetait les rappels espacés de moins de 3,55 ms. Un léger décalage pouvait donc interrompre les mises à jour WPF. Sur la même jaquette animée de 240 × 360 sans ombre, le 95e centile des intervalles entre rappels était de 17,08 puis 16,44 ms avec le filtre initial. Entre ces deux essais, relâcher le seuil ou animer simultanément une opacité à 280 Hz donnait environ 3,8 ms. Une minuterie plus précise seule n’a pas résolu le problème.

Au-dessus de 60 Hz, la vitrine utilise maintenant le même seuil de demi-période que la manette du mode canapé. La vitesse dépend toujours du temps écoulé. Les deux séries finales de 3,2 secondes à la fréquence du moniteur donnent 4,05 et 4,06 ms au 95e centile, sans intervalle supérieur à 16 ms. Ces mesures portent sur le dispatcher WPF, pas sur les images physiques de la dalle. Le plafond de la fenêtre principale reste à 60 Hz.

Sur deux séries de 16 transitions alternant une surface unie et la bibliothèque, le 95e centile des intervalles WPF dans les 190 premières ms atteint 4,28 et 4,30 ms. Il reste respectivement 11 et 10 intervalles supérieurs à 16 ms. Avant virtualisation, la première mise en page pouvait dépasser la durée entière de l’animation.

### Fenêtre principale et mémoire

Deux copies d’AstraHub.exe avec point d’entrée instrumenté, sans démarrage des intégrations externes. Le parcours ouvre Accueil, effectue trois passages vers Jeux avec 2 000 jeux fictifs, active le suivi et le bandeau, masque la fenêtre pendant cinq secondes, ferme le bandeau et mesure la mémoire 8,8 secondes après fermeture. La durée couvre la navigation et UpdateLayout, sans attendre la fin de l’animation. Les chiffres de mémoire concernent tout le processus.

| Mesure | Référence | Nouvelle version | Répétition |
|---|---:|---:|---:|
| Première mise en page de Jeux | 3 958 ms | 147 ms | 137 ms |
| Deux retours sur Jeux | 3 108 et 2 641 ms | 84 et 96 ms | 108 et 95 ms |
| RAM résidente après fermeture et attente | 732,1 Mio | 192,2 Mio | 183,1 Mio |
| Mémoire privée au même instant | 722,2 Mio | 128,8 Mio | 120,7 Mio |

La grille et la liste ne matérialisent que les rangées proches du défilement et conservent le focus clavier. Le nettoyage prévu en arrière-plan, auparavant abandonné pendant les mesures, est repris cinq secondes après leur arrêt si la fenêtre reste masquée et sans partie active. Un retour anticipé a annulé la collecte lors du second essai.

Le bandeau natif réutilise sa surface à dimensions constantes et la libère au masquage. Lors de cinq cycles séparés avec suivi ETW réel et chiffres simulés hors écran, la RAM résidente finale avec la bibliothèque ouverte est passée de 448,6 à 175,5 Mio. Sans bibliothèque, elle est passée de 134,3 à 139,3 Mio. Aucun gain du bandeau seul n’est démontré. Un essai de collecte systématique des jeunes générations a été écarté faute de gain résident. La validation en jeu reste à faire.

## 2.27 • jaquettes et animations

Comparaison locale à partir de `a4a5c8b` sur Radeon RX 7900 XT, écran réglé à 280 Hz. Pour répéter le microtest, définir `ASTRA_BENCH_COVERS=1` dans le processus lançant `dotnet run --project AstraHub.WindowsChecks -c Release`. Le premier passage sert à la chauffe.

| 10 000 lectures de la même jaquette PNG en cache, largeur 360 px | Avant | Après |
|---|---:|---:|
| Allocations gérées du fil de test, par série chaude | 3 680 000 octets | 0 octet |
| Durée des deux séries chaudes | 560 et 544 ms | 278 et 276 ms |

La clé structurée évite de reconstruire une chaîne. La vérification de la date du fichier suffit normalement à détecter son absence. Les tests couvrent suppression, modification, axe de décodage et densité. Après 80 copies, le cache conserve environ 47,5 Mio de pixels, puis 7,4 Mio en arrière-plan et zéro après libération. Les plafonds restent identiques. Les allocations évitées ne mesurent pas la mémoire résidente.

Le reflet différé ou en cours est annulé à la pause, au masquage et au déchargement. Le zoom de la vitrine se détache des événements de la fenêtre quand la vue Émulateurs est déchargée. Le contrôle automatique vérifie les horloges du reflet directement. Compter les rappels globaux de `CompositionTarget.Rendering` ne suffit pas, car l’observateur lui-même entretient ces rappels.

### Contrôle local du rendu

Deux copies Release instrumentées d’AstraHub.exe, avec point d’entrée de mesure, répertoire temporaire et services de démarrage écartés. Le parcours charge 2 000 jeux synthétiques partageant un PNG, vérifie les 10 résultats de la recherche « Test 199 », ouvre Émulateurs, puis affiche une jaquette de 240 × 360 sans ombre, MaxRate 280. Les deux copies terminent normalement après initialisation du contexte de synchronisation WPF dans la sonde. À 300 ms du masquage, le déplacement du reflet était toujours animé sur la référence. Il revient à −1 sans horloge active sur la nouvelle version.

Vérifier l’état d’alimentation de l’écran en plus de la fréquence configurée. En veille, les médianes de rendu animé atteignaient environ 104 ms, même sur un fondu 2D et malgré le focus. Avec l’affichage confirmé allumé au début et à la fin, les deux fenêtres actives en niveau graphique 2 donnent les intervalles suivants entre rappels WPF sur deux périodes de trois secondes.

| Jaquette animée | Médianes | 95es centiles |
|---|---|---|
| Référence | 5,23 et 5,23 ms | 19,55 et 20,41 ms |
| Nouvelle version | 5,25 et 5,33 ms | 19,57 et 19,54 ms |

La nouvelle série inclut deux contrôles intermédiaires, image 2D et jaquette immobile, avant de réafficher la jaquette animée. Le rendu logiciel limité à cette fenêtre atteint 22,88 ms de médiane. Aucun changement de mode de rendu dans le produit. Ces essais courts ne démontrent ni accélération visible ni cadence physique de 280 images par seconde. Les intervalles longs restent à étudier.

## 2.27 • première étape, minuteries et capteurs

Base `efbd0cc`. La minuterie de cinq secondes du journal s’arrête quand le journal est désactivé et qu’aucune partie ne reste à clôturer. Reprendre le journal réinitialise son horloge. La partie déjà suivie continue d’alimenter son rapport après la mise en pause.

Le journal et le tableau de bord utilisent un même lecteur de puissance synchronisé. Le journal réutilise un relevé de moins d’une seconde ou exactement une seconde si la charge est complète ou si la batterie fournit le total. Le tableau de bord peut réutiliser un relevé de moins de 200 ms. Les pics et les notifications du tableau de bord restent réservés aux mises à jour de la vue.

La sonde de saccades alterne deux tables de processus et conserve la chaîne du nom seulement si son contenu correspond toujours au même identifiant. Sur le même PC avec Cyberpunk 2077, après quatre lectures de chauffe, 24 appels de `StutterProbe.Sample` espacés de 260 ms, surveillance des shaders désactivée, ont alloué 1 137 648 octets puis 146 688 octets sur le fil de mesure (−87,1 %). Durée cumulée hors attente de 131,96 puis 116,69 ms. La population de processus et la charge système peuvent varier. Ce test ne mesure ni la RAM résidente ni un gain de FPS.

Contrôle intégré de 100 s sur Cyberpunk, exécutable Release et profil temporaire. Journal désactivé au départ, minuterie arrêtée. À la réactivation, une partie est détectée. Sa mesure continue pendant une pause du journal, sans doublon à la reprise. Fermeture normale avec un rapport de 85 s, 100,87 FPS, 92,64 FPS en 1 % low et 57 °C maximum pour le GPU. Les contrôles Windows couvrent également 50 pauses et reprises, la réutilisation des noms et les limites de fraîcheur de la puissance.

## 2.26 • audit de performance

Base étudiée, 2.25. Les fréquences ci-dessous sont celles du code. Elles ne permettent pas de déduire un gain de FPS ou une consommation sur un PC de jeu.

## Démarrage WPF avec précompilation, 18 décembre 2026

La publication Release autonome en fichier unique pour win-x64 active ReadyToRun. Les réglages sont lus pendant la création de l’application WPF pour une nouvelle session normale. La relance après incident attend toujours la fin de la session précédente. La bibliothèque est lue après acquisition du verrou, puis appliquée sur le fil WPF avant la restauration des profils. L’écriture des réglages et le chargement du thème se chevauchent.

Les jaquettes récentes montrent immédiatement leur image arrondie. La première entrée du pointeur crée la scène 3D qui reste disponible pour la sortie du pointeur et les survols suivants. Le démarrage avec fenêtre laisse 500 ms avant l’analyse automatique de la bibliothèque. Le démarrage en arrière-plan conserve l’analyse immédiate. Si aucune pochette ne nécessite de recherche, la fusion évite une deuxième écriture de la bibliothèque.

### Comparaison avec 398cddf sur le même PC

Profils temporaires et signaux séparés, sans intégration navigateur, sans élévation ni recherche dans les boutiques. Les deux bibliothèques contiennent 80 jeux manuels et les mêmes images synthétiques. Ordre AB puis ABBA BAAB ABBA. Le premier lancement de chaque version est séparé des six suivants. Les mesures ci-dessous sont les médianes de ces six relances en millisecondes.

| Mesure | Référence | Nouvelle version |
|---|---:|---:|
| Du début du XAML de la fenêtre au retour de Show | 436 | 358,5 |
| Création du processus → ContentRendered | 822,5 | 638 |
| Lancement → accueil accessible | 932 | 677 |
| Lancement → première ouverture de Jeux | 1 329 | 1 051,5 |

Le relevé historique de 527 ms pour la fenêtre provient d’une autre série. La comparaison alternée donne une baisse de 77,5 ms sur ce segment. Les sondes internes s’arrêtent au premier ContentRendered. Depuis un processus externe, Windows UI Automation cherche le texte d’accueil puis sélectionne Jeux et attend le sélecteur Bibliothèque, avec interrogation toutes les 10 ms. Cette dernière mesure ne couvre pas le décodage de toutes les jaquettes.

L’accueil a été détecté en 694, 685, 681, 673, 665 et 672 ms après échauffement. Au premier lancement de la série, il a fallu 778 ms contre 1 037 ms pour la référence. Les résultats ne garantissent pas 750 ms après redémarrage de Windows, avec demande UAC, analyse Steam ou profil personnel. La précompilation augmente la taille de l’exécutable isolé d’environ 65 Mio avant compression de l’installateur.

### Contrôle de la publication sans sondes internes

Sur la copie isolée sans instrumentation WPF, le premier démarrage du parcours complet a pris 951 ms avec les délais d’interrogation habituels du script. Après les contrôles de rendu et de réduction, six relances normales mesurées à 10 ms d’intervalle d’interrogation ont donné 651, 637, 633, 627, 633 et 615 ms, soit 633 ms en médiane. Le moteur sans tableau de bord a occupé 97,1 Mio résidents et 34,4 Mio privés au relevé court. La réduction classique après navigation a donné 239,2 Mio résidents au troisième relevé.

## Profil du démarrage et transitions sur écran 280 Hz, 18 décembre 2026

Essais locaux sur Radeon RX 7900 XT, écran actif vérifié à 2560 × 1440 et 280 Hz. Exécutable autonome Release, sans élévation, avec 80 jeux et jaquettes synthétiques, données et signaux isolés comme dans le comparatif ci-dessous. Les sondes de temps et de capture étaient limitées aux copies temporaires. La fenêtre était active et WPF indiquait le niveau graphique 2.

### Où passe la première seconde

Sept lancements de la référence 900af53. Horloge haute résolution, origine estimée par la date de création du processus. La médiane de création du processus à l’événement WPF `ContentRendered` atteint **1 005 ms** (910 à 1 056 ms). Cet événement diffère de la détection de l’accueil par UI Automation. Les médianes de chaque intervalle ne s’additionnent pas exactement.

| Intervalle | Médiane |
|---|---:|
| Création du processus → Main | 58 ms |
| Main → entrée dans OnStartup | 73 ms |
| Initialisation, réglages, thème, bibliothèque et récupération avant le moteur | 209 ms |
| Démarrage du moteur et préparation de la fenêtre avant le XAML | 33 ms |
| Initialisation XAML et fin du constructeur de la fenêtre | 171 ms |
| Affichage de la fenêtre, accueil et mise en page inclus | 350 ms |
| Création de l’icône et du menu de notification | 71 ms |
| Icône prête → premier ContentRendered | 34 ms |

La construction et l’affichage de la fenêtre occupent ensemble 527 ms en médiane. Le chargement de la bibliothèque représente environ 39 ms dans les 209 ms de préparation. Ces durées incluent l’attente du système et la compilation à la volée. La seconde série, après modification des transitions, donne 896 ms jusqu’à ContentRendered. Les séries étant successives, cet écart ne démontre pas une accélération du lancement.

### Fluidité des changements de page

À 280 Hz, un rafraîchissement dure 3,57 ms. La consigne WPF par défaut mesurée est de 60 images/s. La nouvelle version adapte uniquement les transitions de pages et d’onglets à la fréquence du moniteur de la fenêtre, jusqu’à 280 Hz, sur matériel de niveau 2 et hors rendu logiciel. Le cache graphique de la page évite de redessiner systématiquement les jaquettes 3D pendant le mouvement. Il est détaché à la fin de la transition, y compris après des navigations rapprochées.

Intervalles médians entre changements de la position verticale de la page, mesurés dans `CompositionTarget.Rendering` sans capture Windows. Chaque série comporte six transitions d’échauffement exclues, puis des cycles Jeux → Performances → Accueil espacés d’au moins 425 ms. Quatre passages par page pour chaque consigne de référence et douze par page sur la version intégrée.

| Page | Référence à 60 | Essai à 280 sans cache | Version intégrée à 280 avec cache |
|---|---:|---:|---:|
| Jeux | 43,7 ms | 43,9 ms | 10,5 ms |
| Performances | 16,5 ms | 6,0 ms | 10,4 ms |
| Accueil | 15,3 ms | 15,5 ms | 10,5 ms |

Sur l’ensemble des pages, le 95e centile des intervalles WPF est passé de 45,5 à 24,6 ms. Les transitions de Jeux restent irrégulières. Lors d’une seconde passe, Windows Graphics Capture a fourni les horodatages de la seule fenêtre de test, sans sauvegarde d’image. Sur les 190 premières millisecondes de chaque transition, l’intervalle médian entre trames capturées est passé de 27,0 à 21,4 ms. Cette mesure inclut le coût de la capture. Ni les positions WPF ni les trames capturées ne mesurent directement la présentation physique de la dalle. Aucun résultat à 280 images/s soutenues, ni gain de FPS en jeu, n’est établi.

## Démarrage et navigation, essais Windows de la 2.26

L’accueil s’affiche sans fondu initial. Les onglets utilisent une seule transition à la fois, avec un fondu de 140 ms et un déplacement de 8 pixels indépendants de la résolution sur 190 ms. Ces transitions respectent le réglage d’animation de Windows. La bibliothèque compare les données de tri, de filtrage et du journal avant de réaffecter le tri WPF. Les cartes restent en place lors d’un retour sans changement.

La recherche du dossier Steam rejoint l’analyse en tâche de fond. Au lancement avec fenêtre, le dispatcher donne la priorité au rendu sur les analyses automatiques. La protection et la récupération de session restent immédiates. Les choix d’alimentation sont préparés à la première ouverture du panneau. Le menu de notification détermine le jeu à reprendre à son ouverture, avec un seul parcours du journal et de la bibliothèque.

### Comparaison locale avec 3f12d5f

Deux exécutables autonomes win-x64, chacun avec 80 jeux fictifs illustrés, un profil temporaire et des signaux isolés. Synchronisation des extensions, recherche des boutiques, téléchargement des jaquettes, gestion automatique des émulateurs et mises à jour désactivés. Après échauffement, quatre lancements de chaque version dans l’ordre ABBA BAAB, trois cycles Jeux → Performances → Accueil par lancement. Attente de 450 ms après détection de chaque page. Les valeurs sont des médianes en millisecondes.

| Mesure | Référence | 2.26 | Observations par version |
|---|---:|---:|---:|
| Lancement jusqu’à l’accueil accessible | 1 051 | 1 035 | 4 |
| Retour dans Jeux | 249 | 104,5 | 8 |
| Retour dans Performances | 69,5 | 81,5 | 8 |
| Retour dans Accueil | 58,5 | 68 | 8 |
| Transition principale proche de son état final | 271,5 | 142,5 | 36 |

Les retours excluent le premier cycle et incluent Windows UI Automation. Pour la dernière ligne, une sonde temporaire dans les deux copies chronomètre depuis la demande de page jusqu’au premier événement `CompositionTarget.Rendering` avec une opacité du conteneur principal d’au moins 99 % et un déplacement résiduel inférieur à 0,5 unité. Le raccourcissement volontaire des animations contribue à ce résultat. Cette mesure inclut le premier cycle et ne mesure ni les FPS ni la présentation physique par le moniteur.

Le gain sur le retour dans Jeux est net. Les deux autres pages sont un peu plus lentes à détecter sur ce parcours. Les plages de démarrage se recouvrent, sans accélération démontrée. Un prototype qui préparait l’accueil avant l’événement Loaded a été écarté après un second essai alterné (1 068,5 ms contre 1 031,5 ms pour la référence). Les essais ne couvrent pas les lancements après redémarrage de Windows ni une vraie bibliothèque Steam.

## Moteur sans tableau de bord, essais Windows du 17 décembre 2026

Le mode `--background` démarre les services et l’icône dans un seul processus. La boucle de messages WPF reste présente. Le tableau de bord, les ressources XAML et le thème sont chargés à la demande. Les commandes de réouverture, de sortie et de bascule de l’overlay passent par une fenêtre native invisible. La réduction classique garde les pages. Pour repartir sans tableau de bord, quitter AstraHub puis le relancer avec `--background`.

Essai local Release avec 80 jeux et jaquettes synthétiques, profil et signaux isolés, sans synchronisation des extensions, recherche des boutiques, mise à jour ni gestion automatique des émulateurs. Après 64 cycles Jeux → Performances → Accueil, on réduit la fenêtre pendant 15 secondes puis on relance le moteur seul avec le bouton du prototype 95834c3, retiré depuis pour simplifier les paramètres.

| État du processus | Mémoire résidente | Mémoire privée |
|---|---:|---:|
| Fenêtre réduite, dernier relevé | 239,6 Mio | 154,4 Mio |
| Moteur relancé, moyenne de 60 relevés espacés de 5 s | 88,2 Mio | 22,9 Mio |
| Moteur relancé, plage observée | 87,0 à 93,4 Mio | 22,0 à 28,6 Mio |

L’essai long a précédé l’extraction du démarrage des services dans `BackgroundEngine`. Un second essai court avec cette classe et les mêmes 80 jeux donne 86,8 Mio résidents après 15 s. Le binaire autonome win-x64 sur profil neuf donne 89,7 Mio avant ouverture. Sur une copie de test, ouvrir et refermer l’overlay avant l’accueil laisse 147,5 Mio résidents au premier relevé. La création de fenêtres peut donc dépasser le budget même après fermeture.

Le seuil concerne les échantillons du moteur au repos. Les pics entre relevés, les parties réelles, les bibliothèques personnelles et les sessions de plusieurs heures restent à mesurer. La mémoire privée et la mémoire résidente se recouvrent et ne s’additionnent pas.

## Travail suspendu ou différé

| Composant | Comportement observé en 2.25 | Modification proposée |
|---|---|---|
| GameStats | Réveil toutes les 500 ms même sans demande, avec construction de la liste des parties | Arrêt après le premier constat d’inactivité. Réveil lors d’une partie, d’une demande de mesures ou d’un changement de réglage |
| EmuWatcher | Détection après 15 s puis toutes les 15 min et après modification des dossiers | Report du démarrage des analyses automatiques si une partie est détectée. Regroupement des demandes, priorité à la plus complète |
| SystemMonitor et DiskMonitor | Première lecture possible avant la construction de la fenêtre | Minuteries initialement arrêtées, activation selon la visibilité réelle |

L’affichage en jeu, SmartCap et les tests précis conservent leurs demandes de mesures indépendantes. Le report des analyses ne coupe pas une analyse déjà démarrée. Quand le journal est désactivé, un jeu lancé hors d’AstraHub peut échapper à la détection.

## Mesures reproductibles

Le contrôle Windows vérifie que le compteur de GameStats reste stable pendant trois secondes sans partie ni client. Les chiffres de mémoire et de CPU concernent le processus de contrôle, avec les ressources WPF chargées. Ils ne représentent pas une session complète d’AstraHub.

Pour comparer les versions sur une machine de jeu, conserver la même bibliothèque, le même pilote et les mêmes options. Répéter trois fois chaque scénario après une minute de stabilisation.

1. Mesurer cinq minutes sur le tableau de bord, puis cinq minutes dans la zone de notification.
2. Relancer la même scène de jeu, une fois avec les mesures désactivées et une fois avec l’affichage en jeu. Vérifier la réactivation après Alt+Tab.
3. Relever le temps processeur du processus, sa mémoire privée et résidente, l’activité GPU par moteur, les temps de trame et les 1 % low. Comparer les médianes et la dispersion.
4. Ajouter une ROM pendant la partie. Vérifier que la recherche différée se termine après la fermeture du jeu et qu’une seule notification est émise.
5. Contrôler les objets conservés après vingt ouvertures et fermetures de la bibliothèque, du tableau de bord et de la vue des émulateurs.

## Essais locaux de la 2.26 avec 80 jeux

Les cartes de 128 et 140 DIP partagent des images de 240 pixels de large jusqu’à 150 % de mise à l’échelle, 300 jusqu’à 200 % et 360 au-delà. La densité est lue lors de la conversion de la jaquette. Le cache passe de 48 à 8 Mio quand la fenêtre est réduite ou masquée, sauf si le mode canapé est actif. Les images encore affichées ou référencées par les pages peuvent rester en mémoire. Les capteurs de batterie démarrent quand le dispatcher WPF atteint la priorité ApplicationIdle.

Deux passages par version sur le même PC Windows, dans les ordres référence → modification puis modification → référence. Copies Release avec dossier de données et identifiants d’instance isolés, sans élévation. Réglages du scénario de bureau, 80 jeux manuels fictifs avec chacun une image PNG unie de 360 × 540 pixels. Après huit cycles Jeux → Performances → Accueil, relevé du troisième échantillon de cinq secondes en fenêtre réduite, puis restauration, fermeture et relance.

| Version | Accueil (ms) | Résidente après 24 navigations (Mio) | Résidente réduite (Mio) | Privée réduite (Mio) | Relance (ms) |
|---|---:|---:|---:|---:|---:|
| 16fe6ee, essai 1 | 1 532 | 400,6 | 327,8 | 289,5 | 1 068 |
| Modifiée, essai 1 | 1 398 | 334,1 | 326,3 | 251,4 | 995 |
| Modifiée, essai 2 | 1 274 | 333,3 | 320,0 | 241,4 | 905 |
| 16fe6ee, essai 2 | 1 233 | 407,0 | 394,6 | 358,7 | 903 |

La mémoire privée réduite est plus basse lors des deux essais. La dispersion de la référence et le faible nombre de passages empêchent de chiffrer un gain typique. Le second passage de référence a coïncidé avec d’autres contrôles .NET. Aucun gain de démarrage établi. Ces essais courts ne couvrent ni la zone de notification sur cinq minutes, ni les performances en partie, ni une bibliothèque personnelle.

## Retour depuis la zone de notification en 2.26

Après la relance normale, le scénario Windows active la fermeture vers la zone de notification dans le profil jetable. Deux fois de suite, il ferme la fenêtre, vérifie que le processus reste vivant sans fenêtre principale visible pendant cinq secondes, puis relance l’exécutable. Le deuxième processus doit se terminer et le premier doit de nouveau afficher l’accueil. Enfin, la commande de sortie explicite doit fermer proprement l’instance initiale. Ce test contrôle le comportement de la fenêtre et du processus. Il ne clique pas sur l’icône de notification.

Essai local sur le code applicatif de `1845b06`, en Release avec profil vide, verrou et messages d’instance isolés. Les deux retours ont réussi.

| État | Résidente (Mio) | Privée (Mio) |
|---|---:|---:|
| Fenêtre réduite après 24 navigations, troisième relevé | 264,2 | 178,4 |
| Nouveau processus masqué depuis l’accueil, premier cycle | 211,3 | 136,9 |
| Même processus masqué depuis l’accueil, deuxième cycle | 224,4 | 141,0 |

Les parcours diffèrent. On ne peut pas attribuer l’écart de mémoire à la seule façon de masquer la fenêtre. La cible de 100 Mo reste à atteindre.

## Recherche de fuites sur la 2.26

Le contrôle WPF garde le jeu et la cible du survol en vie. Il ouvre et retire 20 fiches et 20 jaquettes distinctes. Après traitement des événements WPF et collecte forcée dans le processus de contrôle uniquement, les références faibles permettent de compter les vues encore accessibles.

Avant correction, les gestionnaires de souris d’une cible persistante retenaient 20 jaquettes sur 20. Après désabonnement au déchargement, aucune jaquette ni fiche ne restait accessible. Le contrôle vérifie aussi le changement de cible et la reprise du survol au rechargement. Ce cas ciblé ne mesure pas la fréquence de cette situation en usage normal.

Sur le PC Windows, deux copies Release isolées ont effectué chacune 64 cycles Jeux → Performances → Accueil, avec 80 jeux fictifs illustrés et 450 ms de pause entre les pages. Le tableau compare les médianes de deux séries de 16 relevés, après huit cycles de chauffe. Les mesures portent sur le processus complet, sans collecte forcée. Des contrôles WPF distincts ont aussi tourné pendant les essais.

| Version | Cycles | Résidente (Mio) | Privée (Mio) | Handles Windows |
|---|---|---:|---:|---:|
| b26b22e | 9 à 24 | 325,45 | 449,95 | 1 464 |
| b26b22e | 49 à 64 | 319,35 | 440,90 | 1 455 |
| Survol corrigé | 9 à 24 | 329,35 | 441,65 | 1 467,5 |
| Survol corrigé | 49 à 64 | 322,55 | 437,20 | 1 461 |

Les médianes n’indiquent pas de hausse continue sur ce parcours. Après une minute en fenêtre réduite, le dernier relevé donne 309,6 Mio résidents et 227,7 Mio privés avant correction, puis 323,5 Mio résidents et 235,5 Mio privés après. Ces deux valeurs finales ont augmenté. Un seul passage par version ne permet pas d’attribuer cet écart au correctif ni d’exclure des fuites sur d’autres écrans.

## Mémoire après réduction et rendu logiciel

Une copie instrumentée a servi à isoler les coûts en cinq cycles avec 80 jeux illustrés. Fenêtre réduite, après collecte et finalisation des objets inaccessibles, elle occupait environ 197 Mio privés. Le retrait des cartes de la bibliothèque a ramené ce chiffre à 160 Mio, puis la libération des images du cache à 150 Mio. Retirer également les pages Jeux et Performances n’a récupéré qu’environ 1 Mio supplémentaire. Ces différences dépendent de l’ordre des opérations et des allocations natives de WPF. Elles ne constituent pas une ventilation exacte de la mémoire.

Le changement de mode graphique une fois la fenêtre réduite n’a pas libéré les ressources initialisées au démarrage. Avec le rendu logiciel dès le lancement, la même expérience s’est terminée autour de 74 Mio privés. Cette comparaison inclut les allocations de WPF et du pilote. Elle ne permet pas de les séparer.

### Comportement retenu

- Après trois secondes de réduction ou de masquage hors mode canapé actif, la fenêtre détache les cartes et vide le cache de jaquettes. La collection, le tri, la recherche, la position de défilement et la fiche ouverte sont conservés. Les cartes sont recréées quand la bibliothèque redevient visible.
- Après 500 ms supplémentaires, si la fenêtre est toujours en arrière-plan, le tas .NET occupe au moins 16 Mio engagés et le suivi de trames est inactif, une collecte compacte le tas une fois. Elle peut suspendre brièvement les fils .NET. Aucune purge de la mémoire des autres processus ou de la liste de veille de Windows.
- Le rendu accéléré reste le choix par défaut. Dans Paramètres → Fenêtre et affichage, activer **Rendu logiciel de l’interface** puis quitter complètement AstraHub et le relancer. Pour revenir au mode habituel, désactiver l’option et relancer. Le rendu logiciel peut coûter davantage de CPU lorsque la fenêtre est visible et diminuer la fluidité des animations.

### Essais sur le PC Windows

Même parcours sur 80 jeux fictifs illustrés, en Release avec profil et identifiants d’instance temporaires. Chaque essai long enchaîne 64 cycles Jeux → Performances → Accueil (192 navigations, 450 ms d’attente après chaque page), puis douze échantillons de cinq secondes en fenêtre réduite. Dernier relevé de chaque passage, en Mio.

| Version | Mémoire privée | Mémoire résidente |
|---|---:|---:|
| Référence ba40ea1 | 235,5 | 323,5 |
| Libération différée, rendu par défaut | 157,4 | 238,4 |
| Libération différée, rendu logiciel | 142,6 | 275,2 |

Un essai court en rendu logiciel (24 navigations, 25 secondes en réduction) a donné 78,7 Mio privés et 209,3 Mio résidents. Ce résultat sous 100 Mo privés ne se maintient pas sur le parcours long. Sur ce dernier, le rendu logiciel réduit la mémoire privée mais occupe davantage de mémoire résidente que le rendu par défaut. Les chiffres proviennent d’un passage par configuration et ne quantifient pas l’impact en jeu.

Les contrôles WPF vérifient la restauration de la recherche, du défilement, de la fiche ouverte et de la liste des jeux après modification de la collection en veille. Le parcours local en rendu logiciel a aussi conservé une recherche après une réduction de 400 ms puis une autre de six secondes.

### Isolation des essais locaux

Conserver la protection de `tools/Test-AstraHub.ps1` réservée aux machines GitHub jetables. Une redirection du dossier de données ne suffit pas à isoler une copie locale. Dans la copie temporaire, utiliser un dossier neuf, des identifiants de messages et de verrou distincts, et neutraliser au démarrage la synchronisation des extensions ainsi que l’enregistrement du pont navigateur. Vérifier ces précautions avant de lancer l’exécutable. Ne jamais adresser une demande de fermeture à l’instance installée.

## Points à mesurer ensuite

- Coût de la lecture de la catégorie GPU Engine et des capteurs de puissance avec le tableau de bord sur un second écran.
- Temps de décodage et mémoire des jaquettes sur une grande bibliothèque.
- Activité de PictureService avec le profil automatique et de PlayTracker pour les jeux lancés hors d’AstraHub.

## Parcours de l’application complète

Sur les machines Windows éphémères de GitHub, le script tools/Test-AstraHub.ps1 lance AstraHub.exe sans demande d’élévation avec un profil neuf. Les mises à jour, les recherches de jeux dans les boutiques, la gestion automatique des émulateurs et le téléchargement des jaquettes sont désactivés pour ce scénario. Le contrôle utilise Windows UI Automation depuis un processus distinct.

Le chronomètre de démarrage s’arrête quand le texte d’accueil devient accessible. Les huit cycles Jeux → Performances → Accueil mesurent le délai entre la sélection du bouton et la détection du repère de la page, avec le coût de l’automatisation. Ce délai ne mesure pas la fin de l’animation. La mémoire résidente et la mémoire privée sont relevées à chaque cycle. Trois échantillons de cinq secondes mesurent ensuite le CPU normalisé sur les processeurs logiques, fenêtre réduite. La fenêtre doit pouvoir revenir à l’écran et se fermer normalement.

Sur deux relances, le contrôle vérifie aussi l’activation du rendu logiciel dans les paramètres, sa persistance et le retour au réglage par défaut. Il s’applique au binaire compilé dans les pull requests et sur main, puis au binaire autonome avant publication. Les machines et pilotes varient entre exécutions. Les mesures sont indicatives. Les erreurs de navigation, la disparition du processus et les exceptions non gérées font échouer le contrôle.

Les tests WPF complémentaires chargent des jaquettes synthétiques, vérifient le cache partagé de 48 Mio estimés, et contrôlent l’arrêt et la reprise de l’animation 3D. Ce plafond concerne les références gardées par le cache. Les vues visibles peuvent conserver des images supplémentaires. La charge GPU et la fluidité sur écran à fréquence élevée restent à mesurer sur machine physique.

## 24/12/2026 : ce qu'AstraHub coûte lui-même, et ses modules étrangers

- Mesures en jeu d'AstraHub (trace des images, sonde des saccades, capteurs) sur le faux jeu, seize fils occupés, trois séries :
  -0,9 à -1,4 % d'images (± 0,7 à 2,3), +0,06 à +0,09 ms (± 0,06 à 0,16). Un relevé dure 3 à 4 ms, deux fois par seconde.
  Baisser la priorité de lecture n'apporte rien de mesurable : non gardé.
- La lecture des disques passait par les catégories de compteurs de .NET, qui font charger par Windows tous les modules de
  compteurs du PC : plus de soixante modules dans AstraHub (téléphonie, impression, recherche, .NET Framework). Elle lit
  maintenant les compteurs du noyau : aucun module étranger, mêmes valeurs (actif, Mo/s, temps d'accès, watts comparés).
- Plantage du 24/12 à 16:13 (débordement de mémoire, relevé dans l'interface joystick de Windows, 3 s après la fermeture du jeu) :
  non reproduit, cause non prouvée. Les deux suspects sont retirés : ces modules, et l'interface joystick quand aucune manette
  PlayStation n'est branchée. 40 s de relectures simultanées sous le tas de contrôle de Windows : aucun défaut, avant comme après.

## 24/12/2026 : Radeon Boost mesuré pendant les parties

`MotionGain` compare les images de chaque mouvement rapide de la vue à celles des moments immobiles voisins, avec et sans Radeon Boost.

**Est-ce juste ?** `AstraHub.WindowsChecks --parties 5000` invente 5 000 jeux dont le vrai effet est connu (cadence, scènes, combats, saccades, limites d’images, VSync, génération d’images, joueur) et les fait juger par la vraie classe. Deux tirages, 4 000 heures de jeu simulées :

| Vrai effet de Boost | Gain annoncé | Perte annoncée | Aucun écart |
|---|---:|---:|---:|
| Aucun (moins de 1 %) | 0,7 à 0,9 % | 0,5 à 0,7 % | 98,4 à 98,8 % |
| Gain de 1 à 5 % | 67 à 68 % | 0 % | 32 à 34 % |
| Gain de 5 % et plus | 98 % | 0 % | 2 % |
| Perte de 3 % et plus | 0 % | 96 à 97 % | 3 à 4 % |

Erreur habituelle : 0,4 point ; 2,7 points au pire dans 95 % des jeux. Le premier jet annonçait un gain sans partie de comparaison : 16 % de faux gains, car tourner la vue peut suffire à changer les images par seconde. Il faut maintenant toujours une partie sans Boost.

**Est-ce que l’écoute coûte des images ou du délai ?** Faux jeu 3D, écoute de la vue avec une souris à 8000 Hz qui ne s’arrête jamais (`--faux-jeu mesure <scène> leger <boucles> 8 rien,vue8000`), 8 comparaisons :

| Scène | FPS | Délai | Témoin (FPS) | Témoin (délai) |
|---|---:|---:|---:|---:|
| Carte au maximum, 142 FPS | −0,1 % (±0,1) | +0,01 ms (±0,02) | −0,1 % (±0,2) | +0,01 ms (±0,03) |
| Jeu sur 16 fils, 153 FPS | −0,1 % (±1,0) | −0,02 ms (±0,11) | −0,2 % (±0,9) | −0,01 ms (±0,07) |
| Processeur limitant, 210 FPS | −0,4 % (±0,6) | +0,02 ms (±0,03) | 0,0 % (±0,3) | 0,00 ms (±0,01) |

Aucun écart mesurable. Les messages de souris de ce banc sont envoyés à la seule fenêtre d’écoute ; aucun vrai jeu n’a servi ici.
