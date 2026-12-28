// AstraBlocker — réglages YouTube (chargé juste avant page.js, monde de la page).
// Tout ce qui est propre à YouTube est regroupé ici pour être mis à jour sans toucher au code :
// clés et textes des réponses du lecteur, motifs d'URL, sélecteurs du DOM, identités des clients
// utilisés pour redemander une réponse de lecteur bloquée, numéros de champs protobuf du relais SABR.
//
// Ce fichier est une copie de rechange : page.js embarque les mêmes valeurs en secours. Si une section
// est absente d'ici, le secours de page.js s'applique ; si une section est présente, elle remplace
// entièrement la section correspondante du secours (donc donne-la complète).
//
// Points les plus susceptibles de casser quand YouTube change (à vérifier en premier) :
//   1. selectors.* — les noms d'éléments Polymer (ytd-*, .ytp-*) changent parfois ;
//   2. sabr.* et relayProto.* — les numéros de champs protobuf du lecteur SABR ;
//   3. clients[].clientVersion — les anciennes versions finissent par être refusées ;
//   4. adKeys / adText — YouTube renomme parfois les champs de la réponse du lecteur.
window.__astraYtReglages = {
  // ── 1. Réponse du lecteur : clés qui trahissent la présence de pubs, et texte qui les trahit.
  // « adPlacements », « adSlots », « playerAds » : emplacements de pubs de la réponse.
  // « adBreakHeartbeatParams », « adBreakParams » : coupures publicitaires (mid-rolls).
  // « no_ads » : champ posé quand aucune pub n'est prévue. « bkaEnforcement » : application (bloqueurs).
  adKeys: ['adPlacements', 'adSlots', 'playerAds', 'adBreakHeartbeatParams', 'adBreakParams', 'no_ads'],
  adText: 'adPlacements|adSlots|playerAds|adBreak|bkaEnforcement|no_ads',

  // ── 2. Motifs d'URL utilisés par page.js.
  urls: {
    playback: '/videoplayback', // morceaux de vidéo (SABR) : le relais s'y branche.
    player: '/youtubei/v1/player?prettyPrint=false', // point d'entrée innertube : redemande d'une réponse de lecteur.
    playerPath: '\\/youtubei\\/v1\\/(player|next|reel|get_watch|navigation\\/resolve_url)', // réponses à nettoyer quand elles arrivent par fetch.
  },

  // ── 3. Sélecteurs du DOM (le point le plus fragile : l'interface Polymer de YouTube évolue).
  selectors: {
    player: '#movie_player, .html5-video-player',
    skip: '.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-ad-skip-button-modern, .ytp-ad-skip-button-slot button',
    enforcement: 'ytd-enforcement-message-view-model', // message « les bloqueurs de pub ne sont pas autorisés ».
    dialog: 'tp-yt-paper-dialog',
    backdrop: 'tp-yt-iron-overlay-backdrop',
    shortsInner: '#shorts-inner-container',
    shortsReel: 'ytd-reel-video-renderer',
    shortsAd: '#ads-overlay ytd-ad-slot-renderer, reels-ad-metadata-view-model',
    shortsVideo: 'ytd-shorts video',
    shortsUp: '#navigation-button-up button',
    shortsDown: '#navigation-button-down button',
    shortsHost: '#shorts-inner-container > div', // case d'un Short (identifiant numérique = sa position).
  },
  // Classes ajoutées au lecteur pendant qu'une pub passe.
  adClasses: ['ad-showing', 'ad-interrupting'],

  // ── 4. Clients utilisés pour redemander la réponse du lecteur quand le client web est « repéré »
  // (compte connecté + bloqueur détecté : YouTube renvoie alors une erreur de lecture à la place de la vidéo).
  // L'erreur est propre au client web ; les clients Android et iOS ne l'appliquent pas. Essayés dans l'ordre,
  // le premier qui renvoie une réponse jouable (statut « OK ») est retenu.
  // Mesuré le 25/12/2026 : iOS 20.10.4 donne encore les adresses directes des vidéos, indispensables ici. Les profils
  // récents (iOS 21.26.4, Android 21.26.364) ne les donnent plus : NE PAS « mettre à jour » cette version sans vérifier
  // que streamingData.adaptiveFormats contient des « url ». Android 19.44.38 est refusé (erreur 400), donc retiré.
  clients: [
    { clientName: 'IOS', clientVersion: '20.10.4', deviceMake: 'Apple', deviceModel: 'iPhone16,2', osName: 'iPhone', osVersion: '18.3.2.22D82' },
  ],

  // ── 5. Relais iOS pendant l'attente imposée par le serveur web (quand une vidéo devait commencer par une pub).
  relay: { clientName: 'IOS', clientVersion: '20.10.4', deviceMake: 'Apple', deviceModel: 'iPhone16,2', osName: 'iPhone', osVersion: '18.3.2.22D82' },
  relaySecours: { clientName: 'IOS', clientVersion: '21.26.4', deviceMake: 'Apple', deviceModel: 'iPhone16,2', osName: 'iPhone', osVersion: '18.3.2.22D82' }, // second essai.
  relayName: 5, // nom du client iOS dans le protobuf du corps de requête du lecteur.
  // Numéros de champs protobuf du corps de requête web, adaptés au serveur iOS.
  relayProto: { ustreamer: 5, context: 19, clientCtx: 1, clientName: 16, version: 17, osName: 18, osVersion: 19 },

  // ── 6. Protobuf SABR (les morceaux de vidéo sont transportés dans ce format binaire).
  // Les numéros sont des numéros de champs protobuf ; ils changent quand YouTube change son format.
  sabr: {
    media: [20, 21], // types de morceaux qui signalent qu'un morceau de vidéo est arrivé.
    gate: [57, 8, 5], // « consigne d'attente » : champ 57, premier octet 8, second 5.
    wait: 35, // morceau qui porte la durée d'attente.
    waitField: 4, // champ de cette durée (retiré avant de rendre la réponse au lecteur).
    waitStrip: 7, // champ retiré du morceau 35 avant de le rendre au lecteur.
    redirect: 43, // redirection vers un autre serveur iOS.
    redirectField: 1, // champ qui porte la nouvelle adresse.
    sabrErr: 44, // erreur SABR : le relais abandonne.
    strip: [57, 58], // jetons et état de protection propres à iOS, retirés avant de rendre au lecteur web.
  },

  // ── 7. Santé des couches (page.js) : jamais pire que sans bloqueur.
  // echecsMax : échecs de suite avant de mettre une couche à l'écart pour la session de l'onglet.
  // imageMs : son qui avance sans image décodée pendant ce temps = écran noir. blocageMs : lecture figée.
  // cacheMaxMs : âge maximal d'une réponse récupérée réutilisée (ses liens de vidéo expirent).
  sante: { echecsMax: 3, imageMs: 5000, blocageMs: 12000, cacheMaxMs: 3600000 },

  // ── 8. Pubs du fil : accueil, recherche, colonne « À suivre ».
  // feedAdKeys : emplacements de pub des données de YouTube, retirés avant l'affichage (feedPath : réponses visées).
  // adBadges : étiquettes exactes qui signalent une pub ; une case du fil qui en porte une est masquée.
  // badgeSel : où chercher ces étiquettes. feedItems : cases connues du fil. noItem : zones jamais masquées.
  feedAdKeys: ['adSlotRenderer', 'inFeedAdLayoutRenderer', 'promotedSparklesWebRenderer', 'promotedVideoRenderer', 'searchPyvRenderer', 'displayAdRenderer', 'compactPromotedItemRenderer', 'bannerPromoRenderer', 'statementBannerRenderer', 'brandVideoSingletonRenderer', 'brandVideoShelfRenderer', 'primetimePromoRenderer', 'movieOfferModuleRenderer', 'ticketShelfRenderer'],
  feedPath: '\\/youtubei\\/v1\\/(browse|search|next|reel|guide|get_watch)',
  adBadges: ['Sponsorisé', 'Sponsored', 'Annonce', 'Ad', 'Anzeige', 'Gesponsert', 'Patrocinado', 'Sponsorizzato', 'Gesponsord', 'Reklama', 'Реклама'],
  badgeSel: 'badge-shape, ytd-badge-supported-renderer, [class*="badge"], [class*="Badge"]',
  feedItems: 'ytd-rich-item-renderer, ytd-video-renderer, ytd-compact-video-renderer, ytd-grid-video-renderer, ytd-reel-item-renderer, yt-lockup-view-model, ytm-shorts-lockup-view-model, ytd-search-pyv-renderer, ytd-ad-slot-renderer, ytd-rich-section-renderer',
  noItem: '#movie_player, ytd-shorts, ytd-comments, #video-title, h3, ytd-channel-name, #channel-name, ytd-watch-metadata',
  shortsEssais: 3, // essais pour passer un Short publicitaire avant de se contenter de couper le son.

  // ── 9. Demande sans pub (premier choix) : marques (protobuf en base64) ajoutées à la fin de « params ».
  // Essayées dans l'ordre : après echecsMax échecs de suite, la suivante prend la place. Quand aucune ne marche, fond.js
  // cherche les nouvelles dans la liste publique d'uBlock Origin (quick-fixes.txt), et celle qui marche est retenue.
  // « @nom » : autre méthode que « params », écrite dans page.js (METHODES).
  demande: { marques: ['eAFgAQ', '-AIB', '2AUB', '@pyv', 'oAEBogYBLg', '@chaine'], echecsMax: 2 },

  // ── 10. Filet de sécurité : cadences.
  pollMs: 250, //intervalle de surveillance du lecteur.
  skipWindowMs: 800, // délai entre deux sauts de Short publicitaire.
  peekMax: 65536, // lecture maximale d'une réponse web pour déceler une attente sans retarder la vidéo.
};