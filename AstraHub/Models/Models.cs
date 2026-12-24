using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace AstraHub.Models;

public class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public enum GameSource { Steam, Dossier, Manuel, Epic, Gog, Ubisoft, Ea, BattleNet, Xbox }
public enum GamePriority { Normal, AboveNormal, High }
/// <summary>Profil de lancement d'un jeu PC (None : les réglages de l'utilisateur).</summary>
public enum LaunchProfile { None, Performance, Balanced, Quality }

/// <summary>Réglages propres à un jeu.</summary>
public class GameSettings
{
    public GamePriority Priority { get; set; } = GamePriority.Normal;
    /// <summary>Profil de lancement : réglages du jeu et du pilote.</summary>
    public LaunchProfile Profile { get; set; }
    public string LaunchArgs { get; set; } = "";
    /// <summary>Masque d'affinité CPU (bit n = cœur logique n). 0 = tous les cœurs.</summary>
    public ulong AffinityMask { get; set; }
    public bool BoostOnLaunch { get; set; }
    public bool FreeRamBeforeLaunch { get; set; }
    public bool RunAsAdmin { get; set; }
}

public class Game : Observable
{
    private string _name = "";
    private string _coverPath = "";
    private string _panorama = "";
    public string Panorama { get => _panorama; set => Set(ref _panorama, value ?? ""); }
    private bool _coverIsIcon;
    private bool _isRunning;
    private bool _hidden;
    private DateTime _lastPlayed;

    private string? _journalKey;
    public string Id { get; set { field = value; _journalKey = null; } } = "";
    internal string JournalKey => _journalKey ??= "pc:" + Id;
    public string Name { get => _name; set => Set(ref _name, value); }
    public GameSource Source { get; set; }
    public string InstallDir { get; set; } = "";
    public string ExePath { get; set; } = "";
    /// <summary>Exécutables du jeu détectés (utilisés pour la préférence GPU du boost).</summary>
    public List<string> Executables { get; set; } = new();
    public string SteamAppId { get; set; } = "";
    /// <summary>Identifiant du jeu chez son lanceur (Epic : espace:article:nom ; Ubisoft, GOG : numéro ; Battle.net : code du produit ; Xbox : paquet!application).</summary>
    public string StoreId { get; set; } = "";
    /// <summary>Arguments donnés par le lanceur (GOG), placés avant les options de l'utilisateur.</summary>
    public string StoreArgs { get; set; } = "";
    /// <summary>Dernière recherche de pochette par le nom (jeu installé hors de Steam) : une par mois au plus.</summary>
    public DateTime CoverSearched { get; set; }
    public string CoverPath { get => _coverPath; set => Set(ref _coverPath, value); }
    public bool CoverIsIcon { get => _coverIsIcon; set => Set(ref _coverIsIcon, value); }
    public bool CustomCover { get; set; }
    public bool CustomExe { get; set; }
    public bool CustomName { get; set; }
    public bool Hidden { get => _hidden; set => Set(ref _hidden, value); }
    public DateTime LastPlayed { get => _lastPlayed; set => Set(ref _lastPlayed, value); }
    public GameSettings Settings { get; set; } = new();
    /// <summary>Jeu d'émulateur en cours de lancement (jeu provisoire créé par le lanceur).</summary>
    [JsonIgnore] public string RomPath { get; set; } = "";

    [JsonIgnore] public bool IsRunning { get => _isRunning; set { if (Set(ref _isRunning, value)) Raise(nameof(StatusText)); } }
    /// <summary>Jeu Steam dont les actualités peuvent être lues.</summary>
    [JsonIgnore] public bool HasNews => Source == GameSource.Steam && SteamAppId.Length > 0;
    [JsonIgnore] public string SourceLabel => Source switch
    {
        GameSource.Steam => "STEAM", GameSource.Dossier => "DOSSIER", GameSource.Epic => "EPIC", GameSource.Gog => "GOG",
        GameSource.Ubisoft => "UBISOFT", GameSource.Ea => "EA", GameSource.BattleNet => "BATTLE.NET", GameSource.Xbox => "XBOX", _ => "MANUEL",
    };
    /// <summary>Lanceur du jeu, pour le journal et les sauvegardes (« PC » : dossier ou ajout manuel).</summary>
    [JsonIgnore] public string StoreName => Source switch
    {
        GameSource.Steam => "Steam", GameSource.Epic => "Epic Games", GameSource.Gog => "GOG", GameSource.Ubisoft => "Ubisoft Connect",
        GameSource.Ea => "EA app", GameSource.BattleNet => "Battle.net", GameSource.Xbox => "Xbox", _ => "PC",
    };
    /// <summary>Jeu d'un autre lanceur que Steam (Epic, GOG, Ubisoft, EA, Battle.net, Xbox).</summary>
    [JsonIgnore] public bool IsStore => Source is GameSource.Epic or GameSource.Gog or GameSource.Ubisoft or GameSource.Ea or GameSource.BattleNet or GameSource.Xbox;
    [JsonIgnore] public bool HasProfiles => Services.GameProfiles.Allowed(this);
    [JsonIgnore] public string ProfileText => Settings.Profile == LaunchProfile.None ? "Profil" : Services.GameProfiles.Name(Settings.Profile);
    [JsonIgnore] public string ProfileIcon => Services.GameProfiles.Icon(Settings.Profile);
    [JsonIgnore] public bool ProfileOn => Settings.Profile != LaunchProfile.None;
    public void NotifyProfile() { Raise(nameof(ProfileText)); Raise(nameof(ProfileIcon)); Raise(nameof(ProfileOn)); }
    [JsonIgnore] public string StatusText => IsRunning ? "En cours" : "";
}

/// <summary>Élément nommé activable (service, application, etc.).</summary>
public class NamedToggle : Observable
{
    private bool _enabled;
    private string _info = "";
    public string Name { get; set; } = "";
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    [JsonIgnore] public string Info { get => _info; set => Set(ref _info, value); }
}

public class BoostOptions
{
    public bool Adaptive { get; set; } = true;
    /// <summary>Pendant une partie : jeu jamais bridé par l'économie d'énergie (sa priorité n'est pas changée).</summary>
    public bool GameFocus { get; set; } = true;
    /// <summary>Pendant une partie : applications de fond en priorité basse.</summary>
    public bool BackgroundEco { get; set; } = true;
    /// <summary>Pendant une partie : liste de mémoire en attente vidée quand la mémoire libre devient basse (sans gain mesuré quand la mémoire ne manque pas).</summary>
    public bool StandbyPurge { get; set; }
    public bool PowerPlan { get; set; } = true;
    public bool GameMode { get; set; } = true;
    public bool DisableGameDvr { get; set; } = true;
    public bool GpuPreference { get; set; } = true;
    /// <summary>Réduction de la mémoire des processus à l'activation (sans gain mesuré quand la mémoire ne manque pas).</summary>
    public bool FreeRam { get; set; }
    public bool StopServices { get; set; } = true;
    public bool CloseApps { get; set; } = true;
    public bool RelaunchApps { get; set; } = true;
    /// <summary>Le Super Boost reste actif quand AstraHub est fermé, et reprend à son prochain démarrage.</summary>
    public bool KeepAfterExit { get; set; } = true;
    public List<NamedToggle> Services { get; set; } = new();
    public List<NamedToggle> Apps { get; set; } = new();
}

/// <summary>Liste de domaines publicitaires (fichier texte dans %LOCALAPPDATA%\AstraHub\adblock).</summary>
public class BlockList : Observable
{
    private bool _enabled = true;
    private int _count;
    public string Name { get; set; } = "";
    public string File { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public bool BuiltIn { get; set; }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public int Count { get => _count; set { if (Set(ref _count, value)) Raise(nameof(CountText)); } }
    [JsonIgnore] public string CountText => $"{Count:N0} domaines";
}

/// <summary>Règle du gardien de fenêtres : ferme les fenêtres correspondant au processus et/ou au titre.</summary>
public class PopupRule : Observable
{
    private bool _enabled = true;
    public string Process { get; set; } = "";
    public string TitleContains { get; set; } = "";
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    [JsonIgnore]
    public string Summary =>
        (string.IsNullOrWhiteSpace(Process) ? "Tout processus" : Process) +
        (string.IsNullOrWhiteSpace(TitleContains) ? "  ·  tout titre" : $"  ·  titre contenant « {TitleContains} »");
}

public class SecurityOptions
{
    public List<BlockList> Lists { get; set; } = new();
    public bool GuardEnabled { get; set; }
    public List<PopupRule> Rules { get; set; } = new();
}

/// <summary>Réglages d'image d'un profil. Les valeurs neutres ne modifient rien.</summary>
public class PictureValues
{
    public int Backlight { get; set; } = -1;        // luminosité du moniteur en % (DDC/CI) ; -1 = ne pas y toucher
    public int Brightness { get; set; }             // -50..50
    public int Contrast { get; set; } = 100;        // 50..150
    public int Gamma { get; set; } = 100;           // 60..160 ; au-dessus de 100 : tons moyens plus sombres
    public int Shadows { get; set; }                // 0..100 : éclaircit les zones sombres sans toucher au noir
    public int Temperature { get; set; } = 6500;    // 4000..10000 K
    public int Saturation { get; set; } = 100;      // 0..200 (pilote AMD)
    public int Hue { get; set; }                    // -30..30 (pilote AMD)
    public int Hdr { get; set; }                    // 0 = inchangé, 1 = activé, 2 = désactivé

    public PictureValues Clone() => (PictureValues)MemberwiseClone();

    [JsonIgnore]
    public bool IsNeutral => Backlight < 0 && Brightness == 0 && Contrast == 100 && Gamma == 100 && Shadows == 0
        && Temperature == 6500 && Saturation == 100 && Hue == 0 && Hdr == 0;
}

/// <summary>Surveillance de la consommation : alimentation du PC et prix de l'électricité.</summary>
public class PowerOptions
{
    /// <summary>Puissance de l'alimentation (W) ; 0 : non renseignée.</summary>
    public int PsuWatts { get; set; }
    /// <summary>Certification 80 PLUS : standard, bronze, silver, gold, platinum, titanium.</summary>
    public string Rating { get; set; } = "gold";
    /// <summary>Prix du kWh (€).</summary>
    public double PricePerKwh { get; set; } = 0.20;
}

/// <summary>Mises à jour d'AstraHub (releases GitHub).</summary>
public class UpdateOptions
{
    /// <summary>Recherche au démarrage puis toutes les 6 heures.</summary>
    public bool Check { get; set; } = true;
    /// <summary>Installation sans demander (jamais pendant une partie).</summary>
    public bool Auto { get; set; }
    /// <summary>Version que l'utilisateur a choisi d'ignorer.</summary>
    public string Skipped { get; set; } = "";
    public DateTime LastCheck { get; set; }
}

/// <summary>Annonce d'un nouveau BIOS pour la carte mère : AstraHub prévient, puis ouvre la page du fabricant.</summary>
public class BiosOptions
{
    public bool Notify { get; set; } = true;
    /// <summary>Version que l'utilisateur a ignorée, ou dont il a déjà ouvert la page.</summary>
    public string Skipped { get; set; } = "";
    /// <summary>Dernière version annoncée, et date avant laquelle elle ne l'est plus (« Plus tard »).</summary>
    public string Told { get; set; } = "";
    public DateTime Remind { get; set; }
    public DateTime LastCheck { get; set; }
    /// <summary>Carte mère du dernier passage, et le nom de sa page sur le site qui suit les BIOS.</summary>
    public string Board { get; set; } = "";
    public string Page { get; set; } = "";
}

/// <summary>Sauvegardes des jeux : copie automatique, dossier des archives, choix par jeu.</summary>
public class SavesOptions
{
    /// <summary>Copie après chaque partie (archive ajoutée seulement si quelque chose a changé).</summary>
    public bool Auto { get; set; } = true;
    /// <summary>Dossier des archives ; vide : Documents\AstraHub\Sauvegardes.</summary>
    public string Folder { get; set; } = "";
    /// <summary>Versions gardées par jeu.</summary>
    public int Keep { get; set; } = 10;
    /// <summary>Au-delà, un jeu n'est pas copié (Mo).</summary>
    public int MaxMb { get; set; } = 2048;
    /// <summary>Liste publique des emplacements (téléchargée).</summary>
    public bool UseList { get; set; } = true;
    /// <summary>Dossiers choisis par l'utilisateur (clé du jeu → dossiers).</summary>
    public Dictionary<string, List<string>> Custom { get; set; } = new();
    /// <summary>Jeux exclus de la copie automatique.</summary>
    public List<string> Excluded { get; set; } = new();
}

/// <summary>Onglet Dyson : catégories cochées par l'utilisateur et critères des fichiers oubliés.</summary>
public class DysonOptions
{
    public bool Deep { get; set; }
    public Dictionary<string, bool> Checked { get; set; } = new();
    public int Months { get; set; } = 6;
    public int MinMb { get; set; } = 50;
}

public class PictureOptions
{
    public string Active { get; set; } = "defaut";
    /// <summary>Profils retouchés par l'utilisateur (identifiant du profil → valeurs).</summary>
    public Dictionary<string, PictureValues> Custom { get; set; } = new();
    /// <summary>Le profil d'image reste appliqué après la fermeture d'AstraHub et revient à chaque démarrage.</summary>
    public bool KeepAfterExit { get; set; } = true;
    public bool UseBacklight { get; set; } = true;
    public bool KeepApplied { get; set; } = true;
    public bool FpsOnGameLaunch { get; set; }
    /// <summary>Profil Fidèle : HDR voulu par l'utilisateur pour un jeu (identifiant du jeu → HDR), retenu quand il bascule le HDR en jeu.</summary>
    public Dictionary<string, bool> HdrGames { get; set; } = new();
    /// <summary>Auto IA : HDR voulu pour une appli (exécutable en minuscules → HDR), retenu quand l'utilisateur bascule le HDR avec elle au premier plan.</summary>
    public Dictionary<string, bool> HdrApps { get; set; } = new();
}

public class LatencyOptions
{
    /// <summary>Pendant la partie : jeu prioritaire et jamais bridé, applications de fond en retrait.</summary>
    public bool GameFocus { get; set; } = true;
    /// <summary>Pendant la partie : minuteur de Windows à 0,5 ms (autorisation globale sur Windows 11, après redémarrage).</summary>
    public bool TimerResolution { get; set; } = true;
    /// <summary>Souris, clavier et manettes USB jamais mis en veille sélective.</summary>
    public bool UsbAwake { get; set; } = true;
    /// <summary>Algorithme de Nagle désactivé (jeux en ligne qui passent par TCP).</summary>
    public bool NagleOff { get; set; } = true;
    /// <summary>Mode hardcore : processeur jamais en veille pendant les parties (consommation et chaleur élevées).</summary>
    public bool HardcoreNoIdle { get; set; }
    /// <summary>FreeSync coupé : déconseillé (aucun gain mesuré, déchirures, image parfois recomposée par Windows).</summary>
    public bool FreeSyncOff { get; set; }
    /// <summary>
    /// Latency intelligent : Radeon Chill réglé en continu sur la latence totale la plus basse quand la carte graphique
    /// sature ; un profil AMD Software de jeu qui impose Chill est libéré tant que c'est activé. Coupé par défaut : ses essais
    /// font baisser les images par seconde une trentaine de secondes, il ne démarre que si l'utilisateur l'active lui-même.
    /// </summary>
    public bool SmartCap { get; set; }
    public bool VsrOff { get; set; } = true;
    public bool AntiLagOn { get; set; } = true;
    /// <summary>AMD Fluid Motion Frames (génération d'images du pilote) coupé : elle retient une image, donc ajoute de la latence.</summary>
    public bool AfmfOff { get; set; } = true;
    public bool VSyncOff { get; set; } = true;
    public bool EnhancedSyncOff { get; set; } = true;
    public bool ChillOff { get; set; } = true;
    /// <summary>
    /// Radeon Boost pendant le mode : le pilote baisse la finesse de l'image quand la vue bouge vite, pour plus d'images par
    /// seconde. Coupé par défaut : c'est un choix d'image, et seuls les jeux prévus par AMD en profitent.
    /// </summary>
    public bool RadeonBoost { get; set; }
    public bool WindowsVrrOff { get; set; }
    public bool WindowedOptimizations { get; set; } = true;
    public bool Multimedia { get; set; } = true;
    public bool MaxRefresh { get; set; } = true;
    public bool MouseAccelOff { get; set; }
}

/// <summary>Émulateur géré par l'onglet Émulateurs.</summary>
public class Emulator : Observable
{
    private int _romCount = -1;
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "";
    public string Platform { get; set; } = "";
    public string ExePath { get; set; } = "";
    /// <summary>Arguments de lancement ; {rom} = chemin du jeu, {romname} = nom sans extension, {romdir} = son dossier, {emudir} = dossier de l'émulateur.</summary>
    public string Args { get; set; } = "\"{rom}\"";
    /// <summary>Extensions des jeux, séparées par des espaces (« .iso .chd »).</summary>
    public string Extensions { get; set; } = "";
    public string Family { get; set; } = "";
    public string IconPath { get; set; } = "";
    public List<string> RomFolders { get; set; } = new();
    /// <summary>Jeux suivis un par un (fichier, ou dossier d'un jeu PS3), rangés dans un dossier fourre-tout qu'on ne suit pas en entier.</summary>
    public List<string> RomFiles { get; set; } = new();
    /// <summary>Dossiers et jeux retirés par l'utilisateur : jamais rajoutés tout seuls.</summary>
    public List<string> IgnoredFolders { get; set; } = new();
    public bool BoostOnLaunch { get; set; }

    [JsonIgnore] public int RomCount { get => _romCount; set { if (Set(ref _romCount, value)) Raise(nameof(Summary)); } }
    [JsonIgnore] public string Summary => Platform + (RomCount < 0 ? "" : RomCount == 0 ? "  ·  aucun jeu" : $"  ·  {RomCount} jeu{(RomCount > 1 ? "x" : "")}");
    [JsonIgnore] public bool Exists => File.Exists(ExePath);
    public void Refresh() { Raise(nameof(Name)); Raise(nameof(Summary)); Raise(nameof(IconPath)); }
}

/// <summary>Mode canapé : ce qu'AstraHub fait pour qu'il reste fluide.</summary>
/// <summary>Mesures en jeu : affichage par-dessus le jeu et rapports de partie.</summary>
public class StatsOptions
{
    /// <summary>Interrupteur général : éteint, rien n'est mesuré (ni affichage en jeu, ni rapport, ni suivi des images).</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Affichage en jeu (FPS, 1 % low, latence, processeur, carte graphique).</summary>
    public bool Overlay { get; set; }
    /// <summary>Coin de l'écran : « haut-gauche », « haut-droite », « bas-gauche », « bas-droite ».</summary>
    public string Corner { get; set; } = "haut-gauche";
    /// <summary>Licence du module de mesure AMD (température du processeur) acceptée.</summary>
    public bool AmdLicense { get; set; }
    /// <summary>Rapport affiché à la fin d'une partie d'au moins 5 minutes.</summary>
    public bool Report { get; set; } = true;
    /// <summary>Derniers tests comparatifs (Super Boost, Latency).</summary>
    public List<PerfTest> Tests { get; set; } = new();
    /// <summary>Derniers tests « du clic à l'écran ».</summary>
    public List<ClickTest> Clicks { get; set; } = new();
}

/// <summary>Délai mesuré entre le clic et la première image qui y réagit, dans un jeu et avec ses réglages du moment.</summary>
public class ClickTest
{
    /// <summary>Clé du journal (« pc:… »), ou nom du programme si le jeu n'est pas suivi.</summary>
    public string Key { get; set; } = "";
    public string Game { get; set; } = "";
    public DateTime Date { get; set; }
    public double Ms { get; set; }
    /// <summary>Marge (95 %) : le hasard du moment du clic par rapport aux images.</summary>
    public double Margin { get; set; }
    public int Clicks { get; set; }
    public double Fps { get; set; }
    /// <summary>Latence d'affichage habituelle au même moment (0 : non mesurable).</summary>
    public double UsualMs { get; set; }
    public bool Latency { get; set; }
    /// <summary>Génération d'images activée, en clair ; vide : coupée ; null : inconnue.</summary>
    public string? FrameGen { get; set; }
    /// <summary>Empreinte des réglages graphiques du jeu.</summary>
    public string? Settings { get; set; }
    /// <summary>La capture a fait passer le jeu par une étape de Windows en plus : délai un peu allongé.</summary>
    public bool Recomposed { get; set; }
    /// <summary>Chemin de l'image jusqu'à l'écran, hors capture ; null : test d'avant cette information.</summary>
    public string? Display { get; set; }
    /// <summary>Méthode de calcul ; 0 : première version, qui mélangeait deux réactions du jeu.</summary>
    public int Method { get; set; }
    internal const int Current = 2;
}

/// <summary>Test comparatif : même jeu, même scène, sans puis avec le mode.</summary>
public class PerfTest
{
    /// <summary>« boost » ou « latency ».</summary>
    public string What { get; set; } = "";
    public string Game { get; set; } = "";
    public DateTime Date { get; set; }
    public AstraHub.Services.PerfReport? Off { get; set; }
    public AstraHub.Services.PerfReport? On { get; set; }
    /// <summary>Explication du résultat : ce qui limitait le jeu, et pourquoi le mode a gagné ou non.</summary>
    public string? Verdict { get; set; }
}

public class CouchOptions
{
    /// <summary>Vidéos et musiques en cours mises en pause à l'ouverture, relancées à la fermeture.</summary>
    public bool PauseMedia { get; set; } = true;
    /// <summary>Un appui court sur le bouton PS ou Xbox de la manette ouvre le mode canapé, sauf pendant une partie.</summary>
    public bool PadButton { get; set; } = true;
    /// <summary>Priorité processeur et carte graphique au mode canapé tant qu'il est devant.</summary>
    public bool Priority { get; set; } = true;
    /// <summary>Écran de veille du mode canapé : minutes sans toucher à rien avant le diaporama des jeux (0 : jamais).</summary>
    public int SaverMinutes { get; set; } = 5;
    /// <summary>Petits sons quand on navigue dans le mode canapé.</summary>
    public bool Sounds { get; set; } = true;
    /// <summary>Le mode canapé (et la lueur des jaquettes de la bibliothèque) prend les couleurs de la jaquette du jeu choisi.</summary>
    public bool GameColors { get; set; } = true;
    /// <summary>Chaque console du mode canapé a un menu qui rappelle le sien (PS2, PS3, Switch, PS Vita).</summary>
    public bool ConsoleMenus { get; set; } = true;
    /// <summary>La PS2 et la PS3 s'allument (animation et son d'origine) la première fois qu'on ouvre leur menu.</summary>
    public bool ConsoleBoot { get; set; } = true;
    /// <summary>Fond sonore de ces menus (PS2, PS Vita, ou la musique mise par l'utilisateur).</summary>
    public bool ConsoleAmbience { get; set; } = true;
}

/// <summary>Bibliothèque des émulateurs : choix automatique de l'émulateur, réglages optimisés, résultats des parties.</summary>
public class EmuOptions
{
    /// <summary>Chaque jeu se lance avec le meilleur émulateur disponible.</summary>
    public bool AutoBest { get; set; } = true;
    /// <summary>Réglages optimisés pour ce PC écrits dans les réglages propres à chaque jeu de l'émulateur.</summary>
    public bool Optimize { get; set; }
    /// <summary>AstraHub repère seul les nouveaux émulateurs, dossiers et jeux, et prépare leur jaquette.</summary>
    public bool AutoManage { get; set; } = true;
    /// <summary>Son d'origine de la PlayStation 3 quand un jeu débloque un trophée dans RPCS3.</summary>
    public bool TrophySound { get; set; } = true;
    /// <summary>Jeux déjà vus (pour annoncer seulement les nouveaux).</summary>
    public List<string> KnownGames { get; set; } = new();
    public bool KnownInitialized { get; set; }
    /// <summary>Dernier emplacement de chaque jeu : un fichier déplacé est retrouvé, un fichier disparu est signalé.</summary>
    public Dictionary<string, EmuPlace> Places { get; set; } = new();
    /// <summary>Jeux introuvables déjà signalés (une seule fois).</summary>
    public List<string> Lost { get; set; } = new();
    /// <summary>Emplacements disparus déjà cherchés sur tout le PC : ils ne relancent pas la recherche à chaque vérification.</summary>
    public List<string> Searched { get; set; } = new();
    /// <summary>Résultats par jeu et par émulateur (clé du jeu|identifiant de l'émulateur).</summary>
    public Dictionary<string, EmuTrack> Tracks { get; set; } = new();
}

public class EmuPlace
{
    public string Path { get; set; } = "";
    public long Size { get; set; }
}

public class EmuTrack
{
    /// <summary>Parties d'au moins 5 minutes.</summary>
    public int Ok { get; set; }
    /// <summary>Lancements ratés : émulateur jamais apparu, ou fermé en moins d'une minute.</summary>
    public int Fail { get; set; }
    public double Minutes { get; set; }
    public DateTime Last { get; set; }
}

public class RomPlay
{
    public string EmulatorId { get; set; } = "";
    public string RomPath { get; set; } = "";
    public DateTime Last { get; set; }
}

/// <summary>Réglages sonores d'un thème : dix bandes d'égalisation (dB), préampli, mode de son spatial.</summary>
public class AudioValues
{
    public double[] Bands { get; set; } = new double[10];
    public double Preamp { get; set; }
    /// <summary>« keep » : format d'origine ; « off » : désactivé ; « auto » : meilleur format accepté ; sinon identifiant du format.</summary>
    public string Spatial { get; set; } = "keep";
    /// <summary>Intensité de la signature sonore du thème, en % (0 = sans, 100 = prévue, 150 = renforcée).</summary>
    public int Intensity { get; set; } = 100;
    public AudioValues Clone() => new() { Bands = (double[])Bands.Clone(), Preamp = Preamp, Spatial = Spatial, Intensity = Intensity };
}

public class AudioOptions
{
    public string Active { get; set; } = "defaut";
    public Dictionary<string, AudioValues> Custom { get; set; } = new();
    /// <summary>Format de son spatial trouvé avant le premier changement fait par AstraHub.</summary>
    public string? OriginalSpatial { get; set; }
    /// <summary>Version des courbes des thèmes. Passage à la 2 : les anciennes retouches des thèmes Musique, Jeux et
    /// Film reposaient sur les anciennes courbes, trop douces ; elles sont remises à zéro une fois.</summary>
    public int CurveVersion { get; set; }

    public void Upgrade()
    {
        if (CurveVersion >= 2) return;
        foreach (string id in new[] { "musique", "jeux", "film" }) Custom.Remove(id);
        CurveVersion = 2;
    }
}

public class DriverOptions
{
    /// <summary>Installation automatique des mises à jour de pilotes stables. Désactivée par défaut.</summary>
    public bool AutoInstall { get; set; }
    public DateTime LastAutoCheck { get; set; }
}

public class AppSettings
{
    public AudioOptions Audio { get; set; } = new();
    public DriverOptions Drivers { get; set; } = new();
    /// <summary>Accent du thème (Nébuleuse, Océan…).</summary>
    public string Theme { get; set; } = "nebuleuse";
    /// <summary>Mode d'affichage : sombre, oled, clair ou auto (celui de Windows).</summary>
    public string ThemeMode { get; set; } = "sombre";
    /// <summary>Ordre de la bibliothèque : recent (dernière partie), nom ou temps (temps de jeu du journal).</summary>
    public string LibrarySort { get; set; } = "recent";
    /// <summary>Bibliothèque en pochettes (grille) ou en liste.</summary>
    public bool LibraryList { get; set; }
    public bool LibraryImmersive { get; set; }
    /// <summary>La croix de la fenêtre réduit AstraHub dans la zone de notification au lieu de le quitter.</summary>
    public bool CloseToTray { get; set; } = true;
    public bool SoftwareRendering { get; set; }
    public bool NavigationSounds { get; set; }
    /// <summary>Rappel « AstraHub reste ouvert » à la première réduction de chaque session.</summary>
    public bool TrayHint { get; set; } = true;
    public List<Emulator> Emulators { get; set; } = new();
    public bool EmulatorsScanned { get; set; }
    /// <summary>Onglet Émulateurs : « bibliotheque » (jaquettes) ou « emulateurs » (réglages).</summary>
    public string EmulatorsMode { get; set; } = "bibliotheque";
    /// <summary>Dernière partie de chaque jeu d'émulateur (clé du jeu → émulateur utilisé, date).</summary>
    public Dictionary<string, RomPlay> RomPlays { get; set; } = new();
    public EmuOptions Emu { get; set; } = new();
    public CouchOptions Couch { get; set; } = new();
    public StatsOptions Stats { get; set; } = new();
    public PictureOptions Picture { get; set; } = new();
    public DysonOptions Dyson { get; set; } = new();
    public PowerOptions Power { get; set; } = new();
    public SavesOptions Saves { get; set; } = new();
    public UpdateOptions Updates { get; set; } = new();
    public BiosOptions Bios { get; set; } = new();
    /// <summary>Journal de jeu : parties notées sur ce PC.</summary>
    public bool Journal { get; set; } = true;
    /// <summary>Priorité réseau du jeu : paquets des jeux PC en cours marqués prioritaires (DSCP 46). Désactivée par défaut.</summary>
    public bool NetGamePriority { get; set; }
    public LatencyOptions Latency { get; set; } = new();
    public bool FirstRunDone { get; set; }
    public string SteamPath { get; set; } = "";
    public bool ScanSteam { get; set; } = true;
    /// <summary>Jeux des autres lanceurs : Epic Games, GOG, Ubisoft Connect, EA app, Battle.net, Xbox.</summary>
    public bool ScanStores { get; set; } = true;
    public List<string> GameFolders { get; set; } = new();
    public bool AutoElevate { get; set; } = true;
    public bool DownloadCovers { get; set; } = true;
    /// <summary>Écran de lancement : l'image du jeu remplit la fenêtre pendant qu'il s'ouvre.</summary>
    public bool LaunchScreen { get; set; } = true;
    /// <summary>Pendant une partie, AstraHub se réduit et libère ses pages ; il revient à la fin.</summary>
    public bool HideInGame { get; set; } = true;
    /// <summary>Animation à l'ouverture d'AstraHub, et son son.</summary>
    public bool StartAnimation { get; set; } = true;
    public bool StartSound { get; set; } = true;
    public bool DeepClean { get; set; }
    public List<string> RamExclusions { get; set; } = new();
    public BoostOptions Boost { get; set; } = new();
    public SecurityOptions Security { get; set; } = new();
    /// <summary>Révision des réglages : mises à niveau faites une seule fois (voir EnsureDefaults).</summary>
    public int Revision { get; set; }

    /// <summary>Valeurs par défaut raisonnables au premier lancement (toutes modifiables dans l'application).</summary>
    public void EnsureDefaults()
    {
        Audio.Upgrade();
        // PCSX2 ajouté avant la 2.20 : arguments d'origine remplacés (plein écran, PCSX2 fermé avec le jeu).
        // Des arguments modifiés à la main ne sont pas touchés.
        foreach (var e in Emulators)
            if (e.Family == "pcsx2" && e.Args.Trim() == Services.EmulatorService.Pcsx2OldArgs) e.Args = Services.EmulatorService.Pcsx2Args;
        if (Boost.Services.Count == 0)
        {
            Boost.Services.AddRange(new[]
            {
                new NamedToggle { Name = "SysMain", Enabled = true },      // préchargement (Superfetch)
                new NamedToggle { Name = "WSearch", Enabled = true },      // indexation Windows Search
                new NamedToggle { Name = "DiagTrack", Enabled = true },    // télémétrie
                new NamedToggle { Name = "MapsBroker", Enabled = true },   // cartes hors connexion
                new NamedToggle { Name = "BITS", Enabled = true },         // transferts en arrière-plan
                new NamedToggle { Name = "wuauserv", Enabled = true },     // Windows Update (redémarre seul)
                new NamedToggle { Name = "PcaSvc", Enabled = false },      // assistant de compatibilité
                new NamedToggle { Name = "Spooler", Enabled = false },     // impression
            });
        }
        if (Boost.Apps.Count == 0)
        {
            Boost.Apps.AddRange(new[]
            {
                new NamedToggle { Name = "OneDrive", Enabled = true },
                new NamedToggle { Name = "PhoneExperienceHost", Enabled = true },
                new NamedToggle { Name = "Widgets", Enabled = true },
                new NamedToggle { Name = "ms-teams", Enabled = false },
                new NamedToggle { Name = "Skype", Enabled = false },
            });
        }
        // 2.20 : Super Boost et Latency revus d'après des mesures en jeu (une seule fois, ensuite les choix restent libres).
        // Coupés : vidage de la mémoire (sans gain quand elle ne manque pas, risque de saccades), FreeSync et fréquence
        // variable de Windows coupés (aucun gain, déchirures).
        if (Revision < 1)
        {
            Revision = 1;
            Boost.FreeRam = false;
            Boost.StandbyPurge = false;
            Latency.FreeSyncOff = false;
            Latency.WindowsVrrOff = false;
        }
        // 2.33 : le mode Latency ne lance plus Latency intelligent tout seul. Mesuré dans Cyberpunk 2077 le 24/12 : de 118 à 73 FPS
        // pendant ses essais, pour n'en garder aucun. Il se réactive dans son onglet.
        if (Revision < 2)
        {
            Revision = 2;
            Latency.SmartCap = false;
        }
        if (FirstRunDone) return;
        FirstRunDone = true;

        // Dossier « x86 game » et emplacements de jeux courants, s'ils existent.
        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "game"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "games"),
        };
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                string label = (drive.VolumeLabel ?? "").Replace(" ", "").Replace("_", "").ToLowerInvariant();
                if (label.Contains("x86game") || label == "games" || label == "jeux") candidates.Add(drive.RootDirectory.FullName);
                foreach (var name in new[] { "x86 game", "x86 games", "x86game", "Games", "Jeux" })
                    candidates.Add(Path.Combine(drive.RootDirectory.FullName, name));
            }
            catch { }
        }
        foreach (var c in candidates)
            if (Directory.Exists(c) && !GameFolders.Contains(c, StringComparer.OrdinalIgnoreCase))
                GameFolders.Add(c);
    }
}
