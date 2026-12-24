using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Latency, dans le style de la page de jeu : bandeau d'état avec la tuile radar, latence mesurée et valeurs lues en
/// direct (minuteur de Windows, fréquence de l'écran), réglages de Windows sur deux colonnes, réglages du pilote AMD à
/// part, mode hardcore en orange. Chaque valeur d'origine est enregistrée avant d'être modifiée.
/// </summary>
public sealed class LatencyView : UserControl
{
    private static LatencyOptions Opt => App.Settings.Latency;

    private readonly ModeHero _hero = new(true, "Latency");
    private readonly Button _toggle;
    private readonly TextBlock _toggleText, _testText, _smartText;
    private readonly Button _smart;
    private string _smartStatus = "";
    private bool _testing;
    private readonly UniformGrid _stats = new() { Rows = 1, Columns = 4, Margin = new Thickness(0, 14, -12, 14) };
    private readonly Dictionary<string, Option> _byKey = new();
    private readonly List<Option> _windows = new(), _amd = new();
    private readonly TextBlock _winCount = new(), _amdCount = new(), _gamesCount = new();
    private readonly StackPanel _games = new();
    private readonly Border _gamesCard;
    private readonly TextBlock _amdNote;
    private readonly Border _padCard, _motionCard;
    private readonly StackPanel _motion = new();
    private readonly TextBlock _motionCount = new();
    private readonly StackPanel _clicks = new();
    private readonly TextBlock _clickStatus = Dim("", 12.5), _clickCount = new();
    private readonly TextBlock _clickText;
    private readonly PerfEffect _effect;
    private bool _busy;
    private (string Timer, string Screen, string ScreenDetail, bool ScreenMax) _live = ("…", "…", "", true);

    public LatencyView()
    {
        _effect = new PerfEffect("latency", "mode Latency", p => p.Latency, () => App.Latency.IsActive,
            on => Task.Run(() => { if (on) App.Latency.Apply(); else App.Latency.Restore(); }));

        // ── Bandeau ──
        _toggle = PerfParts.Button("\uEC4A", "Activer", "PrimaryButton", Toggle, out _toggleText);
        var test = PerfParts.Button("\uE9D9", "Test précis (≈ 2 min)", "GhostButton", Test, out _testText);
        test.ToolTip = "Pendant une partie : 40 s sans le mode Latency, puis 40 s avec, au même endroit. Le mode est ensuite remis comme avant.";
        var report = PerfParts.Button("\uE9F9", "Dernier rapport", "GhostButton", ShowReport, out _);
        report.ToolTip = "Détail de ce qui a été modifié à la dernière activation.";
        _smart = PerfParts.Button("\uE945", "Latency intelligent", "GhostButton", ToggleSmart, out _smartText);
        ToolTipService.SetShowDuration(_smart, 30000);
        _hero.Buttons.Children.Add(_toggle);
        _hero.Buttons.Children.Add(_smart);
        _hero.Buttons.Children.Add(test);
        _hero.Buttons.Children.Add(report);

        // ── Windows et écran ──
        Add(_windows, "GameFocus", "\uE950", "Jeu jamais bridé", "en jeu", "Windows ne bride jamais les threads du jeu par économie d'énergie, et les applications de fond passent en retrait : elles ne prennent plus le processeur au mauvais moment. La priorité du jeu n'est pas changée (aucun gain mesuré). Rendu à la fin de la partie.",
            () => Opt.GameFocus, v => Opt.GameFocus = v);
        Add(_windows, "TimerResolution", "\uE916", "Minuteur Windows à 0,5 ms", "en jeu", "Rend plus précis les limiteurs d'images des jeux qui attendent avec le minuteur de Windows : mesuré ici, une attente de 1 ms dure 1,5 ms au lieu de 2 quand le minuteur passe de 1 à 0,5 ms. Sans effet sur les autres jeux. Windows 11 : autorisation posée une fois, aucun effet avant le redémarrage suivant.",
            () => Opt.TimerResolution, v => Opt.TimerResolution = v);
        Add(_windows, "UsbAwake", "\uE962", "Souris et manettes jamais en veille", null, "Désactive la veille sélective USB : souris, clavier et manettes ne mettent plus quelques millisecondes à se réveiller après une pause.",
            () => Opt.UsbAwake, v => Opt.UsbAwake = v);
        Add(_windows, "NagleOff", "\uE701", "Réseau sans attente (Nagle)", null, "Les petits paquets partent tout de suite au lieu d'être regroupés. Utile pour les jeux en ligne qui passent par TCP (MMO, certains jeux de stratégie) ; sans effet sur ceux en UDP (la plupart des FPS). Complet après redémarrage.",
            () => Opt.NagleOff, v => Opt.NagleOff = v);
        Add(_windows, "WindowsVrrOff", "\uE7F4", "Fréquence variable de Windows coupée", null, "Réglage « Fréquence de rafraîchissement variable » des paramètres graphiques de Windows. Déconseillé : aucun gain de latence mesurable, et les jeux DirectX 11 en fenêtre sans bordure perdent la fréquence variable (déchirures). Coupé par défaut.",
            () => Opt.WindowsVrrOff, v => Opt.WindowsVrrOff = v);
        Add(_windows, "WindowedOptimizations", "\uE737", "Optimisations des jeux fenêtrés", null, "Affichage direct (« flip ») pour les jeux DirectX 10/11 en fenêtre ou sans bordure.",
            () => Opt.WindowedOptimizations, v => Opt.WindowedOptimizations = v);
        Add(_windows, "MaxRefresh", "\uE7F4", "Fréquence d'affichage maximale", null, "Passe chaque écran à la fréquence la plus haute disponible pour sa définition.",
            () => Opt.MaxRefresh, v => Opt.MaxRefresh = v);
        Add(_windows, "Multimedia", "\uE767", "Planificateur multimédia", null, "Réserve processeur des tâches de fond à 10 % et réseau non bridé pendant le son (administrateur requis).",
            () => Opt.Multimedia, v => Opt.Multimedia = v);
        Add(_windows, "MouseAccelOff", "\uE962", "Accélération de la souris coupée", null, "Mouvement 1:1. N'agit pas sur la latence, mais sur la régularité de la visée.",
            () => Opt.MouseAccelOff, v => Opt.MouseAccelOff = v);

        // ── Pilote AMD ──
        Add(_amd, "FreeSyncOff", "\uE7F4", "FreeSync / VRR désactivé", null, "Fréquence fixe. Déconseillé : FreeSync n'ajoute pas de latence par lui-même, le couper n'a rien apporté en mesure, donne des déchirures, et une fenêtre posée sur le jeu (vidéo en incrustation) peut alors forcer Windows à recomposer l'image. L'écran clignote une seconde au changement. Coupé par défaut.\n\nLe réglage FreeSync du menu de l'écran ne peut pas être changé par un logiciel ; une fois FreeSync coupé dans le pilote, il n'a plus d'effet.",
            () => Opt.FreeSyncOff, v => Opt.FreeSyncOff = v);
        Add(_amd, "VsrOff", "\uE740", "Virtual Super Resolution désactivé", null, "Supprime le rendu en définition supérieure remis à l'échelle par la carte.",
            () => Opt.VsrOff, v => Opt.VsrOff = v);
        Add(_amd, "AntiLagOn", "\uEC4A", "Radeon Anti-Lag activé", null, "Le pilote retient le processeur pour que l'image parte au plus près de votre dernière action. Quand Latency intelligent pose Chill (carte graphique saturée), elle prend le relais pendant la partie : Chill et Anti-Lag ne peuvent pas être actifs ensemble. Anti-Lag revient à la fin.",
            () => Opt.AntiLagOn, v => Opt.AntiLagOn = v);
        Add(_amd, "AfmfOff", "\uE9D9", "AMD Fluid Motion Frames désactivé", null, "La génération d'images du pilote garde une image en réserve pour en inventer une entre deux : la latence monte d'environ une image rendue. Elle est coupée tant que le mode est actif, et remise comme avant à la désactivation. La génération d'images réglée dans le jeu (FSR, XeSS) n'est pas touchée. Un profil de jeu dans AMD Software qui active AFMF garde la main sur ce jeu.",
            () => Opt.AfmfOff, v => Opt.AfmfOff = v);
        Add(_amd, "VSyncOff", "\uE711", "Synchronisation verticale désactivée", null, "Aucune attente du rafraîchissement de l'écran, même si le jeu la demande.",
            () => Opt.VSyncOff, v => Opt.VSyncOff = v);
        Add(_amd, "EnhancedSyncOff", "\uE711", "Enhanced Sync désactivé", null, "Évite la file d'images supplémentaire de ce mode.",
            () => Opt.EnhancedSyncOff, v => Opt.EnhancedSyncOff = v);
        Add(_amd, "ChillOff", "\uE916", "Radeon Chill désactivé", null, "Chill « variable » baisse le nombre d'images quand vous bougez peu, ce qui allonge le délai : il est coupé. Latency intelligent utilise Chill autrement, en limite fixe (minimum = maximum), seulement pendant les parties où la carte graphique sature.",
            () => Opt.ChillOff, v => Opt.ChillOff = v);
        Add(_amd, "RadeonBoost", "\uE945", "Radeon Boost", "image", "Quand vous bougez vite la vue, le pilote baisse la finesse de l'image pour calculer plus d'images : la latence descend avec. Contrepartie : image moins nette en mouvement, surtout sur les bords. Seulement dans les jeux prévus par AMD (Cyberpunk 2077 en fait partie), sans effet ailleurs. Coupé par défaut. Remis comme avant à la désactivation.",
            () => Opt.RadeonBoost, v => { Opt.RadeonBoost = v; Task.Run(App.Latency.BoostChanged); }, ConfirmBoost);

        var winCard = Card(Header("Windows et écran", _winCount, Glyph("\uE770", 13).Tweak(g => g.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"))),
            Options(_windows.Select(o => (UIElement)o.Root).ToList(), 2), new Thickness(0, 0, 0, 12));

        var badge = new Border { Background = new SolidColorBrush(Color.FromRgb(0xED, 0x1C, 0x24)), CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "AMD", FontSize = 10, FontWeight = FontWeights.ExtraBold, Foreground = Brushes.White } };
        _amdNote = Dim("", 11.5).Tweak(t => t.Margin = new Thickness(0, 10, 0, 2));
        var amdBody = new StackPanel();
        amdBody.Children.Add(Options(_amd.Select(o => (UIElement)o.Root).ToList(), 1));
        amdBody.Children.Add(_amdNote);
        var amdCard = Card(Header("Pilote Radeon", _amdCount, badge), amdBody, new Thickness(0));
        amdCard.ToolTip = "Mêmes réglages que dans AMD Software: Adrenalin, écrits directement dans le pilote. Si le profil d'un jeu dans Adrenalin dit le contraire, il passerait devant : tant que Latency est activé, ce jeu utilise une copie de son profil sans ce réglage. L'original revient à l'identique ensuite.";
        ToolTipService.SetShowDuration(amdCard, 30000);

        // ── Hardcore ──
        var noIdle = new Option("\uE7BA", "Processeur jamais en veille en jeu", null, "", () => Opt.HardcoreNoIdle, v => Opt.HardcoreNoIdle = v, ConfirmNoIdle);
        noIdle.Changed += RefreshState;
        _byKey["HardcoreNoIdle"] = noIdle;
        var sw = (CheckBox)((DockPanel)noIdle.Root.Child).Children[1];
        ((DockPanel)noIdle.Root.Child).Children.Remove(sw);
        sw.LayoutTransform = null;
        sw.Margin = new Thickness(0);
        var hardcore = Hardcore("\uE7BA", "Hardcore · Processeur jamais en veille en jeu",
            Dim("Un peu moins de latence, mais le processeur chauffe et consomme plus pendant la partie."), sw,
            "Pendant la partie seulement, les cœurs du processeur n'ont plus le droit de s'endormir : aucun délai de réveil, latence système la plus basse et la plus stable. Contrepartie : consommation et chaleur bien plus élevées tant que la partie dure. Rendu à la fin de la partie. Agit quand le mode Latency est activé.");

        var left = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(winCard);
        left.Children.Add(hardcore);
        var lower = new Grid();
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        lower.Children.Add(left);
        amdCard.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(amdCard, 1);
        lower.Children.Add(amdCard);

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16) };
        page.Children.Add(_hero);
        page.Children.Add(_stats);

        // ── Du clic à l'écran ──
        var clickButton = PerfParts.Button("\uE962", "Lancer le test", "GhostButton", StartClickTest, out _clickText);
        clickButton.Margin = new Thickness(16, 0, 0, 0);
        clickButton.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(clickButton, Dock.Right);
        var clickIntro = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        clickIntro.Children.Add(clickButton);
        clickIntro.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = {
            Dim("Vous cliquez dans le jeu, AstraHub chronomètre jusqu'à la première image qui réagit, génération d'images du jeu comprise."), _clickStatus } });
        _clickStatus.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        _clickStatus.Margin = new Thickness(0, 4, 0, 0);
        var clickBody = new StackPanel { Children = { clickIntro, _clicks } };
        var clickCard = Card(Header("Du clic à l'écran", _clickCount), clickBody, new Thickness(0, 0, 0, 12));
        clickCard.ToolTip = "Le délai compte l'attente du jeu, le calcul de l'image, la file et la génération d'images du jeu. Il ne compte ni la souris elle-même, ni le temps de réaction de la dalle, et il comprend le début de l'animation du jeu : "
            + "comparez les tests d'un même jeu, faits avec la même action.\n\nWindows copie le centre de l'écran le temps du test ; l'image est réduite et comparée en mémoire, jamais enregistrée. Aucun clic n'est simulé et rien n'est écrit dans le jeu.";
        ToolTipService.SetShowDuration(clickCard, 30000);
        page.Children.Add(clickCard);
        // ── Radeon Boost : affiché quand l'option est activée ou déjà mesurée ──
        _motionCard = Card(Header("Radeon Boost en mouvement", _motionCount), _motion, new Thickness(0, 0, 0, 12));
        _motionCard.ToolTip = "Radeon Boost n'agit que quand la vue bouge vite. Pendant vos parties, AstraHub compare chaque mouvement rapide aux moments immobiles juste avant et juste après, avec les images comptées par Windows. "
            + "Les parties sans Radeon Boost servent de témoin.\n\nSeule la vitesse de la souris ou du joystick droit est relevée : ni les clics, ni le clavier. Les millisecondes sont estimées à partir des images gagnées.";
        ToolTipService.SetShowDuration(_motionCard, 30000);
        page.Children.Add(_motionCard);
        // ── Manette Xbox en Bluetooth : affiché seulement quand elle est reliée ainsi ──
        _padCard = Card(Header("Manette", null), PadRow(), new Thickness(0, 0, 0, 12));
        _padCard.Visibility = Visibility.Collapsed;
        page.Children.Add(_padCard);
        _gamesCard = Card(Header("Où part la latence dans vos jeux", _gamesCount), _games, new Thickness(0, 0, 0, 12));
        page.Children.Add(_gamesCard);
        page.Children.Add(lower);
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        this.Bind<Action>(h => App.Latency.Changed += h, h => App.Latency.Changed -= h, () => Dispatcher.BeginInvoke(() => { RefreshState(); RefreshCurrent(); }));
        this.Bind<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(() => { if (IsVisible) RefreshStats(); }));
        IsVisibleChanged += (_, _) => { if (IsVisible) { RefreshState(); RefreshCurrent(); } };
        // Limite d'images posée, ajustée ou rendue en pleine partie : affichée en direct.
        this.Bind<Action>(h => App.GameBoost.Changed += h, h => App.GameBoost.Changed -= h, () => Dispatcher.BeginInvoke(() => { if (IsVisible) RefreshCurrent(); }));
        this.Bind<Action>(h => ClickTester.Changed += h, h => ClickTester.Changed -= h, () => Dispatcher.BeginInvoke(RefreshClicks));
        RefreshClicks();
        RefreshState();
        RefreshStats();
        RefreshCurrent();
    }

    private void Add(List<Option> list, string key, string glyph, string title, string? when, string description, Func<bool> get, Action<bool> set, Func<bool>? confirmOn = null)
    {
        var o = new Option(glyph, title, when, description, get, set, confirmOn);
        o.Changed += RefreshState;
        list.Add(o);
        _byKey[key] = o;
    }

    private static bool ConfirmBoost() => Dialogs.Confirm("Radeon Boost",
        "Le pilote AMD baisse la finesse de l'image pendant vos mouvements rapides :\n\n"
        + "• Gain : plus d'images par seconde en mouvement, donc moins de latence. Il change selon le jeu : AstraHub le mesure tout seul, en comparant vos parties avec et sans.\n"
        + "• Contrepartie : image moins nette quand la vue bouge vite, surtout sur les bords.\n"
        + "• Seulement dans les jeux prévus par AMD, sans effet ailleurs.\n"
        + "• Radeon Chill reste coupé, et Latency intelligent passe avant s'il est activé.\n\n"
        + "Ce n'est pas de l'overclocking. Tout revient comme avant quand vous coupez l'option ou le mode Latency.",
        "Activer");

    private static bool ConfirmNoIdle() => Dialogs.Confirm("Mode hardcore Latency",
        "Processeur jamais en veille pendant vos parties :\n\n"
        + "• Gain : les cœurs ne s'endorment plus, donc plus aucun délai de réveil. C'est la latence système la plus basse et la plus régulière (gain de l'ordre de la fraction de milliseconde).\n"
        + "• Contrepartie : tant que la partie dure, le processeur consomme et chauffe nettement plus, même dans les menus. Ventilateurs plus bruyants, températures plus hautes ; à éviter sur un PC portable ou avec un refroidissement juste.\n"
        + "• Seulement pendant les parties : le repos normal du processeur revient à la fin de chaque partie, à la fermeture d'AstraHub, et au démarrage suivant si AstraHub s'est arrêté brutalement.\n\n"
        + "Le mode Latency doit être activé pour que ce réglage agisse.",
        "Activer le mode hardcore", danger: true);

    private void RefreshState()
    {
        bool on = App.Latency.IsActive;
        _hero.Show(on);
        int w = _windows.Count(o => o.On), a = _amd.Count(o => o.On);
        _winCount.Text = $"{w} / {_windows.Count}";
        _amdCount.Text = $"{a} / {_amd.Count}";
        if (_busy) return;
        _toggleText.Text = on ? "Désactiver" : "Activer";
        ShowSmart();
        _hero.Title.Text = on ? $"Actif depuis le {App.Latency.ActiveSince:dd/MM à HH:mm}" : "Désactivé";
        if (on)
            _hero.SetMeta(($"{w}", true), (w > 1 ? " réglages Windows · " : " réglage Windows · ", false), ($"{a}", true), (a > 1 ? " réglages du pilote AMD · " : " réglage du pilote AMD · ", false),
                ("reste en place jusqu'à la désactivation", false));
        else
            _hero.SetMeta(("Rien n'est modifié. Les réglages s'appliquent dès que vous l'activez, et tout revient comme avant à la désactivation.", false));
        RefreshStats();
    }

    // ───────────── Mesures ─────────────
    private void RefreshStats()
    {
        var sum = _effect.Compute();
        _stats.Children.Clear();
        var with = sum.AllWith;
        if (with is { FullMs: > 0 })
        {
            string detail = sum.LatencyDelta is double d ? PerfEffect.Summary.Unsure(d) ? "pas d'écart sûr avec ou sans Latency" : $"{PerfEffect.Signed(d, "ms")} par rapport à sans" : "moyenne des parties avec Latency";
            _stats.Children.Add(GameView.Stat("Latence", FullLatency.Text(with.FullMs), detail, PerfGrade.Latency(with.FullMs), PerfGrade.LatencyHelp + ". Moyenne des parties avec le mode Latency. Le test « Du clic à l'écran » donne la valeur exacte et recale cette estimation."));
        }
        else _stats.Children.Add(GameView.Stat("Latence", "—", sum.With == 0 ? "jouez une partie avec Latency" : "non mesurable dans ce mode d'affichage", null, null));

        string explain = _effect.Explain(sum);
        _stats.Children.Add(GameView.Stat("Parties mesurées", $"{sum.With + sum.Without}", $"{sum.With} avec · {sum.Without} sans Latency" + (sum.Test != null ? " · 1 test" : "")
            + (sum.Skipped.Count > 0 ? $" · {sum.Skipped.Count} jeu{(sum.Skipped.Count > 1 ? "x" : "")} écarté{(sum.Skipped.Count > 1 ? "s" : "")}" : ""), null,
            string.Join("\n\n", new[] { "Parties de 3 minutes et plus, mesurées par AstraHub. Il en faut avec et sans le mode, sur le même jeu et avec les mêmes réglages graphiques, pour comparer.",
                PerfEffect.Trust(sum), explain, sum.Test?.Verdict is { Length: > 0 } verdict ? $"Dernier test précis ({sum.Test.Game}, {sum.Test.Date:dd/MM}) : {verdict}" : "" }.Where(t => t.Length > 0))));

        bool fine = _live.Timer.StartsWith("0,") || _live.Timer.StartsWith("1 ") || _live.Timer.StartsWith("1,0");
        _stats.Children.Add(GameView.Stat("Minuteur Windows", _live.Timer, Opt.TimerResolution ? "lu en direct · 0,5 ms pendant les parties" : "lu en direct",
            _live.Timer == "…" ? null : fine ? (PerfGrade.Level.Good, "Précis") : (PerfGrade.Level.Mid, "Réglage normal"),
            "Précision actuelle du minuteur de Windows. 15,6 ms est la valeur normale hors jeu ; avec le mode Latency, elle passe à 0,5 ms pendant les parties."));
        _stats.Children.Add(GameView.Stat("Écran", _live.Screen, _live.ScreenDetail,
            _live.Screen == "…" || _live.Screen == "—" ? null : _live.ScreenMax ? (PerfGrade.Level.Good, "Au maximum") : (PerfGrade.Level.Mid, "Plus possible"),
            "Fréquence actuelle de l'écran principal, lue en direct."));
        RefreshGames();
        ShowMotion(App.Play.Sessions, Opt.RadeonBoost && !Opt.SmartCap && App.Latency.IsActive);
    }

    // ───────────── Radeon Boost en mouvement ─────────────
    /// <param name="waiting">Radeon Boost est activé : on dit quoi faire tant que rien n'est mesuré.</param>
    internal void ShowMotion(IEnumerable<PlaySession> sessions, bool waiting)
    {
        var rows = sessions.Where(s => s.Perf is { MotionOn: not null } or { MotionOff: not null }).GroupBy(s => s.Key)
            .Select(g => g.OrderByDescending(s => s.Start).Take(10).ToList()).Where(g => g.Any(s => s.Perf!.MotionOn != null)).OrderByDescending(g => g[0].Start).Take(5).ToList();
        _motionCard.Visibility = rows.Count > 0 || waiting ? Visibility.Visible : Visibility.Collapsed;
        ((UIElement)_motionCount.Parent).Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _motionCount.Text = $"{rows.Count}";
        _motion.Children.Clear();
        foreach (var g in rows) _motion.Children.Add(MotionRow(g));
        if (rows.Count == 0 && waiting)
            _motion.Children.Add(Line("…", "Accent", "Radeon Boost", "activé", "Jouez normalement, il n'y a rien à faire", "Text",
                "AstraHub compare vos images par seconde quand la vue bouge vite et quand elle est immobile. Il faut aussi une partie du même jeu sans Radeon Boost, pour comparer."));
    }

    /// <param name="game">Parties d'un même jeu, la plus récente d'abord.</param>
    private static UIElement MotionRow(List<PlaySession> game)
    {
        var on = game.Select(s => s.Perf!.MotionOn).Aggregate(MotionResult.Merge)!;
        var off = game.Select(s => s.Perf!.MotionOff).Aggregate(MotionResult.Merge);
        var last = game.First(s => s.Perf!.MotionOn != null);
        var v = MotionGain.Read(on, off, last.Perf!.FullMs);
        string color = v.Sure switch { 1 => "Good", -1 => "Bad", 0 => "Warn", _ => "Text" };
        string value = v.Sure is null ? "…" : v.Sure == 0 ? "≈ 0 ms" : v.Ms != 0 ? $"≈ {(v.Ms < 0 ? "−" : "+")}{Math.Abs(v.Ms):0} ms" : $"{(v.Percent < 0 ? "−" : "+")}{Math.Abs(v.Percent):0} %";
        return Line(value, color, last.Name, $"{last.Perf.Fps:0} FPS en moyenne · {last.Start:dd/MM}", v.Head, color, v.Advice);
    }

    // ───────────── Du clic à l'écran ─────────────
    private void RefreshClicks()
    {
        bool running = ClickTester.Running;
        _clickText.Text = running ? "Arrêter le test" : "Lancer le test";
        _clickStatus.Text = ClickTester.Status;
        _clickStatus.Visibility = ClickTester.Status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (running) return;
        ShowClicks(App.Settings.Stats.Clicks);
    }

    internal void ShowClicks(IReadOnlyList<ClickTest> all)
    {
        var rows = ClickTester.Latest(all, 6);
        ((UIElement)_clickCount.Parent).Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _clickCount.Text = $"{rows.Count}";
        _clicks.Children.Clear();
        foreach (var t in rows) _clicks.Children.Add(ClickRow(t, all));
    }

    private static UIElement ClickRow(ClickTest t, IReadOnlyList<ClickTest> all)
    {
        string note = ClickTester.Compare(t, all);
        return Line($"{t.Ms:0.0} ms", "Accent", t.Game, ClickTester.Facts(t),
            t.UsualMs > 0 ? $"± {t.Margin:0.0} ms sur {t.Clicks} clics · {t.UsualMs:0.0} ms vus par Windows seul" : $"± {t.Margin:0.0} ms sur {t.Clicks} clics", "Text",
            note.Length > 0 ? note : "Changez un réglage et refaites le test avec la même action : AstraHub vous dira l'écart.");
    }

    private async void StartClickTest()
    {
        if (ClickTester.Running) { ClickTester.Cancel(); return; }
        if (_effect.Running) { App.Toast("Un test précis est déjà en cours.", true); return; }
        if (!Dialogs.Confirm("Du clic à l'écran",
            "Avant de lancer, placez-vous dans le jeu à un endroit calme, avec une action qui se voit tout de suite (un tir au coup par coup, un sort instantané).\n\n"
            + "1. Revenez dans le jeu : le test commence tout seul après 10 secondes, puis 12 secondes sans cliquer.\n"
            + "2. Au premier signal sonore, cliquez une fois par seconde, sans bouger la souris.\n"
            + $"3. Le second signal annonce la fin, après {ClickLatency.Wanted} clics réussis ou 75 secondes.\n\n"
            + "Pendant ce temps, Windows copie le centre de l'écran pour voir l'image changer. Rien n'est enregistré, rien n'est modifié.",
            "Lancer le test")) return;
        await ClickTester.RunAsync();
    }

    // ───────────── Jeu par jeu ─────────────
    private string _shownGames = "";

    private void RefreshGames()
    {
        var rows = LatencyAdvice.Games(App.Play.Sessions, 5);
        _gamesCard.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        string key = string.Join("|", rows.Select(r => $"{r.Name}{r.When:O}"));
        if (key == _shownGames) return;
        _shownGames = key;
        _gamesCount.Text = $"{rows.Count}";
        _games.Children.Clear();
        foreach (var r in rows) _games.Children.Add(GameRow(r));
    }

    internal static UIElement GameRow(LatencyAdvice.Row r)
    {
        string color = r.Result.Case switch { LatencyAdvice.Case.Clear => "Good", LatencyAdvice.Case.Hidden => "Text", _ => "Warn" };
        return Line(FullLatency.Text(r.Perf.FullMs), color, r.Name,
            string.Join(" · ", new[] { $"{r.Perf.Fps:0} FPS", r.Perf.Display ?? "", $"{r.When:dd/MM}" }.Where(t => t.Length > 0)), r.Result.Title, color, r.Result.Advice);
    }

    /// <summary>Écart mesuré par Gamepadla (manette Xbox Series, Windows 11, mai 2025) : boutons 12,2 ms en Bluetooth, 6,5 par câble ; joysticks 13,0 et 8,3.</summary>
    internal static UIElement PadRow() => Line("≈ −6 ms", "Warn", "Manette Xbox", "reliée en Bluetooth", "Branchez-la par câble USB pour jouer",
        "Warn", "Boutons : 12,2 ms en Bluetooth, 6,5 par câble. Joysticks : 13 et 8,3. Mesures de Gamepadla sur une manette Xbox Series.");

    internal void ShowPad(bool bluetooth) => _padCard.Visibility = bluetooth ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Une ligne de jeu : millisecondes, nom et conditions, puis ce qu'il faut en retenir.</summary>
    private static UIElement Line(string value, string valueColor, string game, string conditions, string head, string headColor, string advice)
    {
        var ms = new TextBlock { Text = value, FontSize = 17, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
        ms.SetResourceReference(TextBlock.ForegroundProperty, valueColor);
        var name = new TextBlock { Text = game, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var title = new TextBlock { Text = head, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        title.SetResourceReference(TextBlock.ForegroundProperty, headColor);
        var grid = new Grid();
        foreach (var width in new[] { new GridLength(92), new GridLength(1, GridUnitType.Star), new GridLength(2.1, GridUnitType.Star) }) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var who = new StackPanel { Children = { name, Dim(conditions) }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        var what = new StackPanel { Children = { title, Dim(advice, 12) }, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(who, 1);
        Grid.SetColumn(what, 2);
        grid.Children.Add(ms);
        grid.Children.Add(who);
        grid.Children.Add(what);
        var row = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 9, 0, 9), Child = grid };
        row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return row;
    }

    [DllImport("ntdll.dll")] private static extern int NtQueryTimerResolution(out uint coarsest, out uint finest, out uint current);

    private async void RefreshCurrent()
    {
        try
        {
            var (values, amd, status, live, copies, pad) = await Task.Run(() =>
            {
                string timer = NtQueryTimerResolution(out _, out _, out uint cur) == 0 ? $"{cur / 10000.0:0.0#} ms".Replace('.', ',') : "—";
                var modes = Screens.ActiveDevices().Select(Screens.GetMode).Where(m => m != null).ToList();
                var m0 = modes.FirstOrDefault();
                (string, string, string, bool) l = (timer, m0 == null ? "—" : $"{m0.Hz} Hz",
                    m0 == null ? "fréquence inconnue" : m0.Hz >= m0.MaxHz ? "lu en direct · maximum de l'écran" : $"lu en direct · {m0.MaxHz} Hz possibles",
                    m0 == null || m0.Hz >= m0.MaxHz);
                return (App.Latency.Current(), Amd.Available, Amd.Status, l, AmdGameProfile.Released().Select(g => System.IO.Path.GetFileNameWithoutExtension(g.Exe)).ToList(), PadBattery.XboxOverBluetooth());
            });
            _live = live;
            ShowPad(pad);
            _smartStatus = values.TryGetValue("SmartCap", out string? smart) ? smart : "";
            ShowSmart();
            foreach (var (key, o) in _byKey)
            {
                string noun = key switch { "FreeSyncOff" => "FreeSync ", "VsrOff" => "VSR ", "AntiLagOn" => "Anti-Lag ", "AfmfOff" => "AFMF ", "EnhancedSyncOff" => "Enhanced Sync ", "ChillOff" => "Chill ", _ => "" };
                string v = values.TryGetValue(key, out string? found) ? found : "inconnu";
                o.SetCurrent(v.Contains(" : ") ? v : noun + v);
            }
            _amdNote.Text = amd ? "Appliqué au pilote, puis remis comme avant à la désactivation." + (copies.Count > 0 ? $" Profils de jeux suivis : {string.Join(", ", copies)}." : "")
                : $"Indisponible sur ce PC ({status}) : ces réglages seront ignorés.";
            _amdNote.SetResourceReference(TextBlock.ForegroundProperty, amd ? "TextDim" : "Warn");
            RefreshStats();
        }
        catch (Exception e) { Log.Error("État latence", e); }
    }

    private async void Test()
    {
        if (_effect.Running) { _effect.Cancel(); return; }
        if (ClickTester.Running) { App.Toast("Le test « Du clic à l'écran » est déjà en cours.", true); return; }
        _testText.Text = "Arrêter le test";
        _testing = true;
        try { await _effect.RunTest(s => _hero.Status.Text = s); }
        finally { _testing = false; _testText.Text = "Test précis (≈ 2 min)"; RefreshState(); ShowSmart(); }
    }

    /// <summary>
    /// Latency intelligent : pendant la partie, Radeon Chill est réglé en continu sur la latence totale la plus basse
    /// (<see cref="SmartCap"/>). Activé alors que le mode Latency est coupé : le mode s'active avec.
    /// </summary>
    private async void ToggleSmart()
    {
        if (_busy) return;
        // Mode Latency coupé : le bouton l'active avec Latency intelligent.
        bool on = !App.Latency.IsActive || !Opt.SmartCap;
        if (!App.Latency.IsActive) { Opt.SmartCap = true; App.SaveSettings(); ShowSmart(); Toggle(); return; }
        await Task.Run(() => App.Latency.SetSmart(on));
        ShowSmart();
        App.Toast(on ? "Latency intelligent activé. Pendant ses essais, environ 30 secondes, les images par seconde baissent." : "Latency intelligent désactivé : Chill, Anti-Lag et profils AMD des jeux remis comme avant.");
        RefreshCurrent();
    }

    private void ShowSmart()
    {
        bool on = Opt.SmartCap, active = App.Latency.IsActive;
        _smartText.Text = on && active ? "Latency intelligent · activé" : "Latency intelligent";
        _smart.Style = PerfParts.Res<Style>(on && active ? "PrimaryButton" : "GhostButton");
        _smart.ToolTip = "Pendant la partie, AstraHub règle Radeon Chill en continu pour la latence la plus basse dans chaque scène. "
            + "Quand la carte graphique sature (95 % et plus), les images attendent en file : Chill posé juste au bon niveau vide cette file. "
            + "AstraHub essaie quelques valeurs autour du nombre d'images et garde celle qui donne la latence totale la plus basse, en comptant l'attente d'image : "
            + "un réglage qui coûte des images est donc écarté de lui-même. Il recommence quand la scène change, et laisse Anti-Lag quand la carte n'est pas saturée. "
            + "Si un jeu a son propre profil dans AMD Software qui règle Chill, Anti-Lag ou Boost, AstraHub lui donne une copie de ce profil sans ces trois réglages "
            + "(tous les autres restent), prise tout de suite par le pilote ; le profil d'origine revient à l'identique quand Latency intelligent ou le mode Latency est coupé. "
            + "Avec la génération d'images, Chill compte les images rendues, AstraHub en tient compte. "
            + "À savoir : pendant ses essais, environ 30 secondes, les images par seconde baissent.";
        if (!_testing) _hero.Status.Text = on && active && _smartStatus.Length > 0 ? _smartStatus : "";
    }

    private static void ShowReport()
    {
        var lines = App.Latency.LastReport;
        Dialogs.Info("Dernier rapport de Latency", lines.Count == 0 ? "Activez le mode pour voir le détail de ce qui a été modifié." : string.Join("\n", lines));
    }

    private async void Toggle()
    {
        if (_busy) return;
        bool wanted = !App.Latency.IsActive;
        _busy = true;
        _toggle.IsEnabled = false;
        _hero.Title.Text = wanted ? "Activation en cours…" : "Restauration…";
        try
        {
            var report = wanted ? await Task.Run(() => App.Latency.Apply()) : await Task.Run(() => App.Latency.Restore());
            bool problem = report.Any(l => l.Contains('✗'));
            App.Toast(problem ? "Mode latence : certains réglages ont été refusés, voir le rapport."
                : wanted ? "Mode latence minimale activé." : "Mode latence désactivé : réglages d'origine restaurés.", problem);
        }
        catch (Exception ex)
        {
            Log.Error("Mode latence", ex);
            App.Toast("Mode latence : " + ex.Message, true);
        }
        finally
        {
            _busy = false;
            _toggle.IsEnabled = true;
            RefreshState();
            RefreshCurrent();
        }
    }
}
