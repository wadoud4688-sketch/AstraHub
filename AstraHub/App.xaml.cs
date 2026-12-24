using System.Windows;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub;

public partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();
    internal Task<AppSettings>? StartupSettings { private get; init; }
    public static LibraryService Library { get; } = new();
    public static SystemMonitor Sys { get; } = new();
    public static DiskMonitor Disk { get; } = new();
    public static PowerMonitor Power { get; } = new();
    /// <summary>Mesures détaillées de l'onglet Monitoring.</summary>
    public static PcMonitor Pc { get; } = new();
    /// <summary>Nouvelles versions des composants (page Composants de l'onglet Monitoring).</summary>
    public static PartUpdates Parts { get; } = new();
    /// <summary>Journal de jeu.</summary>
    public static PlayTracker Play { get; } = new();
    /// <summary>Mises à jour d'AstraHub.</summary>
    public static UpdateService Updates { get; } = new();
    public static AudioService Audio { get; } = new();
    private static readonly Lazy<DriverService> DriverInstance = new();
    public static DriverService Drivers => DriverInstance.Value;
    public static BoostService Boost { get; } = new();
    /// <summary>Partie « en jeu » du Super Boost (jeu prioritaire, applications de fond en retrait, mémoire).</summary>
    public static GameBooster GameBoost { get; } = new();

    // Pendant une partie, la manette n'est pas lue : ce bouton appartient au jeu, à Steam ou à l'émulateur.
    private static readonly PadHome PadButton = new(OnPadButton, Playing);
    private static bool Playing() => Quitting || Play.Current.Length > 0 || !Launcher.RunningPids.IsEmpty;

    /// <summary>Bouton PS ou Xbox de la manette : suivi ou non, selon le réglage du mode canapé.</summary>
    public static void ApplyPadButton()
    {
        try { PadButton.Set(Settings.Couch.PadButton); } catch (Exception ex) { Log.Error("Bouton PS / Xbox de la manette", ex); }
    }

    private static void OnPadButton()
    {
        if (GameBooster.Busy()) return;
        Current?.Dispatcher.BeginInvoke(() =>
        {
            if (Quitting || AstraHub.Views.CouchWindow.Instance is { IsActive: true }) return;
            Log.Info("Mode canapé ouvert par le bouton de la manette.");
            AstraHub.Views.CouchWindow.Open();
        });
    }
    public static GameLauncher Launcher { get; } = new();
    public static AdBlockService AdBlock { get; } = new();
    public static PopupGuard Guard { get; } = new();
    public static PictureService Picture { get; } = new();
    /// <summary>Barre des tâches transparente ou floue.</summary>
    public static TaskbarLook Taskbar { get; } = new();
    public static LatencyService Latency { get; } = new();
    /// <summary>Mesures en jeu : images, processeur, carte graphique.</summary>
    public static GameStats Perf { get; } = new();
    public static bool RecoveredBoost { get; private set; }
    public const string VersionLabel = "2.32.1";
    /// <summary>Nom donné aux sites consultés : le numéro seul. Un accent dans le nom d'une version d'essai y est interdit, et les jeux de console ne se chargeaient plus.</summary>
    internal static string WebAgent(string label = VersionLabel) => "AstraHub/" + label.Split(' ')[0];
    /// <summary>Sous le logo de la barre latérale : suit toujours le numéro de version.</summary>
    public const string SidebarVersion = "CENTRE DE JEU · V" + VersionLabel;

    private static Mutex? _mutex;
    private static bool _ownsMutex;

    private static readonly BackgroundEngine Engine = new();

    /// <summary>Mode automatique des pilotes (désactivé par défaut) : ne fait rien tant que l'option n'est pas activée.</summary>
    public static async Task RunDriverAutoUpdateAsync()
    {
        try
        {
            // Jamais pendant une partie : une installation de pilote y couperait l'image, le son ou le réseau.
            while (Settings.Drivers.AutoInstall && Playing() && !Quitting) await Task.Delay(TimeSpan.FromMinutes(1));
            if (Quitting || !Settings.Drivers.AutoInstall || !Admin.IsElevated) return;
            var result = await Drivers.AutoInstallAsync();
            if (result == null) return;
            SaveSettings();
            Current?.Dispatcher.BeginInvoke(() => Toast("Pilotes : " + string.Join("  ", result.Lines), !result.Success));
        }
        catch (Exception e) { Log.Error("Mise à jour automatique des pilotes", e); }
    }

    public static void SaveSettings() => Store.Save(AppPaths.Settings, Settings);

    /// <summary>Nettoyage RAM avec toutes les protections (jeux en cours, dossiers de jeux, exclusions).</summary>
    public static RamCleaner.Result CleanRam()
    {
        return RamCleaner.Clean(Settings.DeepClean, Launcher.RunningPids.Keys.ToList(), Library.InstallDirs(), Settings.RamExclusions.ToList());
    }

    public static void Toast(string message, bool error = false)
    {
        var app = Current;
        if (app == null) return;
        app.Dispatcher.BeginInvoke(() =>
        {
            if (Shell is { } window) window.ShowToast(message, error);
            else if (!Quitting) Tray.Notify("AstraHub", message, error);
        });
    }

    public static MainWindow? Shell => Current?.MainWindow as MainWindow;

    /// <summary>L'accueil est à l'écran : sa barre montre les disques et la consommation.</summary>
    public static bool DashboardVisible { get; set; }
    /// <summary>L'onglet Monitoring est à l'écran.</summary>
    public static bool MonitoringVisible { get; set; }

    /// <summary>
    /// Cadence des mesures du système selon ce que l'utilisateur voit : chaque seconde fenêtre active, toutes les
    /// 5 secondes fenêtre ouverte derrière (un jeu au premier plan), arrêtées fenêtre réduite ou dans la zone de
    /// notification. Les disques et la consommation ne sont mesurés que si l'accueil ou le Monitoring est affiché. Le
    /// Monitoring laissé ouvert sur un second écran pendant une partie reste vivant : une mesure toutes les 2 secondes.
    /// </summary>
    public static void UpdateMonitoring()
    {
        bool couch = AstraHub.Views.CouchWindow.Instance?.IsActive == true;
        if (Shell is not MainWindow w) { CouchBoost.Rest(!couch); return; }
        bool shown = w.IsVisible && w.WindowState != WindowState.Minimized;
        bool background = !shown && !couch;
        // Caché, ou ouvert derrière une partie : AstraHub cède la place.
        CouchBoost.Rest(background || !couch && !w.IsActive && Playing());
        AstraHub.Controls.CoverArt.SetBackground(background);
        w.SetBackground(background);
        if (shown) w.Unpark();
        int rate = !shown ? 0 : w.IsActive ? 1000 : MonitoringVisible ? 2000 : 5000;
        Sys.SetInterval(rate);
        Disk.SetInterval(DashboardVisible || MonitoringVisible ? rate : 0);
        Power.SetInterval(DashboardVisible || MonitoringVisible ? rate : 0);
        Pc.SetInterval(MonitoringVisible ? rate : 0);
        AstraHub.Controls.TiltCover.CouchOnly = couch;
        AstraHub.Controls.TiltCover.Paused = rate != 1000 && !couch;   // vitrine immobile quand AstraHub n'est pas au premier plan
    }
    public static TrayService Tray { get; } = new();
    /// <summary>Gestion automatique des émulateurs, jeux et jaquettes.</summary>
    public static EmuWatcher EmuWatch { get; } = new();
    /// <summary>Vrai quand l'utilisateur quitte réellement AstraHub (menu « Quitter », fin de session Windows).</summary>
    public static bool Quitting { get; private set; }
    private static bool _sessionEnding;
    private static Mutex? _keeperMutex;
    private static Timer? _keeperTimer;

    /// <summary>Réaffiche la fenêtre (icône de notification, ou nouveau lancement alors qu'AstraHub tourne déjà).</summary>
    public static void ShowMain() => ShowMain(true);

    /// <param name="welcome">Première ouverture : jouer l'animation. Pas quand on vient lire un bilan ou qu'on sort du mode canapé.</param>
    internal static void ShowMain(bool welcome) => Current?.Dispatcher.Invoke(() =>
    {
        if (Quitting || Current is not App app) return;
        var w = app.OpenDashboard(welcome);
        AstraHub.MainWindow.WakeEngine();
        // Montrer d'abord : une fenêtre encore cachée qui reprend sa taille défile ensuite bien moins vite (mesuré : 90 images
        // par seconde au lieu de 145, avec des à-coups de 0,1 s).
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.Unminimize();
        w.Activate();
        w.Topmost = true;
        w.Topmost = false;
        w.Focus();
    });

    private static readonly DateTime StartedAt = DateTime.UtcNow;
    private static readonly Dictionary<string, DateTime> _errorsShown = new();
    private static readonly HashSet<string> _errorsTraced = new();
    private static readonly Queue<DateTime> _renderErrors = new();
    private static bool _relaunched, _restarting;

    /// <summary>
    /// Erreur sur le fil d'interface : consignée (pile complète la première fois, dans le journal de secours) et signalée
    /// au plus une fois par minute pour un même message. Après un plantage du pilote graphique, WPF peut ne plus réussir
    /// à dessiner et lever OutOfMemoryException à chaque image (84 erreurs à la suite le 09-12) : une notification
    /// redessinerait et échouerait encore. Dans ce cas, aucune notification, et AstraHub se relance une fois.
    /// </summary>
    private static void OnUiError(Exception ex)
    {
        Log.Error("Exception non gérée", ex);
        if (_errorsTraced.Add(ex.GetType().FullName + "|" + ex.Message)) Log.Fallback($"Exception non gérée {VersionLabel} : {ex}");
        if (ex is OutOfMemoryException || ex is System.Runtime.InteropServices.COMException && ex.StackTrace?.Contains("System.Windows.Media") == true)
        {
            var now = DateTime.UtcNow;
            _renderErrors.Enqueue(now);
            while (now - _renderErrors.Peek() > TimeSpan.FromSeconds(30)) _renderErrors.Dequeue();
            if (_renderErrors.Count >= 3) RestartAfterRenderFailure();
            return;
        }
        if (_errorsShown.TryGetValue(ex.Message, out var shown) && DateTime.UtcNow - shown < TimeSpan.FromMinutes(1)) return;
        _errorsShown[ex.Message] = DateTime.UtcNow;
        Toast("Erreur : " + ex.Message, true);
    }

    /// <summary>
    /// Affichage hors service (pilote graphique relancé par Windows) : AstraHub se relance proprement, comme on le ferait
    /// à la main. Super Boost, Latency et l'image sont rendus à la fermeture puis repris au démarrage. Une seule fois :
    /// si l'affichage échoue encore dans les 5 minutes qui suivent une relance, on n'insiste pas.
    /// </summary>
    private static void RestartAfterRenderFailure()
    {
        if (_restarting || _relaunched && DateTime.UtcNow - StartedAt < TimeSpan.FromMinutes(5)) return;
        _restarting = true;
        Log.Info("Affichage d'AstraHub en échec (pilote graphique relancé ?) : AstraHub se relance.");
        try
        {
            // Même niveau de droits que l'instance actuelle, sans nouvelle invite UAC.
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false,
                Arguments = "--relance " + (Admin.IsElevated ? "--elevated" : "--no-elevate"),
            })?.Dispose();
        }
        catch (Exception e) { Log.Error("Relance d'AstraHub", e); return; }
        Quit();
    }

    /// <summary>
    /// Dossier d'AstraHub modifiable sans droits administrateur (installé hors de Program Files, comme C:\AstraHub) : un autre
    /// programme pourrait y glisser une bibliothèque qu'AstraHub chargerait en administrateur. Seulement consigné (rien ne
    /// change à l'écran) : pour la copie installée, la mise à jour suivante l'installe d'elle-même dans Program Files.
    /// </summary>
    private static void CheckAppFolder()
    {
        if (!Admin.IsElevated) return;
        _ = Task.Run(() =>
        {
            string? risk = Shield.AppFolderRisk();
            if (risk == null) return;
            Log.Info($"Sécurité : le dossier d'AstraHub ({AppContext.BaseDirectory.TrimEnd('\\')}) est modifiable sans droits administrateur ({risk}) : installé dans Program Files, il serait protégé.");
        });
    }

    /// <summary>Quitte complètement AstraHub. Dolby Vision et Dolby Atmos restent actifs (voir OnExit).</summary>
    public static void Quit()
    {
        Quitting = true;
        Current?.Dispatcher.Invoke(() => Current.Shutdown());
    }

    /// <summary>
    /// Gardien d'image : processus sans fenêtre, lancé quand AstraHub est quitté, qui ne fait que maintenir le
    /// profil Dolby Vision à l'écran. Il s'arrête dès qu'AstraHub est rouvert ou que le profil est retiré.
    /// </summary>
    private void RunImageKeeper()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        _keeperMutex = new Mutex(true, "AstraHub_ImageKeeper_v1", out bool first);
        if (!first) { Shutdown(); return; }
        // L'instance qui vient d'être quittée garde son verrou quelques instants : on attend qu'elle soit fermée.
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (InstanceSignal.MainRunning() && wait.Elapsed.TotalSeconds < 15) Thread.Sleep(250);
        Settings = Store.Load<AppSettings>(AppPaths.Settings);
        if (InstanceSignal.MainRunning() || !Picture.StartKeeper()) { Shutdown(); return; }
        Log.Info($"Gardien d'image : profil « {PictureService.Profile(Settings.Picture.Active).Name} » maintenu après la fermeture d'AstraHub.");
        int asked = 0;
        _keeperTimer = new Timer(_ =>
        {
            if (!InstanceSignal.MainRunning() && File.Exists(AppPaths.PictureState)) return;
            // Fermeture normale, puis directe au passage suivant : si AstraHub a été remplacé depuis (mise à jour), WPF ne retrouve
            // plus ses fichiers en se fermant ; le gardien restait alors ouvert et retenait l'ancien profil.
            if (Interlocked.Increment(ref asked) > 1) Environment.Exit(0);
            Dispatcher.BeginInvoke(() => Shutdown());
        }, null, 3000, 3000);
    }

    private bool _profileReady;

    private void AbortStartup(string path, Exception ex, bool background)
    {
        Log.Error("Ouverture de " + path, ex);
        Log.Fallback($"Ouverture impossible de {path} ({ex.GetType().Name})");
        if (background && Environment.UserInteractive)
        {
            try
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var notice = StartupErrorWindow(path);
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
                timer.Tick += (_, _) => notice.Close();
                notice.Closed += (_, _) => { timer.Stop(); Shutdown(2); };
                notice.Show();
                timer.Start();
                return;
            }
            catch (Exception error) { Log.Fallback($"Alerte de démarrage indisponible ({error.GetType().Name})"); }
        }
        else if (!background)
            MessageBox.Show($"Impossible d’ouvrir {path}.\n\nVérifiez son contenu et les droits d’accès, puis relancez AstraHub. Vos réglages et vos jeux sont conservés.",
                "AstraHub", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(2);
    }

    internal static Window StartupErrorWindow(string path) => new()
    {
        Title = "AstraHub · Démarrage interrompu", ShowActivated = false,
        ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height, Width = 430,
        WindowStartupLocation = WindowStartupLocation.CenterScreen,
        Background = SystemColors.WindowBrush,
        Content = new System.Windows.Controls.TextBlock
        {
            Text = $"AstraHub ne peut pas ouvrir {path}.\n\nTes données sont conservées. Vérifie le fichier et ses droits d’accès, puis relance AstraHub.\n\nCet avis se fermera dans 30 secondes.",
            Foreground = SystemColors.WindowTextBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20)
        }
    };

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Animations à 60 images par seconde : un écran 240 ou 280 Hz ne fait pas tout redessiner quatre fois plus souvent.
        try { System.Windows.Media.Animation.Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(System.Windows.Media.Animation.Timeline), new FrameworkPropertyMetadata { DefaultValue = 60 }); } catch { }
        try { AppPaths.Ensure(); }
        catch (Exception ex) { AbortStartup(AppPaths.Root, ex, e.Args.Contains("--background")); return; }
        // Erreurs hors du fil d'interface : tâches non attendues (consignées, sans fermer l'application) et erreurs
        // fatales (consignées dans le journal de secours avant la fermeture, pour pouvoir les corriger).
        TaskScheduler.UnobservedTaskException += (_, args) => { Log.Error("Tâche en arrière-plan", args.Exception.GetBaseException()); args.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) { Log.Error("Erreur fatale", ex); Log.Fallback($"Erreur fatale {VersionLabel} : {ex}"); }
        };
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            OnUiError(args.Exception);
        };

        if (e.Args.Contains("--gardien-image")) { RunImageKeeper(); return; }
        if (e.Args.Contains(CpuTemp.HelperArg)) { Environment.Exit(CpuTemp.RunHelper(e.Args)); return; }
        if (e.Args.Contains("--quitter")) { if (InstanceSignal.MainRunning()) InstanceSignal.AskToQuit(); Shutdown(); return; }

        // Attendre la sauvegarde de la session précédente avant de relire ses réglages.
        if (e.Args.Contains("--relance"))
        {
            _relaunched = true;
            var closing = System.Diagnostics.Stopwatch.StartNew();
            while (InstanceSignal.MainRunning() && closing.Elapsed.TotalSeconds < 20) Thread.Sleep(250);
        }

        // Déjà ouvert (fenêtre ou zone de notification) : on réaffiche la fenêtre existante, sans nouvelle invite UAC.
        bool background = e.Args.Contains("--background");
        if (InstanceSignal.MainRunning())
        {
            if (!background) InstanceSignal.AskToShow();
            Shutdown();
            return;
        }

        try { Settings = StartupSettings?.GetAwaiter().GetResult() ?? Store.LoadProfile<AppSettings>(AppPaths.Settings); }
        catch (Exception ex) { AbortStartup(AppPaths.Settings, ex, background); return; }
        // Élévation UAC : demandée au démarrage (désactivable). En cas de refus, l'application continue en mode limité.
        bool skipElevation = e.Args.Contains("--no-elevate") || e.Args.Contains("--elevated");
        if (!Admin.IsElevated && Settings.AutoElevate && !skipElevation && Admin.RelaunchElevated(background))
        {
            Shutdown();
            return;
        }

        if (!AcquireSingleInstance())
        {
            if (!background) InstanceSignal.AskToShow();
            Shutdown();
            return;
        }

        // Le son d'ouverture se calcule pendant que le reste se charge.
        if (!background && Settings.StartSound && Welcomes) UiSounds.WarmStart();

        // Valider les deux fichiers avant la première écriture ou activation de service.
        var games = Task.Run(() => LibraryService.ReadGames(AppPaths.Library));
        try
        {
            Settings.EnsureDefaults();
            AdBlock.EnsureDefaults(Settings.Security);
        }
        catch (Exception ex) { AbortStartup(AppPaths.Settings, ex, background); return; }
        if (Settings.SoftwareRendering)
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        Log.Info(Shield.Report);
        CheckAppFolder();
        try { Library.LoadGames(games.GetAwaiter().GetResult()); }
        catch (Exception ex) { AbortStartup(AppPaths.Library, ex, background); return; }
        _profileReady = true;
        // Régies apprises par AstraBlocker (pont avec le navigateur) : liste de l'anti-pub tenue à jour, réappliquée si elle est cochée.
        try
        {
            if (BlockerBridge.SyncLearnedList(Settings.Security, AdBlock, out var learned) && learned!.Enabled && Admin.IsElevated)
                _ = Task.Run(() => { try { if (AdBlock.IsActive) Log.Info(AdBlock.Enable(Settings.Security).message); } catch (Exception ex) { Log.Error("Anti-pub (régies apprises)", ex); } });
        }
        catch (Exception ex) { Log.Error("Pont AstraBlocker", ex); }
        Task.Run(() => { AstraBlocker.UpdateIfPrepared(); BlockerBridge.RegisterIfPrepared(); });
        // Bilan d'enregistrement au démarrage : consigné hors du dossier de données, même si celui-ci est inaccessible.
        // Le thème ne fait que lire les réglages. Attendre la fin de l'écriture avant toute restauration.
        var saving = Task.Run(() => Store.Save(AppPaths.Settings, Settings));
        if (!background) EnsureVisualResources();
        bool saved = saving.GetAwaiter().GetResult();
        Log.Fallback($"Démarrage {VersionLabel} — administrateur : {Admin.IsElevated} — données : {AppPaths.Root} — enregistrement des réglages : {(saved ? "OK" : "ÉCHEC")}");
        Admin.EnablePrivileges();

        // Super Boost resté actif à la dernière fermeture : repris si l'option le demande, sinon annulé.
        if (Settings.Boost.KeepAfterExit) Boost.ResumeIfNeeded();
        else RecoveredBoost = Boost.RecoverIfNeeded();
        // Profil d'image : réappliqué ou annulé selon l'option ; le mode latence persiste toujours.
        try { Picture.Start(); } catch (Exception ex) { Log.Error("Démarrage du service d'image", ex); }
        Taskbar.Start();
        Latency.Load();
        // Profil de lancement interrompu par une coupure : pilote AMD remis comme avant la partie.
        _ = Task.Run(() => { try { AmdProfile.RestoreAny(); } catch (Exception ex) { Log.Error("Profil AMD au démarrage", ex); } });
        // Thème sonore : réappliqué au démarrage pour retrouver exactement le son choisi (égaliseur et son spatial).
        string soundTheme = Settings.Audio.Active;
        if (soundTheme != "defaut")
            _ = Task.Run(() => { try { Audio.Apply(soundTheme); } catch (Exception ex) { Log.Error("Thème sonore au démarrage", ex); } });
        Log.Fallback(StateSummary("État au démarrage"));

        StartEngine(background);
    }

    private InstanceSignal.Listener? _commands;
    private bool _visualsReady;
    internal static void EnsureVisualResources()
    {
        if (Current is not App app || app._visualsReady) return;
        app.InitializeComponent();
        // Une fenêtre secondaire (overlay ou bilan) peut précéder la fenêtre principale.
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        ThemeService.Apply(Settings.ThemeMode, Settings.Theme);
        app._visualsReady = true;
    }

    /// <summary>L'animation d'ouverture peut se jouer : voulue, visible, et personne n'est en train de jouer.</summary>
    private static bool Welcomes => Settings.StartAnimation && !_relaunched && Play.Current.Length == 0 && AstraHub.Controls.PopupMotion.Enabled && AstraHub.Views.BootScreen.Drawable;

    private MainWindow OpenDashboard(bool welcome)
    {
        if (Shell is { } existing) return existing;
        EnsureVisualResources();
        var window = new MainWindow();
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        try { if (welcome && Welcomes) window.PlayOpening(Settings.StartSound); }
        catch (Exception ex) { Log.Error("Animation d'ouverture", ex); }
        window.Show();
        UpdateMonitoring();
        Dispatcher.InvokeAsync(() =>
        {
            if (!Quitting && !Dispatcher.HasShutdownStarted) AppIcon.Refresh();
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        return window;
    }

    private void StartEngine(bool background)
    {
        _commands = new InstanceSignal.Listener(ShowMain, Quit, AstraHub.Views.StatsOverlay.Toggle);
        Launcher.Status += (_, message) => Toast(message);
        Play.Finished += AstraHub.Views.PerfReportCard.OnFinished;
        Play.Reported += AstraHub.Views.PerfReportCard.OnReport;
        Engine.Start();

        if (!background) OpenDashboard(true);
        else UpdateMonitoring();   // ouvert avec Windows, sans fenêtre : AstraHub se fait discret dès le départ
        try { Tray.Start(); }
        catch (Exception ex)
        {
            Log.Error("Icône de la zone de notification", ex);
            OpenDashboard(false);
        }
        AstraHub.Views.StatsOverlay.Apply();
        try
        {
            // Batterie de la manette : alerte une fois quand elle passe sous 15 % (dans le mode canapé, il l'affiche lui-même).
            PadBattery.WentLow += pad =>
            {
                string text = $"{pad.Name} : batterie {pad.Text}. Pensez à la recharger.";
                Log.Info(text);
                if (AstraHub.Views.CouchWindow.Instance is { IsActive: true }) return;
                if (Shell?.IsActive == true) Toast(text, true); else Tray.Notify("Batterie de la manette", text, error: true);
            };
        }
        catch (Exception ex) { Log.Error("Batterie de la manette", ex); }
        try
        {
            MouseBattery.WentLow += mouse =>
            {
                string text = $"{mouse.Name} : batterie {mouse.Text}. Pensez à la recharger.";
                Log.Info(text);
                if (AstraHub.Views.CouchWindow.Instance is { IsActive: true }) return;
                if (Shell?.IsActive == true) Toast(text, true); else Tray.Notify("Batterie de la souris", text, error: true);
            };
        }
        catch (Exception ex) { Log.Error("Batterie de la souris", ex); }
        Dispatcher.InvokeAsync(() =>
        {
            if (Quitting || Dispatcher.HasShutdownStarted) return;
            try { PadBattery.Start(); } catch (Exception ex) { Log.Error("Batterie de la manette", ex); }
            ApplyPadButton();
            try { MouseBattery.Start(); } catch (Exception ex) { Log.Error("Batterie de la souris", ex); }
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Updates.Found += AstraHub.Views.UpdatePrompt.OnFound;
        BiosWatch.Found += AstraHub.Views.BiosPrompt.OnFound;
        BiosWatch.Start();
        Engine.StartMaintenance();
        // Les analyses peuvent attendre le premier rendu, la protection reste immédiate.
        if (background) Engine.StartScans(background: true);
        else Dispatcher.BeginInvoke(() =>
        {
            if (!Quitting && !Dispatcher.HasShutdownStarted) Engine.StartScans(background: false);
        }, System.Windows.Threading.DispatcherPriority.Background);
        if (background && Shell == null) Log.Info("Moteur prêt sans tableau de bord.");
    }

    private static string StateSummary(string label) =>
        $"{label} : thème {Settings.Theme} ; son {Settings.Audio.Active} ; image {Settings.Picture.Active} ; " +
        $"Super Boost {Boost.Label} ; Latency {(Latency.IsActive ? "actif" : "inactif")}";

    private static bool AcquireSingleInstance()
    {
        try
        {
            _mutex = new Mutex(false, InstanceSignal.MutexName);
            // Lors d'une relance élevée, l'ancienne instance peut encore être en train de se fermer.
            _ownsMutex = _mutex.WaitOne(4000);
            return _ownsMutex;
        }
        catch (AbandonedMutexException) { _ownsMutex = true; return true; }
        catch (UnauthorizedAccessException) { return false; }   // instance élevée déjà ouverte
    }

    private void RestoreEverything()
    {
        try { if (Boost.IsActive && !Settings.Boost.KeepAfterExit) Boost.Restore(); } catch (Exception ex) { Log.Error("Restauration du boost à la fermeture", ex); }
        try { Picture.OnExit(); } catch (Exception ex) { Log.Error("Restauration de l'image à la fermeture", ex); }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _sessionEnding = true;
        Quitting = true;
        RestoreEverything();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_ownsMutex && _profileReady)
        {
            // Restauration du système d'abord, puis réglages ; chaque étape est isolée pour qu'un échec
            // (pilote, matériel) n'empêche jamais les suivantes, en particulier l'enregistrement des réglages.
            void Step(string name, Action action) { try { action(); } catch (Exception ex) { Log.Error("Fermeture / " + name, ex); } }
            Step("zone de notification", Tray.Dispose);
            Step("commandes", () => _commands?.Dispose());
            Step("bouton de la manette", PadButton.Dispose);
            // Jeu et applications de fond rendus à leur priorité d'origine : sans AstraHub, personne ne les rétablirait.
            Step("super boost en jeu", GameBoost.Stop);
            Step("priorité réseau du jeu", NetworkService.StopGamePriority);
            Step("restauration", RestoreEverything);
            Step("barre des tâches", Taskbar.Dispose);
            Step("affichage en jeu", Views.StatsOverlay.CloseOverlay);
            Step("mesures en jeu", Perf.Dispose);
            Step("journal", Play.Dispose);
            Step("moteur", Engine.Dispose);
            Step("profil AMD", AmdProfile.RestoreAny);
            Step("bibliothèque", () => Library.Save());
            Step("jaquettes des émulateurs", RomCovers.Flush);
            bool saved = false;
            Step("réglages", () => saved = Store.Save(AppPaths.Settings, Settings));
            Log.Fallback($"Fermeture {VersionLabel} — enregistrement des réglages : {(saved ? "OK" : "ÉCHEC")} — " + StateSummary("état conservé"));
            // Quitter ferme AstraHub, mais Dolby Vision et Dolby Atmos restent actifs : le son n'a besoin de rien
            // (égaliseur et son spatial sont gardés par Windows), l'image est maintenue par un gardien léger.
            Step("gardien d'image", () =>
            {
                var p = Settings.Picture;
                if (!_sessionEnding && !UpdateService.Installing && p.KeepAfterExit && p.KeepApplied && p.Active != "defaut" && File.Exists(AppPaths.PictureState))
                    Admin.StartUnelevated(Environment.ProcessPath!, "--gardien-image", Path.GetDirectoryName(Environment.ProcessPath));
            });
            Step("gardien", Guard.Dispose);
            Step("mesures", () => { Sys.Dispose(); Disk.Dispose(); Power.Dispose(); Pc.Dispose(); });
            Step("pilotes", () => { if (DriverInstance.IsValueCreated) Drivers.Dispose(); });
            Step("émulateurs", EmuWatch.Dispose);
            Step("AMD", Amd.Shutdown);
        }
        if (_ownsMutex) { try { _mutex?.ReleaseMutex(); } catch { } }
        _mutex?.Dispose();
        _keeperTimer?.Dispose();
        try { _keeperMutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
