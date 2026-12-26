using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using Microsoft.Win32;

namespace AstraHub.Views;

public partial class EmulatorsView : UserControl
{
    private readonly ObservableCollection<Emulator> _emulators = new();
    private List<RomEntry> _roms = new();
    private Emulator? _current;
    private bool _loading;
    private int _scanToken;

    public EmulatorsView()
    {
        InitializeComponent();
        foreach (var e in App.Settings.Emulators) _emulators.Add(e);
        EmuList.ItemsSource = _emulators;
        _mode = App.Settings.EmulatorsMode == "emulateurs" ? "emulateurs" : "bibliotheque";
        ModeLibrary.IsChecked = _mode == "bibliotheque";
        ModeEmulators.IsChecked = _mode == "emulateurs";
        RefreshPerf();
        // Gestion automatique : un émulateur ou un jeu ajouté apparaît ici de lui-même.
        this.Bind<Action>(h => App.EmuWatch.Changed += h, h => App.EmuWatch.Changed -= h, OnWatcherChanged);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Inspector.Visibility == Visibility.Visible) { CloseInspector(); e.Handled = true; }
        };
        HeroBackdrop.IsVisibleChanged += (_, _) => HeroMotion();
        Unloaded += (_, _) =>
        {
            if (_heroWindow is null) return;
            _heroWindow.Activated -= HeroActivationChanged;
            _heroWindow.Deactivated -= HeroActivationChanged;
            _heroWindow = null;
            HeroMotion();
        };
        Loaded += async (_, _) =>
        {
            if (_heroWindow == null && Window.GetWindow(this) is { } window)
            {
                _heroWindow = window;
                window.Activated += HeroActivationChanged;
                window.Deactivated += HeroActivationChanged;
            }
            HeroMotion();
            RefreshEmpty();
            if (_emulators.Count > 0 && EmuList.SelectedIndex < 0) EmuList.SelectedIndex = 0;
            foreach (var e in _emulators.ToList()) { await EmulatorService.EnsureIconAsync(e); e.Refresh(); }
            // Première ouverture : recherche automatique des émulateurs installés.
            if (!App.Settings.EmulatorsScanned) await DetectAsync(silent: true);
            // Changement de la gestion automatique pendant que l'onglet n'était pas affiché (dossier, jeu ou émulateur ajouté) : on le rattrape.
            else if (_seenRevision != App.EmuWatch.Revision) OnWatcherChanged();
            else if (_games.Count == 0 || _libraryDirty) await BuildLibraryAsync();
            // Dossier ou jeu ajouté depuis l'émulateur lui-même : vérifié tout de suite, sans attendre la recherche complète.
            App.EmuWatch.Nudge();
        };
    }

    private void RefreshEmpty()
    {
        bool none = _emulators.Count == 0;
        bool library = _mode == "bibliotheque";
        EmptyBox.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        MainGrid.Visibility = none || library ? Visibility.Collapsed : Visibility.Visible;
        LibraryPanel.Visibility = none || !library ? Visibility.Collapsed : Visibility.Visible;
        if (none) SubTitle.Text = "Tous vos émulateurs et leurs jeux au même endroit.";
        else if (library)
        {
            int consoles = _games.Select(g => g.Console.Id).Distinct().Count();
            SubTitle.Text = _games.Count == 0 ? "Vos jeux d'émulateurs, avec leur jaquette d'origine."
                : $"{_games.Count} jeu{(_games.Count > 1 ? "x" : "")} sur {consoles} console{(consoles > 1 ? "s" : "")} · double-cliquez sur une jaquette pour jouer.";
        }
        else SubTitle.Text = $"{_emulators.Count} émulateur{(_emulators.Count > 1 ? "s" : "")} · double-cliquez sur un jeu pour le lancer.";
    }

    // ───────────── Vues ─────────────
    private string _mode;

    private async void Mode_Click(object sender, RoutedEventArgs e)
    {
        string mode = sender == ModeEmulators ? "emulateurs" : "bibliotheque";
        if (mode == _mode) return;
        _mode = mode;
        App.Settings.EmulatorsMode = mode;
        App.SaveSettings();
        RefreshEmpty();
        if (mode == "bibliotheque" && _libraryDirty) await BuildLibraryAsync();
    }

    private void GoEmulators_Click(object sender, RoutedEventArgs e)
    {
        ModeEmulators.IsChecked = true;
        Mode_Click(ModeEmulators, e);
    }

    // ───────────── Bibliothèque ─────────────
    private List<EmuGame> _games = new();
    private EmuGame? _hero;
    private string _consoleFilter = "";
    private bool _libraryDirty, _building;
    private int _entrance;

    /// <summary>Lit les dossiers de tous les émulateurs, regroupe les jeux par console, puis cherche les jaquettes.</summary>
    private async Task BuildLibraryAsync()
    {
        if (_building) { _libraryDirty = true; return; }
        _building = true;
        _libraryDirty = false;
        try
        {
            LibStatus.Text = "Lecture des dossiers de jeux…";
            LibStatus.Visibility = Visibility.Visible;
            var emulators = _emulators.ToList();
            var sources = new List<(Emulator, List<RomEntry>)>();
            foreach (var emu in emulators)
            {
                var roms = await Task.Run(() => { try { return EmulatorService.ScanRoms(emu); } catch (Exception ex) { Log.Error("Analyse des ROM", ex); return new List<RomEntry>(); } });
                emu.RomCount = roms.Count;
                sources.Add((emu, roms));
            }
            // Jaquettes, tranches et dos des boîtiers décodés hors du fil d'interface (plusieurs à la fois) : Prepare les
            // retrouve en mémoire. Avant, ils étaient décodés pendant l'ouverture de l'onglet, qui restait figé.
            var games = await Task.Run(() =>
            {
                var built = EmuLibrary.Build(sources);
                Parallel.ForEach(built, g => g.Warm());
                return built;
            });
            // En plusieurs temps : une image peut s'afficher entre deux étapes.
            for (int i = 0; i < games.Count; i++)
            {
                if (i % 6 == 5) await Dispatcher.Yield(DispatcherPriority.Background);
                games[i].Prepare();
            }
            await Dispatcher.Yield(DispatcherPriority.Background);
            _games = games;
            _entrance = 0;
            BuildChips();
            ShowShelves();
            await Dispatcher.Yield(DispatcherPriority.Background);
            PickHero(null);
            RefreshEmpty();
            LibStatus.Visibility = Visibility.Collapsed;
            await ResolveCoversAsync(games);
        }
        catch (Exception ex)
        {
            Log.Error("Bibliothèque des émulateurs", ex);
            LibStatus.Text = "Lecture impossible : " + ex.Message;
        }
        finally
        {
            _building = false;
            if (_libraryDirty) _ = BuildLibraryAsync();
        }
    }

    /// <summary>Jaquettes officielles : plusieurs à la fois, la vitrine d'abord ; chaque boîtier se met à jour dès que la sienne arrive.</summary>
    private async Task ResolveCoversAsync(List<EmuGame> games)
    {
        var pending = games.Where(g => !g.HasArt || !RomCovers.IsFinal(g.Key)).OrderByDescending(g => g == _hero).ToList();
        if (pending.Count > 0 && App.Settings.DownloadCovers)
        {
            LibStatus.Text = $"Recherche des jaquettes ({pending.Count})…";
            LibStatus.Visibility = Visibility.Visible;
        }
        await Task.WhenAll(pending.Select(async g =>
        {
            await g.ResolveAsync();
            if (g == _hero) ShowHero(g, HeroLabel.Text);
        }));
        LibStatus.Visibility = Visibility.Collapsed;
        int missing = games.Count(g => !g.HasArt);
        if (missing > 0 && App.Settings.DownloadCovers)
        {
            LibStatus.Text = missing == 1 ? "1 jeu sans jaquette officielle trouvée : clic droit sur son boîtier → « Choisir une jaquette… »."
                : $"{missing} jeux sans jaquette officielle trouvée : clic droit sur un boîtier → « Choisir une jaquette… ».";
            LibStatus.Visibility = Visibility.Visible;
        }
    }

    private void BuildChips()
    {
        ConsoleChips.Children.Clear();
        var consoles = _games.GroupBy(g => g.Console.Id).Select(g => (g.First().Console, Count: g.Count())).OrderByDescending(x => x.Count).ToList();
        if (_consoleFilter.Length > 0 && consoles.All(c => c.Console.Id != _consoleFilter)) _consoleFilter = "";
        LibToolbar.Visibility = _games.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (consoles.Count < 2) return;   // une seule console : pas de filtre
        AddChip("", $"Toutes ({_games.Count})");
        foreach (var (console, count) in consoles) AddChip(console.Id, $"{console.Name} ({count})");

        void AddChip(string id, string text)
        {
            var chip = new RadioButton { Style = (Style)FindResource("Chip"), GroupName = "EmuConsole", Content = text, IsChecked = id == _consoleFilter, Tag = id };
            chip.Click += (_, _) => { _consoleFilter = id; ShowShelves(); };
            ConsoleChips.Children.Add(chip);
        }
    }

    private void ShowShelves()
    {
        string q = LibSearch.Text.Trim();
        LibSearchHint.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var shown = _games.Where(g => (_consoleFilter.Length == 0 || g.Console.Id == _consoleFilter)
                                      && (q.Length == 0 || g.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) || g.Console.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)));
        var shelves = EmuLibrary.Shelves(shown);
        Shelves.ItemsSource = shelves;
        LibEmpty.Visibility = shelves.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_games.Count == 0)
        {
            LibEmptyTitle.Text = "Aucun jeu pour l'instant";
            LibEmptyText.Text = "Indiquez les dossiers de vos jeux dans la vue « Émulateurs » : ils apparaîtront ici avec leur jaquette.";
        }
        else
        {
            LibEmptyTitle.Text = "Aucun jeu ne correspond";
            LibEmptyText.Text = "Essayez un autre titre, ou affichez toutes les consoles.";
        }
    }

    private void LibSearch_TextChanged(object sender, TextChangedEventArgs e) => ShowShelves();

    // ── Vitrine ──
    /// <summary>Jeu mis en avant : celui qu'on vient de choisir, sinon la dernière partie, sinon un jeu qui a sa jaquette.</summary>
    private void PickHero(EmuGame? chosen)
    {
        if (_games.Count == 0) { Hero.Visibility = Visibility.Collapsed; _hero = null; return; }
        if (chosen != null) { ShowHero(chosen, "SÉLECTION"); return; }
        var last = _games.Where(g => g.LastPlayed != null).OrderByDescending(g => g.LastPlayed).FirstOrDefault();
        if (last != null) { ShowHero(last, "REPRENDRE"); return; }
        var withArt = _games.Where(g => g.HasArt).ToList();
        var pool = withArt.Count > 0 ? withArt : _games;
        ShowHero(pool[DateTime.Today.DayOfYear % pool.Count], "À LA UNE");
    }

    private void ShowHero(EmuGame game, string label)
    {
        bool changed = _hero != game;
        _hero = game;
        Hero.Visibility = Visibility.Visible;
        HeroInspect.Visibility = game.Modeled ? Visibility.Visible : Visibility.Collapsed;
        HeroLabel.Text = label;
        HeroDot.Background = game.AccentBrush;
        HeroTitle.Text = game.Title;
        HeroInfo.Text = game.Console.Name + "  ·  " + game.Subtitle;
        var copy = game.PlayCopy();
        HeroWith.Text = copy == null ? "" : "avec " + copy.Emulator.Name + (App.Settings.Emu.AutoBest ? "  ·  " + game.Best().Reason : "");
        HeroWith.ToolTip = copy != null && App.Settings.Emu.AutoBest ? "Meilleur émulateur pour ce jeu : " + game.Best().Reason : null;
        HeroPlay.IsEnabled = copy != null;
        HeroCaseHost.Width = game.CaseWidth;
        HeroCover.EdgeBrush = game.SpineBrush;
        HeroCover.Depth = game.CaseDepth;
        HeroCover.MaxAngle = game.Modeled ? 20 : 14;
        HeroCover.Smoothing = game.Modeled ? 0.07 : 0.18;
        HeroCover.SpineSource = game.SpineImage;
        HeroCover.BackSource = game.BackImage;
        HeroCover.PlasticBrush = game.PlasticBrush;
        HeroCover.Shape = game.CaseShape;
        HeroCover.RimColor = game.RimColor;
        HeroCover.Source = game.Cover;
        SetHeroArt(game.Cover);
        if (changed)
        {
            // Entrée de la vitrine : fondu et léger glissement, puis le fond zoome très lentement (effet « vivant »).
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.5)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            HeroCaseHost.BeginAnimation(OpacityProperty, fade);
            HeroTitle.BeginAnimation(OpacityProperty, fade);
            StopHeroZoom();
            _heroAt = 0;
            HeroZoom.ScaleX = HeroZoom.ScaleY = 1.12;
            HeroMotion();
            HeroCover.Shine(0.35);
        }
    }

    private const double HeroBlur = 48;   // rayon du flou, et marge qui le laisse dépasser (EmulatorsView.xaml)
    private BitmapSource? _heroArt;
    private double _heroArtWidth;

    /// <summary>Fond de la vitrine : la jaquette étirée et floutée, calculée une seule fois par jeu et par largeur.</summary>
    private async void SetHeroArt(ImageSource? cover)
    {
        var art = cover as BitmapSource;
        if (art is { IsFrozen: false }) art = art.CanFreeze ? (BitmapSource)art.GetAsFrozen() : null;
        if (art != _heroArt) { _heroArt = art; _heroArtWidth = 0; HeroBackdrop.Source = null; }
        double width = Hero.ActualWidth, height = Hero.Height;
        if (art == null || width <= 0 || width == _heroArtWidth) return;   // pas encore affichée : Hero_SizeChanged rappelle
        bool first = _heroArtWidth == 0;
        _heroArtWidth = width;
        try
        {
            if (!first) await Task.Delay(150);   // fenêtre en cours de redimensionnement : l'image déjà là s'étire en attendant
            if (_heroArt != art || _heroArtWidth != width) return;
            var soft = await Task.Run(() => SoftBlur.Of(art, width, height, HeroBlur, true));
            if (_heroArt == art && _heroArtWidth == width) HeroBackdrop.Source = soft;
        }
        catch (Exception e) { Log.Error("Émulateurs, fond de la vitrine", e); }
    }

    private long _heroAt, _heroSince;   // avancement du zoom, en millisecondes
    private bool _heroMoving;
    private Window? _heroWindow;

    private void HeroActivationChanged(object? sender, EventArgs e) => HeroMotion();

    /// <summary>
    /// Le fond de la vitrine ne zoome que s'il est vu : onglet affiché et AstraHub au premier plan. Sinon l'animation est
    /// vraiment arrêtée, et reprend où elle en était : même en pause, Windows la recalculerait à chaque image.
    /// </summary>
    private void HeroMotion()
    {
        bool move = _hero != null && HeroBackdrop.IsVisible && _heroWindow?.IsActive == true;
        if (move == _heroMoving) return;
        if (!move) { StopHeroZoom(); return; }
        _heroMoving = true;
        _heroSince = Environment.TickCount64;
        var zoom = new DoubleAnimation(1.12, 1.24, TimeSpan.FromSeconds(22)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(-_heroAt), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(zoom, 30);   // zoom de 22 s : 30 images par seconde suffisent
        HeroZoom.Loop(ScaleTransform.ScaleXProperty, zoom);
        HeroZoom.Loop(ScaleTransform.ScaleYProperty, zoom);
    }

    private void StopHeroZoom()
    {
        if (!_heroMoving) return;
        _heroMoving = false;
        _heroAt = (_heroAt + Environment.TickCount64 - _heroSince) % 44000;
        double scale = HeroZoom.ScaleX;
        HeroZoom.Loop(ScaleTransform.ScaleXProperty, null);
        HeroZoom.Loop(ScaleTransform.ScaleYProperty, null);
        HeroZoom.ScaleX = HeroZoom.ScaleY = scale;
    }

    private void Hero_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Hero.Clip = new RectangleGeometry(new Rect(e.NewSize), 18, 18);
        if (_heroArt != null) SetHeroArt(_heroArt);
    }

    private async void HeroPlay_Click(object sender, RoutedEventArgs e)
    {
        if (_hero != null) await PlayAsync(_hero, null);
    }

    private async void HeroCase_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && _hero != null) await PlayAsync(_hero, null);
    }

    // ── Boîtiers ──
    private void Case_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Grid card || card.Tag != null) return;
        card.Tag = true;
        // Apparition en cascade : chaque boîtier monte et s'éclaire un peu après le précédent.
        double delay = Math.Min(_entrance++ * 0.05, 1.0);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        int hz = Math.Max(60, PageTransition.AnimationRate(card));   // à la fréquence de l'écran, comme les changements de page
        T At<T>(T timeline) where T : Timeline { Timeline.SetDesiredFrameRate(timeline, hz); return timeline; }
        card.Opacity = 0;
        card.BeginAnimation(OpacityProperty, At(new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.45)) { BeginTime = TimeSpan.FromSeconds(delay), EasingFunction = ease }));
        // Transformation propre à ce boîtier : celles déclarées dans un modèle sont figées et ne s'animent pas.
        var move = new TranslateTransform();
        card.RenderTransform = move;
        move.BeginAnimation(TranslateTransform.YProperty, At(new DoubleAnimation(22, 0, TimeSpan.FromSeconds(0.55)) { BeginTime = TimeSpan.FromSeconds(delay), EasingFunction = ease }));
        if (card.FindName("Case") is TiltCover cover)
        {
            // Boîtier modélisé : inclinaison plus franche au survol, pour que la tranche officielle se voie.
            if (card.DataContext is EmuGame { Modeled: true })
            {
                // Boîte 3D : mouvement lent et ample, sans voile sombre ; légère avancée, pour ne pas déborder sur les voisines.
                cover.MaxAngle = 18;
                cover.Smoothing = 0.07;
                cover.Lift = 0.015;
                cover.ShadeOnHover = false;
            }
            else
            {
                cover.MaxAngle = 13;
                cover.Smoothing = 0.18;
                cover.Lift = 0.05;
                cover.ShadeOnHover = true;
            }
            cover.Shine(delay + 0.3);
        }
    }

    private async void Case_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not EmuGame game) return;
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) return;
        if (e.ClickCount == 2) { await PlayAsync(game, null); return; }
        if (game != _hero)
        {
            PickHero(game);
            LibScroll.ScrollToTop();
        }
    }

    private async void CasePlay_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is EmuGame game) await PlayAsync(game, null);
    }

    private void Case_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement card || card.DataContext is not EmuGame game || card.ContextMenu is not ContextMenu menu) return;
        var itemStyle = (Style)FindResource("DarkMenuItem");
        menu.Items.Clear();
        MenuItem Item(string icon, string text, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = text, Tag = icon, Style = itemStyle, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
        void Separator() => menu.Items.Add(new Separator { Style = (Style)FindResource("DarkSeparator") });

        var best = game.PlayCopy();
        var item = Item("\uE768", "Jouer" + (best != null ? " avec " + best.Emulator.Name : ""), () => _ = PlayAsync(game, null), best != null);
        if (best != null && App.Settings.Emu.AutoBest) item.Header = $"Jouer avec {best.Emulator.Name}  \u00B7  meilleur choix : {game.Best().Reason}";
        if (best != null && Ps2Resume.Find(best.Emulator, game.Key) is { } left)
            Item("\uE81C", $"Reprendre la partie laissée {Ps2Resume.When(left.When)}", () => _ = PlayAsync(game, best, left.Path)).ToolTip = "Repart de l'instant enregistré par PCSX2. Si vous avez sauvegardé dans le jeu depuis, lancez-le plutôt normalement.";
        // Les autres façons de lancer ce jeu : autre émulateur, ou autre fichier (.nsp / .xci…).
        bool severalFiles = game.Copies.Select(c => c.Rom.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;
        var others = game.Copies.Where(c => c != best).ToList();
        if (others.Count > 0)
        {
            Separator();
            foreach (var copy in others.Take(8))
                Item("\uE7FC", "Jouer avec " + copy.Emulator.Name + (severalFiles ? "  ·  " + Path.GetExtension(copy.Rom.Path).TrimStart('.').ToUpperInvariant() : ""),
                    () => _ = PlayAsync(game, copy), copy.Emulator.Exists);
        }
        Separator();
        // Vue d\u00E9taill\u00E9e : seulement pour une bo\u00EEte 3D install\u00E9e (tourner, retourner, lire le dos).
        if (game.Modeled) Item("\uE7AD", "Voir la bo\u00EEte en grand\u2026", () => OpenInspector(game));
        if (game.Console.Case != null)
        {
            if (game.Modeled) Item("\uE74D", "Retirer la bo\u00EEte compl\u00E8te en 3D", () => { game.RemoveCase(); RefreshCase(game); });
            else if (game.Console.Tdb != null) Item("\uE896", "Installer la bo\u00EEte compl\u00E8te en 3D", () => _ = InstallCase(game), App.Settings.DownloadCovers);
            // Console sans base publique de scans complets (PS2) : \u00E0 partir d'un scan complet que l'on a.
            else Item("\uE896", "Installer la bo\u00EEte compl\u00E8te en 3D\u2026", () => InstallCaseFromScan(game));
        }
        Item("\uE8B7", "Ouvrir l'emplacement du jeu", () => Reveal(game));
        Item("\uE8B9", "Choisir une jaquette…", () => ChooseCover(game));
        Item("\uE72C", "Rechercher la jaquette à nouveau", () => _ = RefindCover(game), App.Settings.DownloadCovers);
        string source = RomCovers.SourceOf(game.Key);
        if (game.HasArt && source.Length > 0)
            Item("\uE946", source == "manuel" ? "Jaquette choisie par vous" : "Jaquette : " + source, () => { }, false);
    }

    /// <summary>
    /// Boîte complète en 3D à la demande : scan officiel complet de la jaquette (GameTDB, version française d'abord) ;
    /// la tranche y est repérée et mesurée. Sans scan, rien n'est inventé.
    /// </summary>
    private async Task InstallCase(EmuGame game)
    {
        App.Toast($"Recherche du scan officiel complet de « {game.Title} »…");
        bool ok = await game.InstallCaseAsync();
        RefreshCase(game);
        App.Toast(ok ? $"Boîte 3D installée pour « {game.Title} » : vraie tranche et vrai dos, proportions mesurées sur le scan."
                     : $"Pas de scan officiel complet pour « {game.Title} » sur GameTDB : boîte 3D indisponible (rien n'est inventé).", !ok);
    }

    /// <summary>
    /// Boîte 3D à partir d'un scan complet choisi (dos + tranche + face) : découpé et mesuré comme un scan GameTDB. Une
    /// image qui n'a pas les proportions d'un scan complet du boîtier est refusée (rien n'est inventé).
    /// </summary>
    private void InstallCaseFromScan(EmuGame game)
    {
        var m = game.Console.Case!;
        int choice = Dialogs.Choose($"Boîte 3D de {game.Title}",
            $"Aucune base publique ne fournit automatiquement le scan complet d'une jaquette {game.Console.Name} "
            + "(GameTDB ne couvre pas cette console, et la base de PCSX2 n'a que les faces). Pour une vraie boîte, il faut "
            + "un scan complet : le dos, la tranche et la face côte à côte, en une seule image environ "
            + $"{m.ExpectedScanAspect:0.0} fois plus large que haute. Prenez un scan de la jaquette officielle, de préférence "
            + "en français.\n\n« Chercher le scan » ouvre The Cover Project dans votre navigateur sur ce jeu : téléchargez "
            + "le scan, puis revenez ici avec « J'ai le scan… ».",
            "Chercher le scan", "J'ai le scan…");
        if (choice == 0)
        {
            string url = "https://www.thecoverproject.net/view.php?searchstring=" + Uri.EscapeDataString(game.Title);
            Admin.OpenInBackground(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), url, null);
            return;
        }
        if (choice != 1) return;
        var dlg = new OpenFileDialog
        {
            Title = $"Scan complet de {game.Title} (dos + tranche + face)",
            Filter = "Images (*.jpg;*.jpeg;*.png;*.webp;*.bmp)|*.jpg;*.jpeg;*.png;*.webp;*.bmp",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            if (game.InstallCaseFromFile(dlg.FileName))
            {
                RefreshCase(game);
                App.Toast($"Boîte 3D installée pour « {game.Title} » : face, tranche et dos découpés dans votre scan.");
            }
            else App.Toast($"Ce n'est pas un scan complet {game.Console.Name} : il faut le dos, la tranche et la face côte à côte "
                         + $"(image environ {m.ExpectedScanAspect:0.00} fois plus large que haute). Rien n'a été changé.", true);
        }
        catch (Exception ex)
        {
            Log.Error("Scan complet choisi", ex);
            App.Toast("Image illisible : " + ex.Message, true);
        }
    }

    /// <summary>Le boîtier change de forme : inclinaison et vitrine mises à jour.</summary>
    private void RefreshCase(EmuGame game)
    {
        if (game == _hero) ShowHero(game, HeroLabel.Text);
        ShowShelves();   // les cartes reprennent leur nouvelle largeur et leur inclinaison
    }

    private static void Reveal(EmuGame game)
    {
        string path = game.Copies[0].Rom.Path;
        if (!File.Exists(path) && !Directory.Exists(path)) { App.Toast("Ce jeu n'existe plus à cet emplacement.", true); return; }
        Admin.OpenInBackground(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path.TrimEnd('\\')}\"", null);
    }

    private void ChooseCover(EmuGame game)
    {
        var dlg = new OpenFileDialog { Title = $"Jaquette de {game.Title}", Filter = "Images (*.jpg;*.jpeg;*.png;*.webp;*.bmp)|*.jpg;*.jpeg;*.png;*.webp;*.bmp" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            bool hadBox = game.Modeled;
            bool box = game.SetManual(dlg.FileName);
            // Boîte 3D créée ou retirée : les cartes reprennent le survol des boîtes (sans voile sombre) ou des jaquettes.
            if (box || hadBox) RefreshCase(game);
            else if (game == _hero) ShowHero(game, HeroLabel.Text);
            if (box) App.Toast($"Scan complet reconnu : boîte 3D de {game.Title} créée (face, tranche et dos).");
            else if (game.Console.Case != null)
                App.Toast("Jaquette appliquée. Pour une boîte 3D, choisissez un scan complet (dos + tranche + face) aux proportions du boîtier.");
        }
        catch (Exception ex)
        {
            Log.Error("Jaquette choisie", ex);
            App.Toast("Image illisible : " + ex.Message, true);
        }
    }

    private async Task RefindCover(EmuGame game)
    {
        await game.ResolveAsync(force: true);
        if (game == _hero) ShowHero(game, HeroLabel.Text);
        App.Toast(game.HasArt ? $"Jaquette trouvée pour {game.Title}." : $"Aucune jaquette officielle trouvée pour {game.Title}.");
    }

    private async Task PlayAsync(EmuGame game, GameCopy? copy, string? state = null)
    {
        copy ??= game.PlayCopy();
        if (copy == null) return;
        var chosen = copy;
        // Fin de partie : le résultat sert à choisir le meilleur émulateur la prochaine fois.
        void Finished(bool started, TimeSpan duration) =>
            Dispatcher.BeginInvoke(() => { EmuLibrary.RecordResult(game, chosen, started, duration); game.RefreshPlayed(); if (game == _hero) ShowHero(game, HeroLabel.Text); });
        if (await LaunchAsync(copy.Emulator, copy.Rom, game.Title, Finished, state))
        {
            EmuLibrary.RecordPlay(game, copy);
            ShowHero(game, "REPRENDRE");
        }
    }

    private int _seenRevision;

    private async void OnWatcherChanged()
    {
        _seenRevision = App.EmuWatch.Revision;
        foreach (var emu in App.Settings.Emulators.Where(e => !_emulators.Contains(e)).ToList())
        {
            await EmulatorService.EnsureIconAsync(emu);
            _emulators.Add(emu);
        }
        if (_emulators.Count > 0 && EmuList.SelectedIndex < 0) EmuList.SelectedIndex = 0;
        else if (_current != null) { RefreshDetail(); _ = ScanAsync(); }
        RefreshEmpty();
        RefreshPerf();
        await BuildLibraryAsync();
    }

    private void AutoManage_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Emu.AutoManage = AutoManageToggle.IsChecked == true;
        App.SaveSettings();
        if (App.Settings.Emu.AutoManage) App.EmuWatch.Start(); else App.EmuWatch.Stop();
        RefreshPerf();
    }

    // ───────────── Vue détaillée : la boîte en grand ─────────────
    private EmuGame? _inspected;
    private double _dragX;
    private bool _dragging;

    private void HeroInspect_Click(object sender, RoutedEventArgs e) { if (_hero != null) OpenInspector(_hero); }

    /// <summary>
    /// La boîte en grand : jaquette, tranche et dos en haute définition (assez grands pour lire le dos), à faire tourner en
    /// glissant la souris ou à retourner d'un clic ; à côté, la fiche du jeu (GameTDB).
    /// </summary>
    private async void OpenInspector(EmuGame game)
    {
        _inspected = game;
        var (spine, back) = RomCovers.CachedCase(game.Key);
        InspectCover.SpinBy(-InspectCover.Spin);   // de face
        ResetInspectView();
        InspectCover.Shape = game.CaseShape;
        InspectCover.Depth = game.CaseDepth;
        InspectCover.EdgeBrush = game.SpineBrush;
        InspectCover.PlasticBrush = game.PlasticBrush;
        InspectCover.RimColor = game.RimColor;
        InspectCover.Source = game.Cover;
        // D'abord les images déjà en mémoire ; la tranche et le dos en haute définition suivent, décodés hors du fil d'interface.
        InspectCover.SpineSource = game.SpineImage;
        InspectCover.BackSource = game.BackImage;
        bool hasBack = back != null || game.BackImage != null;
        InspectFlip.Visibility = hasBack ? Visibility.Visible : Visibility.Collapsed;
        InspectFlipText.Text = "Retourner la boîte";
        InspectHint.Text = "Glisser : tourner dans tous les sens · Molette : zoomer · Clic droit glissé : déplacer · Double-clic : vue de départ" + (hasBack ? "" : " · dos non disponible pour ce jeu");
        InspectDot.Background = game.AccentBrush;
        InspectConsole.Text = game.Console.Name.ToUpperInvariant();
        InspectTitle.Text = game.Title;
        InspectSub.Text = game.Subtitle;
        InspectPlay.IsEnabled = game.PlayCopy() != null;
        InspectSynopsis.Text = "Recherche de la fiche du jeu…";
        InspectDetails.Text = "";
        InspectSource.Text = "";
        SizeInspectCover();
        Inspector.Visibility = Visibility.Visible;
        Inspector.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.25)));
        InspectCover.Shine(0.2);
        Focusable = true;
        Focus();

        // Jaquette haute définition et fiche du jeu, sans bloquer l'affichage (25 à 80 ms par grande image à décoder).
        var hqTask = RomCovers.ResolveHqAsync(game.Query);
        var sheetTask = RomCovers.SheetAsync(game.Query);
        if (spine != null || back != null)
        {
            var (hdSpine, hdBack) = await Task.Run(() => (spine != null ? CoverArt.Load(spine, 1080) : null, back != null ? CoverArt.Load(back, 1080) : null));
            if (_inspected != game) return;
            if (hdSpine != null) InspectCover.SpineSource = hdSpine;
            if (hdBack != null) InspectCover.BackSource = hdBack;
        }
        if (await hqTask is string hq && _inspected == game && await Task.Run(() => CoverArt.Load(hq, 1080, keep: false)) is { } hqImage && _inspected == game) InspectCover.Source = hqImage;
        var sheet = await sheetTask;
        if (_inspected != game) return;
        if (sheet == null)
        {
            InspectSynopsis.Text = game.Console.Tdb == null ? "Pas de fiche disponible pour cette console." : "Fiche introuvable dans GameTDB pour ce jeu.";
            return;
        }
        InspectSynopsis.Text = sheet.Synopsis.Length > 0 ? sheet.Synopsis
            : hasBack ? "GameTDB ne donne pas de résumé pour ce jeu : retournez la boîte pour lire celui de la jaquette."
            : "GameTDB ne donne pas de résumé pour ce jeu.";
        InspectDetails.Text = string.Join("\n", new[]
        {
            sheet.Developer.Length > 0 ? "Développeur : " + sheet.Developer : "",
            sheet.Publisher.Length > 0 ? "Éditeur : " + sheet.Publisher : "",
            sheet.Date.Length > 0 ? "Sortie : " + sheet.Date : "",
            sheet.Genre.Length > 0 ? "Genre : " + sheet.Genre : "",
            sheet.Players.Length > 0 ? "Joueurs : " + sheet.Players : "",
            sheet.Rating.Length > 0 ? "Classification : " + sheet.Rating : "",
            game.Query.Id != null ? "Identifiant : " + game.Query.Id : "",
        }.Where(l => l.Length > 0));
        InspectSource.Text = "Fiche et images : GameTDB" + (hasBack ? " (dos et tranche tirés du scan officiel complet de la jaquette)." : ".");
    }

    private void SizeInspectCover()
    {
        if (_inspected == null || InspectStage.ActualHeight <= 0) return;
        double aspect = _inspected.CaseWidth / EmuGame.ShelfHeight;
        double height = Math.Min(InspectStage.ActualHeight * 0.84, 680), width = height * aspect;
        if (width > InspectStage.ActualWidth * 0.8) { width = InspectStage.ActualWidth * 0.8; height = width / aspect; }
        InspectHost.Width = Math.Round(width);
        InspectHost.Height = Math.Round(height);
    }

    private void InspectStage_SizeChanged(object sender, SizeChangedEventArgs e) => SizeInspectCover();

    private void InspectFlip_Click(object sender, RoutedEventArgs e)
    {
        // Face ↔ dos : on va vers l'autre côté par le chemin le plus court.
        double side = ((InspectCover.Spin % 360) + 360) % 360;
        bool showingBack = side > 90 && side < 270;
        InspectCover.SpinTo(showingBack ? 0 : 180);
        InspectFlipText.Text = showingBack ? "Retourner la boîte" : "Revenir à la face";
    }

    // Vue libre : glisser = tourner (360° à l'horizontale, ±90° à la verticale) ; molette = zoom vers le pointeur ;
    // clic droit glissé = déplacer ; double-clic = vue de départ.
    private double _dragY, _zoom = 1;
    private bool _panning;
    private readonly ScaleTransform _inspectScale = new();
    private readonly TranslateTransform _inspectMove = new();

    private void EnsureInspectTransform()
    {
        if (InspectHost.RenderTransform is TransformGroup) return;
        var group = new TransformGroup();
        group.Children.Add(_inspectScale);
        group.Children.Add(_inspectMove);
        InspectHost.RenderTransform = group;
    }

    private void ResetInspectView()
    {
        EnsureInspectTransform();
        _zoom = 1;
        _inspectScale.ScaleX = _inspectScale.ScaleY = 1;
        _inspectMove.X = _inspectMove.Y = 0;
        InspectCover.ResetView();
    }

    private void InspectStage_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { ResetInspectView(); InspectFlipText.Text = "Retourner la boîte"; return; }
        _dragging = true;
        var p = e.GetPosition(InspectStage);
        (_dragX, _dragY) = (p.X, p.Y);
        InspectStage.CaptureMouse();
    }

    private void InspectStage_RightDown(object sender, MouseButtonEventArgs e)
    {
        _panning = true;
        var p = e.GetPosition(InspectStage);
        (_dragX, _dragY) = (p.X, p.Y);
        InspectStage.CaptureMouse();
        e.Handled = true;
    }

    private void InspectStage_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging && !_panning) return;
        var p = e.GetPosition(InspectStage);
        double dx = p.X - _dragX, dy = p.Y - _dragY;
        (_dragX, _dragY) = (p.X, p.Y);
        if (_panning)
        {
            EnsureInspectTransform();
            _inspectMove.X += dx;
            _inspectMove.Y += dy;
        }
        else
        {
            InspectCover.SpinBy(dx * 0.5);
            InspectCover.PitchBy(-dy * 0.4);
        }
    }

    /// <summary>Zoom de 1× à 4×, centré sur le pointeur : le point visé reste sous la souris.</summary>
    private void InspectStage_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        EnsureInspectTransform();
        double old = _zoom;
        _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15), 1, 4);
        if (_zoom == 1) { _inspectMove.X = _inspectMove.Y = 0; }
        else
        {
            // Point visé, dans le repère de la boîte avant le zoom : il doit rester au même endroit à l'écran.
            var p = e.GetPosition(InspectHost);
            double cx = InspectHost.ActualWidth / 2, cy = InspectHost.ActualHeight / 2;
            _inspectMove.X -= (p.X - cx) * (_zoom - old);
            _inspectMove.Y -= (p.Y - cy) * (_zoom - old);
        }
        _inspectScale.CenterX = InspectHost.ActualWidth / 2;
        _inspectScale.CenterY = InspectHost.ActualHeight / 2;
        _inspectScale.ScaleX = _inspectScale.ScaleY = _zoom;
        e.Handled = true;
    }

    private void InspectStage_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _dragging = false;
        _panning = false;
        InspectStage.ReleaseMouseCapture();
        double side = ((InspectCover.Spin % 360) + 360) % 360;
        InspectFlipText.Text = side > 90 && side < 270 ? "Revenir à la face" : "Retourner la boîte";
    }

    private async void InspectPlay_Click(object sender, RoutedEventArgs e)
    {
        var game = _inspected;
        CloseInspector();
        if (game != null) await PlayAsync(game, null);
    }

    private void InspectorClose_Click(object sender, RoutedEventArgs e) => CloseInspector();

    private void InspectorBackdrop_MouseDown(object sender, MouseButtonEventArgs e) => CloseInspector();

    private void CloseInspector()
    {
        _inspected = null;
        Inspector.Visibility = Visibility.Collapsed;
    }

    // ───────────── Performances ─────────────
    private async void RefreshPerf()
    {
        AutoManageToggle.IsChecked = App.Settings.Emu.AutoManage;
        var w = App.EmuWatch;
        AutoManageText.Text = !App.Settings.Emu.AutoManage
            ? "Désactivée : les nouveaux jeux et émulateurs apparaissent quand vous ouvrez cet onglet ou cliquez sur « Détecter »."
            : "Nouveaux émulateurs, dossiers de jeux et jeux repérés seuls (dossiers surveillés en continu, tout le PC fouillé toutes les 15 min et dès qu'un dossier disparaît) ; jaquette préparée et notification à chaque ajout."
              + (w.LastCheck == default ? "" : $" Dernière vérification à {w.LastCheck:HH:mm} : {w.LastReport}.");
        AutoBestToggle.IsChecked = App.Settings.Emu.AutoBest;
        OptimizeToggle.IsChecked = App.Settings.Emu.Optimize;
        // Détection du PC (carte graphique, écrans : des centaines d'appels à Windows) et réglages déjà appliqués : lus hors du
        // fil d'interface. Avant, l'ouverture de l'onglet restait figée le temps de cette lecture.
        PcProfile pc; int applied;
        try { (pc, applied) = await Task.Run(() => (PcProfile.Current, EmuTuning.AppliedCount)); }
        catch (Exception ex) { Log.Error("Profil du PC pour les émulateurs", ex); return; }
        PcText.Text = $"Détecté : {pc.Summary} ({pc.TierName}).";
        var ps3 = EmuTuning.Ps3Tweaks(pc);
        OptimizeText.Text = $"Résolution adaptée à l'écran et à la carte : Switch {EmuTuning.ScaleLabel(pc.SwitchScale)} · PS3 {pc.Ps3Scale} % · Wii U Vulkan · 3DS ×{pc.N3dsScale} · PS2 ×{pc.Ps2Scale} · PSP ×{pc.PspScale} · Vita {EmuTuning.ScaleLabel(pc.VitaScale)} ; Vulkan et shaders en arrière-plan partout."
            + " Réglages propres à chaque jeu (Eden, RPCS3, Azahar, Cemu) ou généraux (PCSX2, PPSSPP, Vita3K) ; désactiver remet ceux d'origine."
            + (App.Settings.Emu.Optimize && applied > 0 ? $" {applied} fichier{(applied > 1 ? "s" : "")} de réglages modifié{(applied > 1 ? "s" : "")}." : "");
        string List(string name, List<Tweak> t) => name + " : " + string.Join(" · ", t.Select(x => x.Label));
        OptimizeToggle.ToolTip = string.Join("\n", List("Switch (Eden et variantes)", EmuTuning.SwitchTweaks(pc)), List("PS3 (RPCS3)", ps3), List("Wii U (Cemu)", EmuTuning.WiiUTweaks(pc)),
            List("3DS (Azahar, Lime3DS, Citra)", EmuTuning.N3dsTweaks(pc)), List("PS2 (PCSX2)", EmuTuning.Ps2Tweaks(pc)), List("PSP (PPSSPP)", EmuTuning.PspTweaks(pc)), List("PS Vita (Vita3K)", EmuTuning.VitaTweaks(pc)));
    }

    private void AutoBest_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Emu.AutoBest = AutoBestToggle.IsChecked == true;
        App.SaveSettings();
        if (_hero != null) ShowHero(_hero, HeroLabel.Text);
    }

    private async void Optimize_Click(object sender, RoutedEventArgs e)
    {
        bool on = OptimizeToggle.IsChecked == true;
        App.Settings.Emu.Optimize = on;
        App.SaveSettings();
        OptimizeToggle.IsEnabled = false;
        try
        {
            if (on)
            {
                // Tout de suite pour toute la bibliothèque (et de nouveau avant chaque lancement, pour les nouveaux jeux).
                var targets = _games.Select(g => (g.Title, Copy: g.PlayCopy())).Where(x => x.Copy != null).ToList();
                var results = await Task.Run(() => targets.Select(x => EmuTuning.Apply(x.Copy!.Emulator, x.Copy.Rom, x.Title)).ToList());
                int ok = results.Count(r => r.Applied);
                var skipped = results.Where(r => !r.Applied).Select(r => r.Message).Distinct().ToList();
                App.Toast(ok > 0 ? $"Réglages optimisés appliqués à {ok} jeu{(ok > 1 ? "x" : "")}." + (skipped.Count > 0 ? " " + skipped[0] : "") : skipped.FirstOrDefault() ?? "Aucun jeu compatible.");
            }
            else
            {
                int n = await Task.Run(EmuTuning.RestoreAll);
                App.Toast(n > 0 ? $"Réglages d'origine remis pour {n} jeu{(n > 1 ? "x" : "")}." : "Aucun réglage à retirer.");
            }
        }
        catch (Exception ex)
        {
            Log.Error("Réglages optimisés", ex);
            App.Toast("Réglages optimisés : " + ex.Message, true);
        }
        finally
        {
            OptimizeToggle.IsEnabled = true;
            RefreshPerf();
        }
    }

    private void Save()
    {
        _libraryDirty = true;
        App.Settings.Emulators = _emulators.ToList();
        App.SaveSettings();
    }

    // ───────────── Détection / ajout ─────────────
    private async void Detect_Click(object sender, RoutedEventArgs e) => await DetectAsync(silent: false);

    private async Task DetectAsync(bool silent)
    {
        DetectButton.IsEnabled = false;
        DetectButton.Content = "Recherche…";
        try
        {
            var existing = _emulators.ToList();
            var found = await Task.Run(() => EmulatorService.Detect(existing));
            foreach (var emu in found)
            {
                await EmulatorService.EnsureIconAsync(emu);
                _emulators.Add(emu);
            }
            App.Settings.EmulatorsScanned = true;
            Save();
            RefreshEmpty();
            if (_emulators.Count > 0 && EmuList.SelectedIndex < 0) EmuList.SelectedIndex = 0;
            _libraryDirty = true;
            _ = BuildLibraryAsync();
            if (found.Count > 0) App.Toast($"{found.Count} émulateur{(found.Count > 1 ? "s" : "")} trouvé{(found.Count > 1 ? "s" : "")} : {string.Join(", ", found.Select(f => f.Name))}.");
            else if (_emulators.Count == 0 && !silent) App.Toast("Aucun émulateur trouvé. Utilisez « Ajouter un émulateur » pour en indiquer un.");
            // Les jeux aussi, où qu'ils soient sur le PC : l'onglet se met à jour quand la recherche se termine.
            if (!silent && _emulators.Count > 0)
            {
                DetectButton.Content = "Recherche des jeux…";
                App.Toast(await App.EmuWatch.SearchNowAsync());
            }
        }
        catch (Exception ex)
        {
            Log.Error("Détection des émulateurs", ex);
            App.Toast("Détection : " + ex.Message, true);
        }
        finally
        {
            DetectButton.IsEnabled = true;
            DetectButton.Content = "Détecter";
        }
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Exécutable de l'émulateur", Filter = "Programmes (*.exe)|*.exe" };
        if (dlg.ShowDialog() != true) return;
        if (_emulators.Any(x => x.ExePath.Equals(dlg.FileName, StringComparison.OrdinalIgnoreCase))) { App.Toast("Cet émulateur est déjà dans la liste."); return; }
        var emu = EmulatorService.Create(dlg.FileName, EmulatorService.Identify(dlg.FileName));
        emu.RomFolders = await Task.Run(() => EmulatorService.SuggestRomFolders(emu));
        await EmulatorService.EnsureIconAsync(emu);
        _emulators.Add(emu);
        Save();
        RefreshEmpty();
        EmuList.SelectedItem = emu;
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        if (!Dialogs.Confirm("Retirer l'émulateur", $"Retirer « {_current.Name} » de la liste ? L'émulateur et ses jeux restent sur le disque.", "Retirer", danger: true)) return;
        _emulators.Remove(_current);
        Save();
        _libraryDirty = true;
        RefreshEmpty();
        if (_emulators.Count > 0) EmuList.SelectedIndex = 0;
    }

    // ───────────── Détail ─────────────
    private void EmuList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _current = EmuList.SelectedItem as Emulator;
        DetailGrid.Visibility = _current == null ? Visibility.Hidden : Visibility.Visible;
        if (_current == null) return;
        _loading = true;
        NameBox.Text = _current.Name;
        PlatformBox.Text = _current.Platform;
        ArgsBox.Text = _current.Args;
        ExtBox.Text = _current.Extensions;
        BoostToggle.IsChecked = _current.BoostOnLaunch;
        SearchBox.Text = "";
        _loading = false;
        RefreshDetail();
        _ = ScanAsync();
    }

    private void RefreshDetail()
    {
        if (_current == null) return;
        ExeText.Text = _current.Exists ? _current.ExePath : "Introuvable : " + _current.ExePath;
        ExeText.ToolTip = _current.ExePath;
        RunButton.IsEnabled = _current.Exists;
        DetailIcon.Source = new CoverConverter().Convert(_current.IconPath, typeof(object), null!, System.Globalization.CultureInfo.CurrentCulture) as System.Windows.Media.ImageSource;
        string hint = EmulatorService.HintFor(_current);
        HintText.Text = "{rom} est remplacé par le chemin du jeu choisi." + (hint.Length > 0 ? " " + hint : "");
        FoldersList.ItemsSource = _current.RomFolders.Concat(_current.RomFiles).ToList();
        NoFolders.Visibility = _current.RomFolders.Count + _current.RomFiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Field_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading || _current == null) return;
        string name = NameBox.Text.Trim();
        bool rescan = ExtBox.Text.Trim() != _current.Extensions;
        if (name.Length > 0) _current.Name = name; else NameBox.Text = _current.Name;
        _current.Platform = PlatformBox.Text.Trim();
        _current.Args = ArgsBox.Text.Trim();
        _current.Extensions = ExtBox.Text.Trim();
        _current.Refresh();
        Save();
        if (rescan) _ = ScanAsync();
    }

    private void BoostToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        _current.BoostOnLaunch = BoostToggle.IsChecked == true;
        Save();
    }

    private async void ChangeExe_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        var dlg = new OpenFileDialog { Title = "Exécutable de l'émulateur", Filter = "Programmes (*.exe)|*.exe" };
        try { dlg.InitialDirectory = Path.GetDirectoryName(_current.ExePath) ?? ""; } catch { }
        if (dlg.ShowDialog() != true) return;
        _current.ExePath = dlg.FileName;
        _current.IconPath = "";
        await EmulatorService.EnsureIconAsync(_current);
        _current.Refresh();
        Save();
        RefreshDetail();
        _ = ScanAsync();
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        var dlg = new OpenFolderDialog { Title = $"Dossier contenant les jeux pour {_current.Name}", Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        foreach (string folder in dlg.FolderNames)
        {
            _current.IgnoredFolders.RemoveAll(i => EmulatorService.IsSameOrInside(i, folder) || EmulatorService.IsSameOrInside(folder, i));
            if (!_current.RomFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) _current.RomFolders.Add(folder);
        }
        Save();
        RefreshDetail();
        _ = ScanAsync();
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null || (sender as FrameworkElement)?.DataContext is not string folder) return;
        _current.RomFolders.Remove(folder);
        _current.RomFiles.Remove(folder);
        // Retiré par l'utilisateur : la recherche automatique ne le remet pas.
        if (!_current.IgnoredFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) _current.IgnoredFolders.Add(folder);
        Save();
        RefreshDetail();
        _ = ScanAsync();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not string folder) return;
        if (File.Exists(folder))
        {
            Admin.OpenInBackground(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{folder}\"", null);
            return;
        }
        if (!Directory.Exists(folder)) { App.Toast("Ce dossier n'existe plus.", true); return; }
        Admin.OpenInBackground(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{folder}\"", null);
    }

    // ───────────── Jeux ─────────────
    /// <summary>
    /// Actualiser : cherche aussi les dossiers de jeux nouveaux (ceux de l'émulateur et les dossiers « ROM »), et sur tout le PC
    /// si l'émulateur n'a aucun jeu ou si l'un de ses dossiers a disparu.
    /// </summary>
    private async void Rescan_Click(object sender, RoutedEventArgs e)
    {
        var emu = _current;
        if (emu == null) return;
        RomsTitle.Text = "Jeux — recherche des dossiers…";
        var found = await Task.Run(() => EmuImport.Folders(emu).Concat(EmulatorService.SuggestRomFolders(emu)).ToList());
        var added = found.Where(f => !emu.RomFolders.Any(r => EmulatorService.IsSameOrInside(f, r)) && !EmulatorService.Ignored(emu, f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (added.Count > 0)
        {
            emu.RomFolders.AddRange(added);
            Save();
            RefreshDetail();
            App.Toast(added.Count == 1 ? "Dossier de jeux ajouté : " + added[0] : $"{added.Count} dossiers de jeux ajoutés.");
        }
        await ScanAsync();
        if (emu != _current || _roms.Count > 0 && !emu.RomFolders.Any(RomFinder.Gone)) return;
        RomsTitle.Text = "Jeux — recherche sur tout le PC…";
        string result = await App.EmuWatch.SearchNowAsync();
        App.Toast(result);
        if (emu != _current) return;
        RefreshDetail();
        await ScanAsync();
    }

    private async Task ScanAsync()
    {
        var emu = _current;
        if (emu == null) return;
        int token = ++_scanToken;
        RomsTitle.Text = "Jeux — lecture des dossiers…";
        List<RomEntry> roms;
        try { roms = await Task.Run(() => EmulatorService.ScanRoms(emu)); }
        catch (Exception ex) { Log.Error("Analyse des ROM", ex); roms = new(); }
        if (token != _scanToken || emu != _current) return;   // une autre analyse a démarré entre-temps
        _roms = roms;
        emu.RomCount = roms.Count;
        ApplyFilter();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e) { if (!_loading) ApplyFilter(); }

    private void ApplyFilter()
    {
        string q = SearchBox.Text.Trim();
        var shown = q.Length == 0 ? _roms : _roms.Where(r => r.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || r.Detail.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        RomList.ItemsSource = shown;
        RomsTitle.Text = _roms.Count == 0 ? "Jeux" : shown.Count == _roms.Count ? $"Jeux ({_roms.Count})" : $"Jeux ({shown.Count} sur {_roms.Count})";
        NoRoms.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_current == null) return;
        NoRoms.Text = _roms.Count > 0 ? "Aucun jeu ne correspond à la recherche."
            : _current.RomFolders.Count + _current.RomFiles.Count == 0 ? $"Aucun jeu {_current.Platform} trouvé sur ce PC. Copiez-en un où vous voulez, AstraHub le trouvera ; ou ajoutez son dossier ci-dessus."
            : _current.RomFolders.FirstOrDefault(RomFinder.Gone) is { } gone ? $"Le dossier {gone} n'existe plus. AstraHub cherche ses jeux sur tout le PC et les suit s'ils ont été déplacés ; s'ils n'y sont plus, remettez-les dans n'importe quel dossier."
            : EmulatorService.ExtensionSet(_current).Count == 0 && _current.Family != "rpcs3" ? "Indiquez les extensions de vos jeux (par exemple .iso .chd) pour les lister."
            : $"Aucun fichier {_current.Extensions} dans les dossiers indiqués.";
        if (_roms.Count >= EmulatorService.MaxRoms) NoRoms.Text = $"Liste limitée aux {EmulatorService.MaxRoms} premiers jeux.";
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_current != null) await LaunchAsync(_current, null);
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_current != null && (sender as FrameworkElement)?.DataContext is RomEntry rom) await LaunchAsync(_current, rom);
    }

    private async void RomList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Le double-clic sur le bouton « Jouer » est déjà traité par le bouton.
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) return;
        if (_current != null && RomList.SelectedItem is RomEntry rom) await LaunchAsync(_current, rom);
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    internal static async Task<bool> LaunchAsync(Emulator emu, RomEntry? rom, string? title = null, Action<bool, TimeSpan>? finished = null, string? state = null)
    {
        // Réglages optimisés : écrits dans les réglages propres au jeu juste avant son lancement.
        if (rom != null && App.Settings.Emu.Optimize && EmuTuning.Supports(emu))
        {
            var tuned = await Task.Run(() => EmuTuning.Apply(emu, rom, title ?? rom.Name));
            if (!tuned.Applied) App.Toast(tuned.Message);
        }
        if (!emu.Exists) { App.Toast($"Exécutable introuvable pour {emu.Name}. Utilisez « Changer… » dans la vue Émulateurs.", true); return false; }
        if (rom != null && !File.Exists(rom.Path) && !Directory.Exists(rom.Path)) { App.Toast("Ce jeu n'existe plus à cet emplacement.", true); return false; }
        // Manette du joueur 1 : celle qui est branchée (DualSense, DualShock 4 ou Xbox) — PCSX2, RPCS3, Eden et dérivés.
        if (EmuImport.FamilyOf(emu) is "pcsx2" or "rpcs3" or "yuzu")
        {
            var pad = await Task.Run(() => EmuPads.Ensure(emu));
            if (pad.Changed || pad.Message.Contains("jamais été liée")) App.Toast(pad.Message);
        }
        try { return await EmulatorService.LaunchAsync(emu, rom, finished, state); }
        catch (Exception ex)
        {
            Log.Error("Lancement de " + emu.Name, ex);
            App.Toast("Lancement impossible : " + ex.Message, true);
            return false;
        }
    }
}
