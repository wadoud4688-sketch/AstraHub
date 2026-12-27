using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>Ce qu'il faut pour dessiner le Labo d'un jeu (lu hors du fil d'interface).</summary>
public sealed record LaboData(Game Game, LaboGame State, IReadOnlyList<PlaySession> Sessions, IReadOnlyList<Knob> Knobs, string? SettingsNow, int ScreenHz)
{
    /// <summary>Lit l'état du Labo, les réglages du jeu et l'écran. <paramref name="sessions"/> : parties de ce jeu.</summary>
    public static LaboData Read(Game g, IReadOnlyList<PlaySession> sessions)
    {
        var knobs = Labo.Knobs(g);
        string? now = null;
        try { now = Labo.ReadPrint(g)?.Settings; } catch (Exception e) { Log.Error("Labo / empreinte des réglages", e); }
        int hz = 0;
        try { hz = PcEnv.RefreshHz(); } catch { }
        return new LaboData(g, Labo.StateOf(g), sessions, knobs, now, hz);
    }
}

/// <summary>
/// Le Labo et l'Enquêteur de saccades dans la fiche d'un jeu : objectif, essai en cours ou prochain essai, résultats,
/// ce que le Labo surveille pour que les comparaisons restent honnêtes, et les saccades de la dernière partie avec leur
/// cause. Construit à partir de données passées en paramètre (vérifiable hors écran).
/// </summary>
public static partial class LaboPanel
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly int[] Targets = { 60, 90, 120, 144, 165, 240 };

    /// <summary>Le Labo est toujours posé sur l'image d'un jeu : en mode Clair aussi, il prend la palette de nuit.</summary>
    private static Brush Res(string key)
    {
        if (!Services.ThemeService.IsLight) return (Brush)Application.Current.FindResource(key);
        if (_night?.Theme != Services.ThemeService.Current) _night = (Services.ThemeService.Current, Services.ThemeService.Night());
        return (Brush)(_night.Value.Palette[key] ?? Application.Current.FindResource(key));
    }
    private static (string Theme, ResourceDictionary Palette)? _night;

    private static TextBlock Text(string text, double size = 12, string brush = "Text", FontWeight? weight = null) => new()
    {
        Text = text, FontSize = size, Foreground = Res(brush), TextWrapping = TextWrapping.Wrap, FontWeight = weight ?? FontWeights.Normal,
    };

    private static TextBlock Caps(string text, string brush = "TextDim") => new()
    {
        Text = text.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Res(brush),
    };

    private static Ellipse Dot(string brush, double size = 7) => new()
    {
        Width = size, Height = size, Fill = Res(brush), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 8, 0),
    };

    private static T With<T>(this T e, Thickness margin) where T : FrameworkElement { e.Margin = margin; return e; }

    private static Border Box(UIElement child, string wash, string line) => new()
    {
        CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 10), BorderThickness = new Thickness(1),
        Background = Res(wash), BorderBrush = Res(line), Child = child,
    };

    private static Border CardFrame(UIElement child)
    {
        var b = new Border { Padding = new Thickness(18, 16, 18, 18), Child = child };
        b.SetResourceReference(FrameworkElement.StyleProperty, "CardBorder");
        return b;
    }

    /// <summary>Parties mesurées utilisables (au moins 3 min), de la plus ancienne à la plus récente.</summary>
    private static List<PerfReport> Measured(IReadOnlyList<PlaySession> sessions) =>
        sessions.Where(s => s.Perf is { Fps: > 0, Minutes: >= 3 }).OrderBy(s => s.Start).Select(s => s.Perf!).ToList();

    private static string Day(DateTime d) => d.ToString("d MMM", Fr);

    /// <summary>Nom lisible d'un programme : « l'antivirus Microsoft Defender », « Discord ».</summary>
    private static string Program(string exe)
    {
        string f = StutterProbe.Friendly(exe);
        return f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? f[..^4] : f;
    }

    // ───────────── Carte du Labo ─────────────
    public static Border Card(LaboData d, Action<int>? previewTarget = null)
    {
        var root = new StackPanel();

        // En-tête : icône, titre, objectif.
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var targets = new WrapPanel { Margin = new Thickness(0, 16, 0, 8) };
        targets.Children.Add(Caps("Objectif FPS").With(new Thickness(0, 0, 14, 6)).Also(t => t.VerticalAlignment = VerticalAlignment.Center));
        var values = Targets.Where(v => d.ScreenHz <= 0 || v <= d.ScreenHz).ToList();
        if (d.ScreenHz > 0 && !values.Contains(d.ScreenHz)) values.Add(d.ScreenHz);
        if (d.State.Target > 0 && !values.Contains(d.State.Target)) values.Add(d.State.Target);
        foreach (int v in values.OrderBy(v => v))
        {
            var chip = new ToggleButton { Content = $"{v}", IsChecked = d.State.Target == v, Padding = new Thickness(10, 5, 10, 5),
                ToolTip = v == d.ScreenHz ? $"{v} images par seconde : la fréquence de votre écran" : $"{v} images par seconde, stables" };
            chip.SetResourceReference(FrameworkElement.StyleProperty, "Chip");
            int value = v;
            chip.Click += (_, _) => { chip.IsChecked = true; if (previewTarget != null) previewTarget(value); else Labo.SetTarget(d.Game, value); };
            targets.Children.Add(chip);
        }
        var icon = LabIcon.Create(36).With(new Thickness(0, 0, 12, 0));
        icon.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(Text("Le Labo", 19, "Text", FontWeights.Bold));
        title.Children.Add(Text(d.Game.Name, 12, "TextDim"));
        var tabs = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(tabs, Dock.Right);
        head.Children.Add(tabs);
        head.Children.Add(title);
        root.Children.Add(head);

        // Alerte : performances changées après une mise à jour.
        if (d.State.Alert is { } alert && (DateTime.Now - alert.When).TotalDays < 30)
        {
            var body = new DockPanel();
            var ok = new Button { Content = "OK", Padding = new Thickness(12, 3, 12, 4), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 0, 0, 0), ToolTip = "Fermer cette alerte" };
            ok.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            ok.IsEnabled = previewTarget == null;
            ok.Click += (_, _) => Labo.DismissAlert(d.Game);
            DockPanel.SetDock(ok, Dock.Right);
            body.Children.Add(ok);
            var text = new StackPanel();
            text.Children.Add(Caps(alert.Bad ? "Baisse après une mise à jour" : "Mieux depuis une mise à jour", alert.Bad ? "Bad" : "Good"));
            text.Children.Add(Text(alert.Text, 12).With(new Thickness(0, 2, 0, 0)));
            if (alert.Bad) text.Children.Add(Text("Les conditions mesurées sont comparables. Rejouez la même scène avant d’attribuer cette baisse à la mise à jour.", 11, "TextDim").With(new Thickness(0, 4, 0, 0)));
            body.Children.Add(text);
            root.Children.Add(Box(body, alert.Bad ? "BadWash" : "AccentWash", alert.Bad ? "BadLine" : "Stroke").With(new Thickness(0, 0, 0, 14)));
        }

        var content = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, Focusable = false };
        var overview = new StackPanel();
        PlaySession? chosen = null;
        overview.Children.Add(Dashboard(d, row => chosen = row));
        overview.Children.Add(targets);
        overview.Children.Add(new Border { Background = Res("Stroke"), Height = 1, Margin = new Thickness(0, 0, 0, 14) });
        var status = Status(d, previewTarget != null);
        overview.Children.Add(d.State.History.Count == 0 ? status : Pair(status, History(d.State), 1.15));
        content.Content = overview;
        root.Children.Add(content);
        foreach (string label in new[] { "Performances", "Conditions", "Saccades" })
        {
            var tab = new ToggleButton { Content = label, IsChecked = label == "Performances", Padding = new Thickness(12,6,12,6), Margin = new Thickness(6,0,0,0) };
            tab.SetResourceReference(FrameworkElement.StyleProperty, "Chip");
            tab.Click += (_, _) =>
            {
                foreach (ToggleButton item in tabs.Children) item.IsChecked = item == tab;
                IReadOnlyList<PlaySession> sessions = chosen == null || label == "Performances" ? d.Sessions :
                    d.Sessions.Where(x => x.Start < chosen.Start).Append(chosen).ToList();
                content.Content = label switch
                {
                    "Conditions" => Watch(sessions),
                    "Saccades" => DetectiveCard(sessions),
                    _ => overview
                };
            };
            tabs.Children.Add(tab);
        }
        return CardFrame(root);
    }

    private static T Also<T>(this T t, Action<T> a) { a(t); return t; }

    /// <summary>Essai en cours, prochain essai ou raison de ne rien proposer, puis les derniers résultats.</summary>
    private static StackPanel Status(LaboData d, bool preview)
    {
        var st = d.State;
        var p = new StackPanel();
        var (r, why) = Labo.Baseline(d.Sessions, d.SettingsNow);
        if (st.Trial is { } t)
        {
            p.Children.Add(Caps(t.PendingRestore ? "Restauration en attente" : "Essai en cours", "Accent2"));
            p.Children.Add(Text($"{t.Label} : {t.Text(t.Original)} → {t.Text(t.Written)}", 15, "Text", FontWeights.SemiBold).With(new Thickness(0, 3, 0, 8)));
            if (!t.PendingRestore)
            {
                p.Children.Add(Progress(t.Progress));
                string count = t.TestSessions switch { 0 => "En attente de la première partie", 1 => "1 partie comparable", _ => $"{t.TestSessions} parties comparables" };
                p.Children.Add(Text($"{count} · {t.TestMinutes:0.#} min cumulées", 12, "Text").With(new Thickness(0, 5, 0, 0)));
                p.Children.Add(Text($"Minimum de 2 parties de 3 min ou plus et {Labo.MinMinutes:0} min au total.", 11.5, "TextDim"));
            }
            p.Children.Add(Text($"Référence sur {t.BaselineMinutes:0.#} min · {t.Baseline.Fps:0.#} FPS · 1 % low {t.Baseline.Low1:0.#}", 11.5, "TextDim").With(new Thickness(0, 6, 0, 0)));
            if (t.Test is { } test)
                p.Children.Add(Compare(t.Baseline.Fps, test.Fps, t.Baseline.Low1, test.Low1));
            p.Children.Add(Text($"Seuils de comparaison · FPS ±{Math.Max(4,t.Noise):0.#} % · 1 % low ±{1.5*Math.Max(4,t.Noise):0.#} %", 11.5, "TextDim"));
            if (t.PendingRestore)
            {
                if (t.RestoreReason is { Length: > 0 } reason)
                    p.Children.Add(Text(reason, 12, "WarnText", FontWeights.SemiBold).With(new Thickness(0, 6, 0, 0)));
                p.Children.Add(Text($"Le Labo réessaiera de remettre « {t.Text(t.Original)} » dès que le réglage sera accessible. Tout changement externe sera conservé.", 11.5, "TextDim"));
            }
            if (t.Ignored.Count > 0)
            {
                p.Children.Add(Text("Parties écartées (pas comparables) :", 11.5, "Text").With(new Thickness(0, 8, 0, 2)));
                foreach (var line in t.Ignored.TakeLast(3))
                    p.Children.Add(Row("Warn", Text(line, 11, "TextDim")));
            }
            var cancel = new Button { Content = t.PendingRestore ? "Réessayer la restauration" : $"Annuler l'essai (remettre « {t.Text(t.Original)} »)", Padding = new Thickness(12, 5, 12, 6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            cancel.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            cancel.IsEnabled = !preview;
            cancel.Click += (_, _) => Run(cancel, () => Labo.Cancel(d.Game), "Essai terminé. Consultez le résultat dans l’historique.");
            p.Children.Add(cancel);
            if (Labo.Unreachable(t))
            {
                // Sans cette sortie, l'essai resterait en attente pour toujours et bloquerait le Labo de ce jeu.
                p.Children.Add(Text($"« {t.Label} » est introuvable dans les réglages du jeu (fichier supprimé ou réinitialisé). Rien ne peut être remis. " +
                    $"Si le jeu repasse un jour à « {t.Text(t.Written)} », changez-le dans ses options.", 11.5, "TextDim").With(new Thickness(0, 8, 0, 0)));
                var abandon = new Button { Content = "Abandonner l'essai", Padding = new Thickness(12, 5, 12, 6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
                abandon.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
                abandon.IsEnabled = !preview;
                abandon.Click += (_, _) => Run(abandon, () => Labo.Abandon(d.Game), "Essai terminé. Le Labo est de nouveau disponible pour ce jeu.");
                p.Children.Add(abandon);
            }
        }
        else if (r == null)
        {
            p.Children.Add(Caps("Prochaine étape", "Accent2"));
            p.Children.Add(Text(why, 12.5).With(new Thickness(0, 4, 0, 0)));
            if (d.Knobs.Count == 0)
                p.Children.Add(Text("Ce jeu n'a pas de réglages que le Labo sait changer : il surveille quand même ses performances après chaque mise à jour.", 11.5, "TextDim").With(new Thickness(0, 6, 0, 0)));
        }
        else
        {
            p.Children.Add(Caps("Recommandation", "Accent2").With(new Thickness(0,0,0,6)));
            p.Children.Add(Text($"Référence · {r.Perf.Fps:0} FPS, 1 % low {r.Perf.Low1:0} · {r.Sessions} partie{(r.Sessions > 1 ? "s" : "")} ({r.Minutes:0} min), "
                + (r.NoiseKnown ? $"écart habituel ±{r.Noise:0} %" : "écart entre parties encore inconnu"), 11.5, "TextDim").With(new Thickness(0, 0, 0, 8)));
            p.Children.Add(Text(r.Perf.Load.Summary(r.Minutes) ?? "Aucun relevé simultané du CPU et du GPU pour ces parties.",
                11.5, "TextDim").With(new Thickness(0, 0, 0, 8)));
            var (prop, whyNot) = Labo.Propose(st, d.Knobs, r);
            var options = new StackPanel();
            if (prop == null)
            {
                bool met = st.Target > 0 && Labo.Met(r.Perf, st.Target);
                p.Children.Add(Row(met ? "Good" : st.Target > 0 ? "Warn" : "TextDim", Text(whyNot, 12.5)));
                if (d.Knobs.Count == 0)
                    p.Children.Add(Text("Le Labo surveille quand même ce jeu : il vous prévient si ses performances baissent après une mise à jour du pilote, de Windows ou du jeu.", 11.5, "TextDim").With(new Thickness(15, 6, 0, 0)));
                prop = Labo.Propose(st, d.Knobs, r, explore: true).Proposal;
                if (prop != null)
                    p.Children.Add(new Expander { Header = "Voir un essai exploratoire", Content = options,
                        Foreground = Res("Text"), Margin = new Thickness(0, 8, 0, 0) });
            }
            else
            {
                p.Children.Add(Caps(prop.Raise ? "Prochain essai · plus beau" : "Prochain essai · plus fluide", "Accent2"));
                p.Children.Add(options);
            }
            if (prop != null)
            {
                options.Children.Add(Text($"{prop.Knob.Label} : {Labo.Show(prop.Knob, prop.From)} → {Labo.Show(prop.Knob, prop.ToValue)}", 15, "Text", FontWeights.SemiBold).With(new Thickness(0, 3, 0, 4)));
                options.Children.Add(Text(prop.Why, 11.5, "TextDim"));
                if (d.Game.Settings.Profile != LaunchProfile.None)
                    options.Children.Add(Text("Le Labo travaille sur vos propres réglages : choisissez « Mes réglages » comme profil de lancement pour l'utiliser.", 11.5, "WarnText").With(new Thickness(0, 8, 0, 0)));
                else
                {
                    var go = new Button { Content = "Essayer ce réglage", Padding = new Thickness(16, 7, 16, 8), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0), Tag = 10,
                        IsEnabled = !preview && !d.Game.IsRunning, ToolTip = preview ? "Aperçu en lecture seule" : d.Game.IsRunning ? "Fermez le jeu pour lancer l'essai" : null };
                    go.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
                    go.Click += (_, _) => Run(go, () => Labo.Apply(d.Game, prop, r), $"Essai lancé : {prop.Knob.Label} à « {Labo.Show(prop.Knob, prop.ToValue)} ». Jouez normalement.");
                    options.Children.Add(go);
                    options.Children.Add(Text("Le Labo sauvegarde le réglage puis compare au moins deux parties similaires. Sans gain confirmé en mode performance, il remet la valeur initiale.", 10.5, "TextDim").With(new Thickness(0, 6, 0, 0)));
                }
            }
        }

        return p;
    }

    private static StackPanel History(LaboGame st)
    {
        var p = new StackPanel();
        if (st.History.Count > 0)
        {
            p.Children.Add(Caps("Derniers essais").With(new Thickness(0, 0, 0, 6)));
            foreach (var h in st.History.AsEnumerable().Reverse().Take(4))
            {
                string brush = h.Verdict == "gardé" ? "Good" : h.Verdict == "remis" ? "Warn" : "TextDim";
                var line = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                if (h.FpsGain is double gain)
                {
                    // Coloré seulement quand le gain est retenu : un « +1 % » dans le bruit n'est pas un succès.
                    var v = Text($"{gain:+0;−0} %", 12, h.Verdict == "gardé" ? "Good" : "TextDim", FontWeights.Bold).With(new Thickness(8, 0, 0, 0));
                    v.ToolTip = h.LowGain is double low ? $"Images/s {gain:+0.#;−0.#} % · 1 % low {low:+0.#;−0.#} %" : null;
                    DockPanel.SetDock(v, Dock.Right);
                    line.Children.Add(v);
                }
                var text = new StackPanel();
                text.Children.Add(Text($"{h.Label} : {h.FromText ?? Labo.Show(SectionOf(h.Id), h.From)} → {h.ToText ?? Labo.Show(SectionOf(h.Id), h.To)} · {h.Verdict}", 12));
                if (h == st.History.Last() && h.Sessions > 0 && h.FpsGain.HasValue)
                    text.Children.Add(Compare(h.BeforeFps, h.AfterFps, h.BeforeLow, h.AfterLow));
                else if (h.Sessions > 0 && h.FpsGain.HasValue)
                    text.Children.Add(Text($"FPS {h.BeforeFps:0.#} → {h.AfterFps:0.#}   ·   1 % low {h.BeforeLow:0.#} → {h.AfterLow:0.#}   ·   {h.Sessions} parties", 11.5, "Text"));
                text.Children.Add(Text($"{Day(h.When)} · {h.Note}", 10.5, "TextDim"));
                line.Children.Add(Row(brush, text));
                p.Children.Add(line);
            }
        }
        return p;
    }

    private static string SectionOf(string id) => id.Split('|') is { Length: >= 3 } parts ? parts[1] : "";

    private static Border Progress(double fraction)
    {
        var bar = new Border { CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Background = Res("AccentGradient") };
        var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Res("Raise2"), Child = bar, ClipToBounds = true };
        track.SizeChanged += (_, _) => bar.Width = Math.Max(fraction > 0 ? 8 : 0, track.ActualWidth * fraction);
        return track;
    }

    private static DockPanel Row(string brush, UIElement content)
    {
        var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
        var dot = Dot(brush);
        DockPanel.SetDock(dot, Dock.Left);
        row.Children.Add(dot);
        row.Children.Add(content);
        return row;
    }

    private static async void Run(Button b, Func<string> act, string ok)
    {
        b.IsEnabled = false;
        string msg;
        try { msg = await Task.Run(act); }
        catch (Exception e) { Log.Error("Labo", e); msg = e.Message; }
        App.Toast(msg.Length == 0 ? ok : msg, msg.Length > 0);
        b.IsEnabled = true;
    }

    // ───────────── Ce que le Labo surveille ─────────────
    /// <summary>
    /// Ce qui pourrait fausser une comparaison, relevé pendant la dernière partie et comparé à celle d'avant : génération
    /// d'images, charge du PC, affichage, Super Boost et Latency, pilote, Windows, version du jeu, chauffe, batterie.
    /// </summary>
    public static StackPanel Watch(IReadOnlyList<PlaySession> sessions)
    {
        var p = new StackPanel();
        p.Children.Add(Caps("Ce que le Labo surveille"));
        var measured = Measured(sessions);
        if (measured.Count == 0)
        {
            p.Children.Add(Text("Relevé pendant chaque partie : génération d'images (jeu, AFMF, Lossless Scaling), charge du PC, affichage, pilote, Windows, version du jeu, chauffe. Une partie où l'un d'eux change n'est jamais comparée.", 11.5, "TextDim").With(new Thickness(0, 4, 0, 0)));
            return p;
        }
        var last = measured[^1];
        var prev = measured.Count > 1 ? measured[^2] : null;
        var date = sessions.Where(s => s.Perf is { Fps: > 0, Minutes: >= 3 }).Max(s => s.Start);
        p.Children.Add(Text(date.ToString("d MMMM à HH:mm", Fr) + (prev != null ? " · Les changements depuis la partie précédente apparaissent en orange." : ""), 12, "TextDim").With(new Thickness(0, 2, 0, 8)));
        bool fresh = last.Driver != null || last.OtherCpu != null;
        const string later = "relevé dès la prochaine partie";
        void Item(string name, string value, string brush, string tip)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), ToolTip = tip, Background = Brushes.Transparent };
            var dot = Dot(brush, 6);
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            var n = Text(name, 11.5, "TextDim").With(new Thickness(0, 0, 10, 0));
            n.TextWrapping = TextWrapping.NoWrap;
            DockPanel.SetDock(n, Dock.Left);
            row.Children.Add(n);
            row.Children.Add(new TextBlock { Text = value, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Res(brush == "Warn" ? "WarnText" : "Text"),
                TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap });
            p.Children.Add(row);
        }
        static string Level(bool changed) => changed ? "Warn" : "Good";

        bool fg = prev != null && (GameConfig.Differs(last.FrameGen, prev.FrameGen) || last.FrameGenOn != null && prev.FrameGenOn != null && last.FrameGenOn != prev.FrameGenOn);
        Item("Génération d'images", last.FrameGenOn == null && last.FrameGen == null ? "inconnue" : Labo.FrameGenShort(last.FrameGenOn) + (fg ? " · changée" : ""),
            last.FrameGenOn == null && last.FrameGen == null ? "TextDim" : Level(fg),
            "Génération d'images du jeu (FSR, DLSS, XeSS), AFMF du pilote AMD ou Lossless Scaling : elle peut doubler les images par seconde affichées. Le Labo ne compare que des parties avec la même.");
        if (last.OtherCpu is double oc)
        {
            bool busy = oc > 15 || prev?.OtherCpu is double po && Math.Abs(po - oc) > 8;
            Item("Charge du PC", $"{oc:0} % ailleurs" + (last.OtherTop is { } top ? $" ({Program(top)})" : ""), Level(busy),
                "Processeur pris par les autres programmes pendant la partie (et leurs accès disque). Écart de plus de 8 points entre deux parties : pas comparées.");
        }
        else Item("Charge du PC", later, "TextDim", "Processeur et disque pris par les autres programmes pendant la partie.");
        bool display = prev != null && (last.Display.Length > 0 && prev.Display.Length > 0 && last.Display != prev.Display || last.Hz > 0 && prev.Hz > 0 && last.Hz != prev.Hz);
        Item("Affichage", (last.Display.Length > 0 ? last.Display.ToLowerInvariant() : "inconnu") + (last.Hz > 0 ? $" · {last.Hz} Hz" : ""), Level(display),
            "Mode d'affichage du jeu et fréquence de l'écran : ils changent la façon dont les images sont limitées et comptées.");
        bool tools = prev != null && (last.Boost != prev.Boost || last.Latency != prev.Latency);
        Item("Super Boost / Latency", last.Boost && last.Latency ? "les deux" : last.Boost ? "Super Boost" : last.Latency ? "Latency" : "aucun", Level(tools),
            "Le Super Boost et le mode Latency changent les performances : une partie avec et une partie sans ne sont pas comparées.");
        string Env(string? now, string? before, Func<string, string> show) => now == null ? later : show(now) + (before != null && before != now ? " · mis à jour" : "");
        string EnvLevel(string? now, string? before) => now == null ? "TextDim" : Level(before != null && before != now);
        Item("Pilote graphique", Env(last.Driver, prev?.Driver, Labo.DriverVersion), EnvLevel(last.Driver, prev?.Driver),
            "Une mise à jour du pilote change souvent les performances : le Labo le signale à part, sans l'attribuer à vos réglages.");
        Item("Windows", Env(last.Os, prev?.Os, v => v), EnvLevel(last.Os, prev?.Os), "Numéro de version de Windows (mises à jour comprises).");
        Item("Version du jeu", Env(last.Build, prev?.Build, v => v), EnvLevel(last.Build, prev?.Build), "Version installée du jeu (numéro de Steam, ou version du fichier).");
        void Signal(string title, SensorCount count, string tip) =>
            Item(title, count.Status, count.Samples == 0 ? "TextDim" : Level(count.Sustained(last.Minutes)), tip);
        if (last.Signals == default && last.Throttled)
            Item("Ancien relevé", "alerte combinée", "Warn", "Température élevée ou limite CPU. La cause exacte est inconnue.");
        else
        {
            Signal("CPU ≥ 95 °C", last.Signals.Cpu, "Relevés au-dessus du seuil ou à celui-ci, sur les températures CPU disponibles.");
            Signal("GPU ≥ 90 °C", last.Signals.Gpu, "Une température élevée seule ne prouve pas une baisse de fréquence.");
            Signal("Point chaud ≥ 105 °C", last.Signals.Hotspot, "Capteur du point le plus chaud de la carte graphique.");
            Signal("Limite CPU", last.Signals.Limit, "Baisse inhabituelle de la limite de performance signalée par Windows. Sa cause reste à vérifier.");
            if (last.Signals.PeakHotspot is double peak)
                Item("Point chaud maximal", $"{peak:0.#} °C", "Text", "Maximum relevé pendant la partie.");
            if (!last.Power.Mixed && !last.Power.Changed && last.Signals.ClockSummary() is string clocks)
                p.Children.Add(Text(clocks, 11.5, "TextDim").With(new Thickness(0, 4, 0, 4)));
        }
        void Pressure(string title, PressureSeries series, string unit, string help)
        {
            string value = series.Peak is double max ? $"pic {max:0.#} {unit} · {series.High}/{series.Samples}" : "indisponible";
            Item(title, value, series.Samples == 0 ? "TextDim" : Level(series.Associated), help + " " + series.Evidence);
            if (series.Associated) p.Children.Add(Text(title + " · " + series.Evidence, 11.5, "Warn").With(new Thickness(0, 4, 0, 4)));
        }
        Pressure("VRAM occupée", last.Pressure.Video, "%", "Utilisation totale de la carte dédiée identifiée. Seuil de 95 %.");
        Pressure("RAM occupée", last.Pressure.Memory, "%", "Mémoire physique du PC. Seuil de moins de 6 % disponibles.");
        Pressure("Volume du jeu", last.Pressure.Disk, "ms", "Temps moyen d’accès au volume de l’exécutable. Seuil de 80 ms avec activité du jeu. Les données peuvent être installées ailleurs.");
        if (last.Power.Mixed || prev != null && last.Power.OtherCard(prev.Power))
            Item("Carte graphique", "comparaison exclue", "Warn", "Carte différente ou plusieurs cartes relevées.");
        else if (last.Power.Changed || prev != null && (prev.Power.Changed || last.Power.Conflicts(prev.Power)))
            Item("Limite AMD", "comparaison exclue", "Warn", "Le réglage de puissance diffère pendant le suivi ou entre les parties.");
        else if (prev != null && last.Power.Adapter != null && prev.Power.Adapter != null &&
                 last.Power.BusyClock.Count >= 30 && prev.Power.BusyClock.Count >= 30 &&
                 !last.SettingsChanged && !prev.SettingsChanged && last.Settings == prev.Settings &&
                 Labo.Differences(last, prev).Count == 0)
        {
            var now = last.Power.BusyClock;
            var before = prev.Power.BusyClock;
            Item("Écart GPU ≥ 97 %", $"{now.Sum / now.Count - before.Sum / before.Count:+0;-0;0} MHz", "Text",
                "Écart moyen avec la partie précédente à partir de 97 % de charge GPU. La scène peut varier.");
        }
        if (last.Power.Summary() is string power)
            p.Children.Add(Text(power, 11.5, "TextDim").With(new Thickness(0, 6, 0, 4)));
        if (last.Battery) Item("Alimentation", "sur batterie", "Warn", "Sur batterie, Windows limite les performances.");
        if (last.AwayMinutes >= 0.5) Item("Hors du jeu", $"{last.AwayMinutes:0} min non comptées", "Good", "Temps passé sur une autre fenêtre pendant la partie : il n'entre pas dans les mesures.");
        return p;
    }

    // ───────────── Enquêteur de saccades ─────────────
    /// <summary>Carte de l'Enquêteur de saccades : la dernière partie mesurée de ce jeu, saccade par saccade.</summary>
    public static Border DetectiveCard(IReadOnlyList<PlaySession> sessions)
    {
        var p = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var icon = new TextBlock { Text = "", FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 17, Foreground = Res("Accent2"), Margin = new Thickness(0, 1, 10, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        head.Children.Add(Text("Enquêteur de saccades", 16, "Text", FontWeights.Bold));
        p.Children.Add(head);
        var s = sessions.Where(x => x.Perf is { Fps: > 0, Minutes: >= 2 }).OrderBy(x => x.Start).LastOrDefault();
        if (s == null)
        {
            p.Children.Add(Text("Jouez une partie avec les mesures activées : chaque saccade sera reliée à ce que faisait le PC à cette seconde-là (disque, antivirus, mises à jour, pilote, programmes lancés, mémoire), et aux événements notés par Windows.", 12, "TextDim"));
            return CardFrame(p);
        }
        var perf = s.Perf!;
        double perMin = perf.Minutes > 0 ? perf.Stutters / perf.Minutes : 0;
        string level = perf.Stutters == 0 ? "Good" : perMin >= 2 ? "Bad" : perMin >= 0.5 ? "Warn" : "Good";
        p.Children.Add(Text($"Partie du {s.Start.ToString("d MMMM à HH:mm", Fr)}", 11.5, "TextDim"));
        p.Children.Add(Text(perf.Stutters == 0 ? "Aucune saccade" : $"{perf.Stutters} saccade{(perf.Stutters > 1 ? "s" : "")}" + (perMin >= 0.1 ? $" · {perMin:0.#} par minute" : ""),
            15, level, FontWeights.SemiBold).With(new Thickness(0, 2, 0, 8)));
        if (Findings(perf, 5, 4) is { } f) p.Children.Add(f);
        else if (perf.Stutters > 0) p.Children.Add(Text("Le détail de chaque saccade est relevé depuis AstraHub 2.17 : il s'affichera après votre prochaine partie.", 11.5, "TextDim"));
        else p.Children.Add(Text("Aucune saccade détectée pendant les périodes mesurées.", 11.5, "TextDim"));
        return CardFrame(p);
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>Une combinaison de signaux reste une observation à vérifier.</summary>
    private static string CauseBrush(string cause) => cause switch
    {
        "unknown" => "TextDim",
        _ when cause.Contains('|') => "Warn",
        "gpu" or "cpu" or "load" or "save" or "shader" or "heat" or "temperature" or "cpulimit" => "Warn",
        _ => "Bad",
    };

    /// <summary>
    /// Ce que l'Enquêteur a trouvé : épisodes de saccades avec leur cause et ce qui a été relevé, saccades à intervalle
    /// fixe, conseil, et ce que Windows a noté pendant la partie. Parties d'avant la 2.17 : les causes seules. Null : rien.
    /// </summary>
    public static StackPanel? Findings(PerfReport p, int maxIncidents, int maxEvents)
    {
        if (p.Stutters <= 0) return null;
        var st = new StackPanel();
        if (p.Load.HitchComparison(p.Minutes) is string comparison)
            st.Children.Add(Text(comparison, 11.5, "TextDim").With(new Thickness(0, 0, 0, 8)));
        st.Children.Add(Text(StutterDetective.Assessment(p.Pressure), 11, "Text").With(new Thickness(0, 0, 0, 3)));
        if (p.Incidents is { Count: > 0 } incidents)
        {
            foreach (var i in incidents.OrderByDescending(i => i.Count * Math.Max(1, i.WorstMs)).Take(maxIncidents).OrderBy(i => i.At))
                st.Children.Add(Row(CauseBrush(i.Cause), Text(StutterDetective.Line(i), 11, i.Cause == "unknown" ? "TextDim" : "Text")));
        }
        else if (p.StutterCauses is { Count: > 0 } causes)
        {
            st.Children.Add(Text("Ce qui se passait (probable) :", 11, "Text").With(new Thickness(0, 0, 0, 1)));
            foreach (var (cause, n) in causes.OrderByDescending(kv => kv.Key == "unknown" ? -1 : kv.Value).Take(3))
                st.Children.Add(Row(CauseBrush(cause), Text($"{Capital(StutterProbe.Describe(cause))} — {n} fois", 11, cause == "unknown" ? "TextDim" : "Text")));
        }
        if (p.Periodic is double period)
            st.Children.Add(Box(Text(StutterDetective.PeriodText(period), 11, "Text"), "WarnWash", "WarnLine").With(new Thickness(0, 7, 0, 0)));
        var matches = p.Pressure.Associations().ToArray();
        if (matches.Length == 1 && StutterProbe.Advice(matches[0].Code) is { } tip)
            st.Children.Add(Text(tip, 10.5, "TextDim").With(new Thickness(0, 6, 0, 0)));
        if (maxEvents > 0 && p.WinEvents is { Count: > 0 } events)
        {
            st.Children.Add(Text("Noté par Windows pendant la partie :", 11, "Text").With(new Thickness(0, 8, 0, 1)));
            foreach (var e in events.Take(maxEvents))
                st.Children.Add(Row("Accent2", Text(e, 10.5, "TextDim")));
        }
        return st.Children.Count > 0 ? st : null;
    }

    // ───────────── Résumé (panneau Mesures) ─────────────
    /// <summary>Une ligne pour le panneau Mesures : essai en cours, alerte, objectif.</summary>
    public static string Summary(Game g, IReadOnlyList<PlaySession> sessions)
    {
        var st = Labo.StateOf(g);
        if (st.Trial is { } t)
            return t.PendingRestore ? $"{g.Name} · restauration en attente" :
                $"{g.Name} · {t.Label} en essai · {t.TestSessions} partie{(t.TestSessions > 1 ? "s" : "")}, {t.TestMinutes:0.#} min · objectif de 2 parties et {Labo.MinMinutes:0} min.";
        if (st.Alert is { Bad: true } a && (DateTime.Now - a.When).TotalDays < 30)
            return $"{g.Name} : performances en baisse depuis une mise à jour. Ouvrez la fiche du jeu pour le détail.";
        var last = Measured(sessions).LastOrDefault();
        if (st.Target <= 0) return $"{g.Name} : choisissez un objectif d'images par seconde, le Labo cherche les bons réglages.";
        if (last == null) return $"{g.Name} : objectif {st.Target} images/s, en attente d'une partie mesurée.";
        return $"{g.Name} : objectif {st.Target} images/s · dernière partie {last.Fps:0}, 1 % low {last.Low1:0}" + (Labo.Met(last, st.Target) ? " · atteint." : ".");
    }
}
