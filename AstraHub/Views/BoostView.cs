using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Super Boost, dans le style de la page de jeu : bandeau d'état avec la grande tuile, effet mesuré en cartes de
/// couleur, réglages compacts sur deux colonnes, services et applications en étiquettes, mode hardcore à part.
/// Chaque réglage d'origine est enregistré avant d'être modifié, puis restauré à la désactivation.
/// </summary>
public sealed class BoostView : UserControl
{
    private static BoostOptions Opt => App.Settings.Boost;

    private readonly ModeHero _hero = new(false, "Super Boost");
    private readonly Button _toggle, _test;
    private readonly TextBlock _toggleText, _testText;
    private readonly TextBlock _advice = Dim("", 12.5);
    private readonly TextBlock _overlap = Dim("", 12.5);
    private readonly Option _adaptive;
    private readonly Border _servicesCard, _appsCard, _gamesCard;
    private readonly Option _power;
    private readonly TextBlock _gamesCount = new();
    private readonly StackPanel _games = new();
    private readonly TextBlock _heat = Dim("", 12.5);
    private readonly UniformGrid _stats = new() { Rows = 1, Columns = 4, Margin = new Thickness(0, 14, -12, 14) };
    private readonly List<Option> _options = new();
    private readonly HashSet<Option> _eligible = new();
    private readonly TextBlock _optCount = new(), _svcCount = new(), _appCount = new();
    private readonly WrapPanel _services = new(), _apps = new();
    private readonly CheckBox _hardcore;
    private readonly TextBlock _hardcoreState = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
    private readonly Button _restart;
    private readonly PerfEffect _effect;
    private bool _busy;

    public BoostView()
    {
        _effect = new PerfEffect("boost", "Super Boost", p => p.Boost, () => App.Boost.IsActive,
            on => Task.Run(() => { if (on) App.Boost.Apply(); else App.Boost.Restore(); }));

        // ── Bandeau ──
        _toggle = PerfParts.Button("\uE945", "Activer", "PrimaryButton", Toggle, out _toggleText);
        _test = PerfParts.Button("\uE9D9", "Test précis (≈ 2 min)", "GhostButton", Test, out _testText);
        _test.ToolTip = "Pendant une partie : 40 s sans le Super Boost, puis 40 s avec, au même endroit. Le Super Boost est ensuite remis comme avant.";
        var report = PerfParts.Button("\uE9F9", "Dernier rapport", "GhostButton", ShowReport, out _);
        report.ToolTip = "Détail de ce qui a été appliqué à la dernière activation.";
        _hero.Buttons.Children.Add(_toggle);
        _hero.Buttons.Children.Add(_test);
        _hero.Buttons.Children.Add(report);

        // ── Réglages ──
        Add("\uE950", "Alimentation du jeu", "en jeu", "Windows ne peut pas passer le jeu en économie d’énergie, même pendant un Alt+Tab. Une protection, pas un gain de FPS. Sa priorité n’est pas changée. La gestion automatique revient à la fin de la partie.",
            () => Opt.GameFocus, v => Opt.GameFocus = v, adaptive: true);
        Add("\uE890", "Applications de fond en retrait", "en jeu", "Le jeu passe devant les autres applications quand le processeur est débordé (mise à jour, compilation, encodage…). Sans surcharge, aucun effet, ni en bien ni en mal. Les applications audio, de streaming et les anti-triches reconnus ne sont pas touchés.",
            () => Opt.BackgroundEco, v => Opt.BackgroundEco = v, adaptive: true);
        Add("\uE74D", "Mémoire en attente vidée", "en jeu", "Vide le cache uniquement sous 1 Go libre, avec au moins 1 Go en attente et moins de 2 Go au total entre les deux. Les relectures de fichiers peuvent provoquer des saccades. Désactivé par défaut. Administrateur requis.",
            () => Opt.StandbyPurge, v => Opt.StandbyPurge = v);
        Add("\uE7E8", "Plan « AstraHub Super Boost »", null, "Demande un état minimal du processeur de 100 %, le boost agressif et la désactivation du stationnement des cœurs et des économies PCIe et USB. La consommation peut augmenter. Le plan d’origine revient à la désactivation.",
            () => Opt.PowerPlan, v => Opt.PowerPlan = v, adaptive: true);
        Add("\uE7FC", "Mode Jeu de Windows", null, "Priorise le jeu et suspend les mises à jour de pilotes et notifications de redémarrage.",
            () => Opt.GameMode, v => Opt.GameMode = v);
        Add("\uE714", "Enregistrement en arrière-plan coupé", null, "Désactive la capture Game DVR de la Xbox Game Bar pendant le boost.",
            () => Opt.DisableGameDvr, v => Opt.DisableGameDvr = v);
        Add("\uE7F4", "GPU hautes performances", null, "Demande à Windows d'utiliser la carte graphique dédiée pour les jeux de la bibliothèque. Utile surtout sur les PC à deux cartes graphiques (portables).",
            () => Opt.GpuPreference, v => Opt.GpuPreference = v);
        Add("\uE9F5", "Libérer la RAM", "au départ", "Réduit la mémoire des processus non essentiels à l'activation. Aucune image en plus quand la mémoire ne manque pas, et les applications réduites relisent ensuite leurs données : coupé par défaut, utile seulement sur un PC à court de mémoire.",
            () => Opt.FreeRam, v => Opt.FreeRam = v);
        Add("\uE713", "Arrêter les services choisis", "au départ", "Arrêt temporaire des services de la liste « Services en pause » (administrateur requis). Seuls les services en cours sont arrêtés, puis redémarrés ; leur type de démarrage n'est jamais modifié.",
            () => Opt.StopServices, v => Opt.StopServices = v);
        Add("\uE711", "Fermer les applications choisies", "au départ", "Ferme les applications de la liste « Applications fermées ». N'y mettez pas d'application contenant un travail non enregistré.",
            () => Opt.CloseApps, v => Opt.CloseApps = v);
        Add("\uE72C", "Relancer les applications à la fin", null, "Redémarre les applications fermées quand le boost est désactivé.",
            () => Opt.RelaunchApps, v => Opt.RelaunchApps = v);
        Add("\uE718", "Rester actif si AstraHub se ferme", null, "Le boost reste en place, même après un redémarrage de Windows, jusqu'à ce que vous le désactiviez ici. Désactivé : tout est restauré quand vous quittez AstraHub.",
            () => Opt.KeepAfterExit, v => Opt.KeepAfterExit = v, adaptive: true);
        var options = Card(Header("Réglages appliqués", _optCount), Options(_options.Select(o => (UIElement)o.Root).ToList(), 2), new Thickness(0, 0, 12, 0));
        options.ToolTip = null;

        // ── Listes ──
        _servicesCard = Card(Header("Services en pause", _svcCount), _services.Tweak(w => w.Margin = new Thickness(0, 6, 0, 0)), new Thickness(0, 0, 0, 12));
        _servicesCard.ToolTip = "Arrêtés pendant le boost s'ils tournent, puis redémarrés. Leur type de démarrage n'est jamais modifié.";
        _appsCard = Card(Header("Applications fermées", _appCount), _apps.Tweak(w => w.Margin = new Thickness(0, 6, 0, 0)), new Thickness(0, 0, 0, 12));
        _appsCard.ToolTip = "Nom du processus. Fermées pendant le boost, relancées ensuite si l'option est active.";

        // ── Hardcore ──
        _hardcore = new CheckBox { Style = Res<Style>("Switch") };
        System.Windows.Automation.AutomationProperties.SetName(_hardcore, "Mode hardcore : couper l'intégrité de la mémoire");
        _hardcore.Click += (_, _) => HardcoreClick();
        _restart = new Button { Style = Res<Style>("GhostButton"), Content = "Redémarrer", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right };
        _restart.Click += (_, _) => Restart();
        var hcAction = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        hcAction.Children.Add(_hardcore.Tweak(c => c.HorizontalAlignment = HorizontalAlignment.Right));
        hcAction.Children.Add(_restart);
        var hcText = new StackPanel();
        hcText.Children.Add(Dim("Réduit la protection de Windows. Gain de FPS incertain. Redémarrage nécessaire."));
        hcText.Children.Add(_hardcoreState);
        _hardcoreState.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        var hardcore = Hardcore("\uEA18", "Hardcore · Intégrité de la mémoire", hcText, hcAction,
            "Windows protège moins le noyau contre les logiciels malveillants et les pilotes vulnérables. Un redémarrage est nécessaire pour activer ou annuler cette modification.");

        // Puissance de la carte : même carte hardcore, interrupteur de l'option avec sa confirmation.
        _power = new Option("\uE945", "Puissance maximale de la carte", null, "", () => Opt.GpuPower, v => Opt.GpuPower = v, ConfirmGpuPower);
        _power.Changed += RefreshState;
        var dock = (DockPanel)_power.Root.Child;
        var powerSwitch = (CheckBox)dock.Children[1];
        dock.Children.Remove(powerSwitch);
        powerSwitch.LayoutTransform = null;
        powerSwitch.Margin = new Thickness(0);
        var gpuPower = Hardcore("\uE945", "Hardcore · Puissance maximale de la carte",
            Dim("Augmente la limite de puissance. La consommation et la température peuvent monter sans gain de FPS."), powerSwitch,
            "Utilise la limite maximale autorisée par AMD, puis rétablit la valeur précédente. En mode adaptatif, elle est essayée quand la carte est au maximum, gardée seulement si le gain est prouvé, et rendue si le point chaud atteint 100 °C.");
        gpuPower.Margin = new Thickness(0, 12, 0, 0);

        var right = new StackPanel();
        right.Children.Add(_servicesCard);
        right.Children.Add(_appsCard);
        right.Children.Add(hardcore);
        right.Children.Add(gpuPower);
        var lower = new Grid();
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        options.VerticalAlignment = VerticalAlignment.Top;
        lower.Children.Add(options);
        Grid.SetColumn(right, 1);
        lower.Children.Add(right);

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16) };
        page.Children.Add(_hero);
        _adaptive = new Option("\uE9D9", "Super Boost adaptatif", "par jeu",
            "Les deux protections « en jeu » sont posées dès le début de la partie. Le plan et la puissance de la carte sont coupés et remis par blocs de quelques secondes, puis gardés seulement si le gain se répète. Désactivez ce mode pour retrouver les réglages manuels.",
            () => Opt.Adaptive, value => Opt.Adaptive = value);
        _adaptive.Changed += RefreshCounts;
        page.Children.Add(Card(Label("Mode de fonctionnement"), _adaptive.Root, new Thickness(0, 14, 0, 0)));
        _gamesCard = Card(Header("Ce qui a été prouvé dans vos jeux", _gamesCount), _games, new Thickness(0, 14, 0, 0));
        page.Children.Add(_gamesCard);
        page.Children.Add(_stats);
        var advice = new StackPanel();
        advice.Children.Add(_advice);
        _heat.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        advice.Children.Add(_heat.Tweak(t => t.Margin = new Thickness(0, 6, 0, 0)));
        advice.Children.Add(_overlap.Tweak(t => t.Margin = new Thickness(0, 6, 0, 0)));
        page.Children.Add(Card(Label("Prochaine partie"), advice.Tweak(t => t.Margin = new Thickness(0, 6, 0, 0)), new Thickness(0, 0, 0, 14)));
        page.Children.Add(lower);
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        this.Bind<Action>(h => App.Boost.Changed += h, h => App.Boost.Changed -= h, () => Dispatcher.BeginInvoke(RefreshState));
        this.Bind<Action>(h => App.Latency.Changed += h, h => App.Latency.Changed -= h, () => Dispatcher.BeginInvoke(RefreshState));
        this.Bind<Action>(h => App.GameBoost.Changed += h, h => App.GameBoost.Changed -= h, () => Dispatcher.BeginInvoke(RefreshState));
        this.Bind<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(() => { if (IsVisible) RefreshStats(); }));
        IsVisibleChanged += (_, _) => { if (IsVisible) { RefreshState(); RefreshLists(); RefreshHardcore(); RefreshStats(); } };
    }

    private static bool ConfirmGpuPower()
    {
        var cards = Amd.ReadPowerLimits();
        string now = cards.Count == 0 ? "Aucune carte AMD Radeon dédiée réglable n'est détectée : l'option n'agira pas sur ce PC.\n\n"
            : string.Join("\n", cards.Select(c => $"• {c.Target} : {(c.Value >= c.Max ? $"déjà au maximum (+{c.Max} %)" : $"actuellement {(c.Value > 0 ? "+" : "")}{c.Value} %, maximum autorisé +{c.Max} %")}")) + "\n\n";
        return Dialogs.Confirm("Mode hardcore · puissance de la carte",
            now
            + "• Le gain de FPS dépend de la scène et de la limite réellement atteinte.\n"
            + "• Contrepartie : plus de chaleur, de bruit et de consommation pendant le boost. Réglage prévu par AMD, dans sa plage autorisée (le même que le curseur « Limite de puissance » d'Adrenalin).\n"
            + "• Remis comme avant à la désactivation du Super Boost, et au démarrage suivant si AstraHub s'est arrêté brutalement.\n"
            + "• Un réglage manuel déjà fait dans Adrenalin (fréquence, tension) n'est pas touché.",
            "Activer le mode hardcore", danger: true);
    }

    private void Add(string glyph, string title, string? when, string description, Func<bool> get, Action<bool> set, bool adaptive = false)
    {
        var o = new Option(glyph, title, when, description, get, set);
        o.Changed += RefreshCounts;
        _options.Add(o);
        if (adaptive) _eligible.Add(o);
    }

    private void RefreshCounts()
    {
        _optCount.Text = $"{_options.Count(o => o.On)} / {_options.Count}";
        _svcCount.Text = Opt.StopServices ? $"{Opt.Services.Count(s => s.Enabled)}" : "désactivé";
        _appCount.Text = Opt.CloseApps ? $"{Opt.Apps.Count(s => s.Enabled)}" : "désactivé";
        RefreshState();
    }

    internal static string Overlap(bool latencyFocus, bool focus, bool eco)
    {
        if (!latencyFocus || !(focus || eco)) return "";
        string shared = focus && eco ? "l’alimentation du jeu et la mise en retrait des applications de fond"
            : focus ? "l’alimentation du jeu" : "la mise en retrait des applications de fond";
        return $"Latency gère déjà {shared}. Le test mesure uniquement ce que Super Boost ajoute.";
    }

    private void RefreshState()
    {
        bool adaptive = App.Boost.NeedsRestore ? App.Boost.Adaptive : Opt.Adaptive;
        _adaptive.Root.IsEnabled = !App.Boost.NeedsRestore && !_effect.Running && !_busy;
        _test.Visibility = adaptive ? Visibility.Collapsed : Visibility.Visible;
        _servicesCard.IsEnabled = _appsCard.IsEnabled = !adaptive;
        RefreshGames(adaptive);
        foreach (var option in _options)
            option.Root.IsEnabled = !adaptive || (!App.Boost.NeedsRestore && _eligible.Contains(option));
        _optCount.Text = adaptive ? $"{_eligible.Count(o => o.On)} / {_eligible.Count}" : $"{_options.Count(o => o.On)} / {_options.Count}";
        _overlap.Text = adaptive ? "Aucun service arrêté, aucune application fermée. La puissance de la carte graphique est essayée seulement si vous activez l’option."
            : Overlap(App.Latency.IsActive && App.Settings.Latency.GameFocus, Opt.GameFocus, Opt.BackgroundEco);
        _overlap.Visibility = _overlap.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        bool on = App.Boost.IsActive;
        _hero.Show(on);
        if (_busy) return;
        _toggle.IsEnabled = App.Boost.Status != BoostStatus.Restoring;
        _toggleText.Text = App.Boost.Status == BoostStatus.Incomplete ? "Réessayer" : App.Boost.NeedsRestore ? "Désactiver" : "Activer";
        _hero.Title.Text = App.Boost.Label;
        if (adaptive && (on || !App.Boost.NeedsRestore))
        {
            _hero.SetMeta((on ? App.GameBoost.AdaptiveStatus is { Length: > 0 } status ? status : "Adaptatif · en attente d’un jeu"
                : "Adaptatif · chaque réglage est mesuré dans vos jeux", false));
            return;
        }
        if (!on && App.Boost.NeedsRestore)
        {
            _hero.SetMeta((App.Boost.Status == BoostStatus.Restoring ? "Vérification des réglages…" :
                App.Boost.LastReport.FirstOrDefault(x => x.StartsWith("✗")) ?? "Réessayez la restauration.", false));
            return;
        }
        int n = _options.Count(o => o.On), s = Opt.StopServices ? Opt.Services.Count(x => x.Enabled) : 0, a = Opt.CloseApps ? Opt.Apps.Count(x => x.Enabled) : 0;
        if (on)
            _hero.SetMeta(($"{n}", true), (n > 1 ? " réglages · " : " réglage · ", false), ($"{s}", true), (s > 1 ? " services et " : " service et ", false), ($"{a}", true),
                (a > 1 ? " applications sur la liste · " : " application sur la liste · ", false), (Opt.KeepAfterExit ? "tout revient comme avant à la désactivation" : "tout revient comme avant à l'arrêt", false));
        else
            _hero.SetMeta(("Rien n'est modifié sur le PC. Activez-le avant de jouer, ou laissez les profils de jeu le faire.", false));
    }

    private static void Tell(TextBlock target, string? text)
    {
        target.Text = text ?? "";
        target.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    // ───────────── Ce que le mode adaptatif a prouvé ─────────────
    private string _shownGames = "";

    private void RefreshGames(bool adaptive)
    {
        var games = GameBooster.Memory.Games();
        _gamesCard.Visibility = adaptive && games.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_gamesCard.Visibility != Visibility.Visible) return;
        string key = string.Join("|", games.Take(6).Select(g => $"{g.Key}{g.Entry.At:O}"));
        if (key == _shownGames) return;
        _shownGames = key;
        _gamesCount.Text = $"{games.Count}";
        _games.Children.Clear();
        foreach (var (_, entry) in games.Take(6)) _games.Children.Add(GameRow(entry));
    }

    internal static UIElement GameRow(BoostMemory.Entry entry)
    {
        var lines = entry.Lines.Select(BoostMemory.Evidence).OfType<AdaptiveTrial.Evidence>().ToList();
        var kept = lines.Where(e => e.Answer == AdaptiveTrial.Answer.Kept).ToList();
        var open = lines.Count(e => e.Answer == AdaptiveTrial.Answer.Open);
        var name = new TextBlock { Text = entry.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var limit = Dim(string.Join(" · ", new[] { entry.Limit, $"{entry.At:dd/MM}" }.Where(t => t.Length > 0)));
        var tags = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        foreach (var e in kept) tags.Children.Add(Pill($"{AdaptiveTrial.Name(e.Action)}  {AdaptiveTrial.Percent(e)}", "Good"));
        if (open > 0) tags.Children.Add(Pill($"{open} à finir de mesurer", "TextDim"));
        if (kept.Count == 0 && open == 0) tags.Children.Add(Pill("aucun gain de plus", "TextDim"));
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        grid.Children.Add(new StackPanel { Children = { name, limit }, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(tags, 1);
        grid.Children.Add(tags);
        var tip = string.Join("\n", lines.Select(e => $"{AdaptiveTrial.Name(e.Action)} : {(e.Answer switch { AdaptiveTrial.Answer.Kept => "gardé", AdaptiveTrial.Answer.Dropped => "écarté, gain non prouvé", _ => "pas encore tranché" })} ({AdaptiveTrial.Percent(e)}, {e.Fps.Count} comparaisons)"));
        var row = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 8), Child = grid, Background = System.Windows.Media.Brushes.Transparent, ToolTip = tip.Length > 0 ? tip : null };
        row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return row;
    }

    private static Border Pill(string text, string color)
    {
        var label = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold };
        label.SetResourceReference(TextBlock.ForegroundProperty, color);
        var tag = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(9, 2, 9, 3), Margin = new Thickness(6, 2, 0, 2), Child = label };
        tag.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return tag;
    }

    /// <summary>Point chaud à la limite pendant la partie : aucun réglage logiciel ne rattrape un refroidissement insuffisant, il faut le dire.</summary>
    internal static string Heat(PlaySession? session)
    {
        if (session?.Perf is not { } p || !p.Signals.Hotspot.Sustained(p.Minutes) || p.Signals.PeakHotspot is not double peak) return "";
        var hot = p.Signals.Hotspot;
        string text = $"{session.Name} · point chaud de la carte à 105 °C ou plus pendant {100d * hot.Alerts / hot.Samples:0} % de la partie, {peak:0} °C au plus haut. Arrivée à sa limite, une carte baisse sa fréquence pour se protéger.";
        if (p.Power.EndOffset is int extra and > 0) text += $" Sa limite de puissance est à +{extra} % : la remettre à 0 la refroidit.";
        return text + (p.GpuTempMax is double core && peak - core >= 35
            ? $" La puce reste pourtant à {core:0} °C : un tel écart vient souvent du contact avec le radiateur, à faire vérifier."
            : " Vérifiez aussi la poussière et l’aération du boîtier.");
    }

    // ───────────── Effet mesuré ─────────────
    internal static string Advice(PlaySession? session)
    {
        if (session?.Perf is not { } p)
            return "Pour mesurer l’effet du boost, lancez le test précis et rejouez la même scène avec et sans le mode.";
        string title = $"{session.Name} · ";
        if (p.Load.Covers(p.Minutes) && p.Load.GpuPressure)
            return title + $"GPU à 97 % ou plus pendant {100d * p.Load.GpuBusy / p.Load.Samples:0} % des relevés. Libérer du CPU risque de peu changer les FPS. Essayez une résolution de rendu plus basse dans la même scène et comparez le 1 % low.";
        if (p.Load.Covers(p.Minutes) && p.Load.CpuPressure)
            return title + "CPU très sollicité avec de la marge côté GPU. Testez le retrait des applications de fond et comparez les FPS et le 1 % low.";
        return title + "Aucune limite CPU ou GPU clairement identifiée. Comparez la même scène avec et sans boost avant de modifier vos réglages.";
    }

    private void RefreshStats()
    {
        var sum = _effect.Compute();
        _advice.Text = sum.Latest?.Perf?.AdaptiveNote is { } note ? $"Dernière partie · {note}" : Advice(sum.Latest);
        Tell(_heat, Heat(sum.Latest));
        _stats.Children.Clear();
        string none = sum.With + sum.Without == 0 ? "aucune partie mesurée pour l'instant"
            : sum.With == 0 ? "jouez une partie avec le Super Boost" : sum.Without == 0 ? "jouez une partie sans le Super Boost" : "jouez un même jeu avec et sans";
        string Detail(Func<PerfReport, double> f, string unit) => sum.Pairs.Count == 1
            ? $"{f(sum.Pairs[0].On):0}{unit} avec, {f(sum.Pairs[0].Off):0} sans" : $"moyenne de {sum.Pairs.Count} comparaisons";
        (PerfGrade.Level, string) Gain(double g) => g >= 3 ? (PerfGrade.Level.Good, "Gain net") : g > -3 ? (PerfGrade.Level.Mid, "Peu d'écart") : (PerfGrade.Level.Bad, "Perte");
        // Jeux joués avec et sans, mais avec d'autres réglages graphiques ou une autre génération d'images : pas comparés.
        string? skip = sum.Skipped.Count > 0 ? "comparaison écartée : " + sum.Skipped[0].Why : null;
        string explain = _effect.Explain(sum);
        string More(string help) => string.Join("\n\n", new[] { help, PerfEffect.Trust(sum), explain }.Where(t => t.Length > 0));

        _stats.Children.Add(sum.FpsGain is double fps
            ? GameView.Stat("Images / s", PerfEffect.Signed(fps, "%"), Detail(p => p.Fps, " FPS"), Gain(fps), More("Moyenne des parties avec Super Boost, comparée aux parties sans, sur le même jeu et avec les mêmes réglages graphiques."))
            : GameView.Stat("Images / s", "—", skip ?? none, null, skip != null ? explain : "Il faut une partie avec et une sans le Super Boost sur le même jeu, avec les mêmes réglages graphiques (3 min et plus), ou un test précis."));
        _stats.Children.Add(sum.LowGain is double low
            ? GameView.Stat("1 % low", PerfEffect.Signed(low, "%"), Detail(p => p.Low1, ""), Gain(low), "Les images les plus lentes : plus c'est haut, moins il y a d'à-coups.")
            : GameView.Stat("1 % low", "—", skip ?? none, null, skip != null ? explain : null));
        _stats.Children.Add(sum.LatencyDelta is double d
            ? GameView.Stat("Latence", PerfEffect.Signed(d, "ms", 1), "latence d’affichage estimée", d <= -0.5 ? (PerfGrade.Level.Good, "Plus réactif") : d < 0.5 ? (PerfGrade.Level.Mid, "Pareil") : (PerfGrade.Level.Bad, "Moins réactif"), "Différence de latence d'affichage, avec moins sans le Super Boost.")
            : GameView.Stat("Latence", "—", sum.Pairs.Count > 0 ? "non mesurable dans ce mode d'affichage" : skip ?? none, null, skip != null ? explain : null));
        _stats.Children.Add(GameView.Stat("Parties mesurées", $"{sum.With + sum.Without}", $"{sum.With} avec · {sum.Without} sans le boost" + (sum.Test != null ? " · 1 test" : "")
            + (sum.Skipped.Count > 0 ? $" · {sum.Skipped.Count} jeu{(sum.Skipped.Count > 1 ? "x" : "")} écarté{(sum.Skipped.Count > 1 ? "s" : "")}" : ""), null,
            More("Parties de 3 minutes et plus, mesurées par AstraHub. Il en faut avec et sans le Super Boost, sur le même jeu et avec les mêmes réglages graphiques, pour comparer."
                + (sum.Test?.Verdict is { Length: > 0 } verdict ? $"\n\nDernier test précis ({sum.Test.Game}, {sum.Test.Date:dd/MM}) : {verdict}" : ""))));
    }

    private async void Test()
    {
        if (_effect.Running) { _effect.Cancel(); return; }
        _testText.Text = "Arrêter le test";
        try { await _effect.RunTest(s => _hero.Status.Text = s); }
        finally { _testText.Text = "Test précis (≈ 2 min)"; RefreshStats(); RefreshState(); }
    }

    private void ShowReport()
    {
        var lines = App.Boost.LastReport.ToList();
        if (App.Boost.IsActive) lines.Add("Partie en cours : " + (App.GameBoost.Status.Length > 0 ? App.GameBoost.Status : "aucun jeu détecté pour l'instant"));
        Dialogs.Info("Dernier rapport du Super Boost", lines.Count == 0 ? "Activez le Super Boost pour voir le détail de ce qui a été appliqué." : string.Join("\n", lines));
    }

    private async void Toggle()
    {
        if (_busy) return;
        bool wanted = !App.Boost.NeedsRestore;
        _busy = true;
        _toggle.IsEnabled = false;
        _hero.Title.Text = wanted ? "Activation en cours…" : "Restauration…";
        try
        {
            if (wanted) await Task.Run(() => App.Boost.Apply());
            else await Task.Run(() => App.Boost.Restore());
            App.Toast(App.Boost.ResultText, App.Boost.IsActive != wanted || App.Boost.Status == BoostStatus.Incomplete);
        }
        catch (Exception ex)
        {
            Log.Error("Super Boost", ex);
            App.Toast("Super Boost : " + ex.Message, true);
        }
        finally
        {
            _busy = false;
            _toggle.IsEnabled = true;
            RefreshState();
            RefreshLists();
        }
    }

    // ───────────── Mode hardcore ─────────────
    /// <summary>Annulé dans cette session : le redémarrage rétablira la protection.</summary>
    private bool _changedByUs;

    private void RefreshHardcore()
    {
        bool requested = HardcoreMode.Requested;
        bool? running = HardcoreMode.RunningNow;
        _hardcore.IsChecked = requested;
        _hardcoreState.Text = HardcoreMode.Describe(_changedByUs);
        _hardcoreState.Visibility = requested || _changedByUs ? Visibility.Visible : Visibility.Collapsed;
        // Redémarrage utile quand l'état réel ne correspond pas encore à ce qui est demandé.
        bool pending = running != null && (requested ? running == true : running == false && _changedByUs);
        _restart.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HardcoreClick()
    {
        bool want = _hardcore.IsChecked == true;
        try
        {
            if (want)
            {
                bool ok = Dialogs.Confirm("Mode hardcore",
                    "Couper l'intégrité de la mémoire (isolation du noyau) de Windows :\n\n"
                    + "• Aucun gain de FPS garanti.\n"
                    + "• Contrepartie : Windows ne bloque plus certains logiciels malveillants qui visent le noyau ni les pilotes "
                    + "vulnérables connus. La Sécurité Windows signalera que la protection est désactivée.\n"
                    + "• Certains anti-triches peuvent exiger cette protection : si un jeu refuse de se lancer, désactivez ce mode.\n"
                    + "• Un redémarrage est nécessaire maintenant, et de nouveau pour revenir en arrière.\n\n"
                    + "La valeur d'origine est sauvegardée et remise à l'identique quand vous désactivez ce mode.",
                    "Couper la protection", danger: true);
                if (!ok) { _hardcore.IsChecked = false; return; }
                App.Toast(HardcoreMode.Enable() + " Redémarrez Windows pour l'appliquer.");
            }
            else
            {
                App.Toast(HardcoreMode.Disable() + " Redémarrez Windows pour l'appliquer.");
                _changedByUs = true;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Mode hardcore", ex);
            App.Toast("Mode hardcore impossible : " + ex.Message, true);
        }
        RefreshHardcore();
    }

    private static void Restart()
    {
        if (!Dialogs.Confirm("Redémarrer Windows", "Windows va redémarrer dans 10 secondes. Enregistrez votre travail en cours.", "Redémarrer")) return;
        try { HardcoreMode.RestartWindows(); }
        catch (Exception ex) { App.Toast("Redémarrage impossible : " + ex.Message, true); }
    }

    // ───────────── Services et applications ─────────────
    private async void RefreshLists()
    {
        _services.Children.Clear();
        foreach (var s in Opt.Services) _services.Children.Add(Chip(s, RefreshCounts, () => { Opt.Services.Remove(s); App.SaveSettings(); RefreshLists(); }));
        _services.Children.Add(AddChip("Ajouter un service", AddService));
        _apps.Children.Clear();
        foreach (var a in Opt.Apps) _apps.Children.Add(Chip(a, RefreshCounts, () => { Opt.Apps.Remove(a); App.SaveSettings(); RefreshLists(); }));
        _apps.Children.Add(AddChip("Ajouter une application", AddApp));
        RefreshCounts();
        // État lu hors du fil d'interface, un seul parcours des processus pour toute la liste. Les infobulles se mettent à jour seules.
        var services = Opt.Services.ToList();
        var apps = Opt.Apps.ToList();
        try
        {
            var (serviceInfo, appInfo) = await Task.Run(() =>
            {
                var s = services.Select(x =>
                {
                    uint? state = ServiceControl.State(x.Name);
                    return state == null ? "Service absent sur ce PC"
                        : $"{ServiceControl.DisplayName(x.Name)} — {(state == Native.SERVICE_RUNNING ? "en cours" : "arrêté")}";
                }).ToList();
                var running = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in System.Diagnostics.Process.GetProcesses())
                    using (p) { try { running[p.ProcessName] = running.GetValueOrDefault(p.ProcessName) + 1; } catch { } }
                var a = apps.Select(x => running.GetValueOrDefault(Path.GetFileNameWithoutExtension(x.Name)) is int n && n > 0
                    ? $"En cours ({n} processus)" : "Pas en cours d'exécution").ToList();
                return (s, a);
            });
            for (int i = 0; i < services.Count; i++) services[i].Info = serviceInfo[i];
            for (int i = 0; i < apps.Count; i++) apps[i].Info = appInfo[i];
        }
        catch (Exception e) { Log.Error("Super Boost / état des listes", e); }
    }

    private void AddService()
    {
        string? name = Dialogs.EditText("Ajouter un service",
            "Nom court du service (colonne « Nom » de services.msc, par exemple : Spooler). N'ajoutez que des services dont vous connaissez le rôle.", "");
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (ServiceControl.State(name) == null) { App.Toast($"Le service « {name} » n'existe pas sur ce PC.", true); return; }
        if (Opt.Services.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
        Opt.Services.Add(new NamedToggle { Name = name, Enabled = true });
        App.SaveSettings();
        RefreshLists();
    }

    private void AddApp()
    {
        string? name = Dialogs.EditText("Ajouter une application", "Nom du processus tel qu'affiché dans le Gestionnaire des tâches (exemple : Discord).", "");
        name = Path.GetFileNameWithoutExtension(name?.Trim() ?? "");
        if (name.Length == 0) return;
        if (RamCleaner.Critical.Contains(name) || name.Equals("explorer", StringComparison.OrdinalIgnoreCase))
        {
            App.Toast("Ce processus système ne peut pas être ajouté.", true);
            return;
        }
        if (Opt.Apps.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
        Opt.Apps.Add(new NamedToggle { Name = name, Enabled = true });
        App.SaveSettings();
        RefreshLists();
    }
}
