using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Latency intelligent (sous-onglet du hub Performances) : Radeon Chill réglé en continu pendant la partie. Bandeau avec
/// le bouton, relevé en direct (Chill, FPS, latence mesurée et totale), décisions prises depuis le démarrage, profils AMD
/// des jeux libérés, et les règles du réglage. Toutes les valeurs viennent de <see cref="SmartCap"/> et du pilote.
/// </summary>
public sealed class SmartLatencyView : UserControl
{
    private static LatencyOptions Opt => App.Settings.Latency;

    private readonly ModeHero _hero = new(true, "Latency intelligent");
    private readonly Button _toggle, _restore;
    private readonly TextBlock _toggleText;
    private readonly UniformGrid _stats = new() { Rows = 1, Columns = 4, Margin = new Thickness(0, 14, -12, 14) };
    private readonly StackPanel _history = new();
    private readonly StackPanel _profiles = new();
    private readonly TextBlock _historyCount = new(), _profileCount = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _busy;
    private int _shown = -1;

    public SmartLatencyView()
    {
        _toggle = PerfParts.Button("", "Activer", "PrimaryButton", Toggle, out _toggleText);
        _restore = PerfParts.Button("", "Remettre les profils AMD", "GhostButton", RestoreProfiles, out _);
        _restore.ToolTip = "Remet tout de suite le fichier des profils AMD Software tel qu'il était avant AstraHub. Latency intelligent les libérera de nouveau à la prochaine partie s'il reste activé.";
        _hero.Buttons.Children.Add(_toggle);
        _hero.Buttons.Children.Add(_restore);

        var historyCard = Card(Header("Décisions", _historyCount, Glyph("", 13).Tweak(g => g.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"))),
            _history, new Thickness(0, 0, 0, 12));
        var profileCard = Card(Header("Profils AMD des jeux", _profileCount, Glyph("", 13).Tweak(g => g.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"))),
            _profiles, new Thickness(0, 0, 0, 12));
        var rules = new StackPanel();
        foreach (var line in new[]
        {
            "Quand la carte graphique sature (95 % et plus), les images attendent en file : c'est le délai qui s'ajoute entre votre action et l'image.",
            "Quelques limites de Chill sont essayées autour des FPS du moment, 6 secondes chacune. Latence totale = latence mesurée + attente d'image (une demi-image rendue).",
            $"Gardée : la limite qui baisse la latence totale d'au moins {ChillTuner.Margin:0.0} ms sans faire perdre plus de {ChillTuner.MaxLoss:0 %} de FPS. Les images au-delà de ce que l'écran affiche ne comptent pas.",
            "Sinon, Anti-Lag reste. La recherche reprend quand la scène change (FPS, charge de la carte) ; une scène où rien n'a gagné n'est pas réessayée pendant 5 minutes.",
            "Avec la génération d'images (FSR 3 / 4), Chill compte les images rendues : la limite est divisée d'autant.",
        })
            rules.Children.Add(Dim("•  " + line, 12).Tweak(t => { t.Margin = new Thickness(0, 0, 0, 6); t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"); }));
        var rulesCard = Card(Header("Règles du réglage", null), rules, new Thickness(0));

        var right = new StackPanel();
        right.Children.Add(profileCard);
        right.Children.Add(rulesCard);
        var lower = new Grid();
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star) });
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        historyCard.Margin = new Thickness(0, 0, 12, 0);
        historyCard.VerticalAlignment = VerticalAlignment.Top;
        lower.Children.Add(historyCard);
        Grid.SetColumn(right, 1);
        lower.Children.Add(right);

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16) };
        page.Children.Add(_hero);
        page.Children.Add(_stats);
        page.Children.Add(lower);
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        _timer.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) => { if (IsVisible) { Refresh(); _timer.Start(); } else _timer.Stop(); };
        this.Bind<Action>(h => App.Latency.Changed += h, h => App.Latency.Changed -= h, () => Dispatcher.BeginInvoke(Refresh));
        Refresh();
    }

    private async void Toggle()
    {
        if (_busy) return;
        _busy = true;
        _toggle.IsEnabled = false;
        try
        {
            bool latency = App.Latency.IsActive, on = !(latency && Opt.SmartCap);
            if (on && !latency)
            {
                // Mode Latency coupé : il s'active avec Latency intelligent.
                Opt.SmartCap = true;
                App.SaveSettings();
                var report = await Task.Run(() => App.Latency.Apply());
                App.Toast(report.Any(l => l.Contains('✗')) ? "Mode Latency activé avec Latency intelligent : certains réglages ont été refusés, voir le rapport dans Latency."
                    : "Latency intelligent activé, avec le mode Latency.", report.Any(l => l.Contains('✗')));
            }
            else
            {
                await Task.Run(() => App.Latency.SetSmart(on));
                App.Toast(on ? "Latency intelligent activé. Pendant ses essais, environ 30 secondes, les images par seconde baissent."
                    : "Latency intelligent désactivé : Chill, Anti-Lag et profils AMD des jeux remis comme avant.");
            }
        }
        catch (Exception e) { Log.Error("Latency intelligent", e); App.Toast("Latency intelligent : erreur, voir le journal.", true); }
        finally { _busy = false; _toggle.IsEnabled = true; Refresh(); }
    }

    private async void RestoreProfiles()
    {
        await Task.Run(AmdGameProfile.Restore);
        App.Toast(AmdGameProfile.Released().Count == 0 ? "Profils AMD Software remis comme avant AstraHub." : "Profils AMD : remise non vérifiée, voir le journal.", AmdGameProfile.Released().Count > 0);
        Refresh();
    }

    private void Refresh()
    {
        bool latency = App.Latency.IsActive, on = latency && Opt.SmartCap;
        var cap = App.GameBoost.Cap;
        var now = cap.Now is { } n && DateTime.Now - n.At < TimeSpan.FromSeconds(5) ? n : null;

        _hero.Show(on);
        _toggleText.Text = on ? "Désactiver" : "Activer";
        _hero.Title.Text = on ? (now != null ? now.Game : "Activé") : latency ? "Désactivé" : "Mode Latency coupé";
        if (on)
            _hero.SetMeta((cap.Status.Length > 0 ? cap.Status : "En attente d'une partie : Chill est réglé dès qu'un jeu est au premier plan et que la carte graphique sature.", false));
        else
            _hero.SetMeta(((latency ? "Chill n'est pas réglé pendant les parties ; Anti-Lag reste." : "Activer Latency intelligent active aussi le mode Latency.")
                + " Ses essais font baisser les images par seconde, environ 30 secondes.", false));

        _stats.Children.Clear();
        string ms(double v) => double.IsNaN(v) || v <= 0 ? "—" : $"{v:0.0} ms".Replace('.', ',');
        _stats.Children.Add(GameView.Stat("Chill", now == null ? "—" : now.Cap is int c ? $"{c} FPS" : "Anti-Lag",
            now == null ? "aucune partie mesurée" : now.Cap != null ? (now.Ratio > 1 ? $"{now.Driver} images rendues · {now.Phase}" : now.Phase) : now.Phase,
            null, "Limite posée par Radeon Chill en images affichées ; « Anti-Lag » : aucune limite, Anti-Lag agit."));
        _stats.Children.Add(GameView.Stat("FPS", now == null ? "—" : $"{now.Fps:0}", now == null ? "" : now.FrameGen.Length > 0 ? $"génération d'images : {now.FrameGen}" : $"carte graphique à {now.Gpu:0} %",
            null, "Images affichées par seconde, mesurées en direct."));
        _stats.Children.Add(GameView.Stat("Latence mesurée", now == null ? "—" : ms(now.Latency), now == null ? "" : $"carte graphique à {now.Gpu:0} %",
            null, "Délai mesuré entre l'envoi d'une image par le jeu et son affichage."));
        _stats.Children.Add(GameView.Stat("Latence totale", now == null ? "—" : ms(now.Total), now == null ? "" : "mesurée + attente d'image",
            null, "Ce que Latency intelligent rend le plus bas : latence mesurée plus une demi-image rendue d'attente pour votre action."));

        var history = cap.History;
        if (history.Count != _shown)
        {
            _shown = history.Count;
            _history.Children.Clear();
            _historyCount.Text = history.Count.ToString();
            if (history.Count == 0)
                _history.Children.Add(Dim("Aucune décision depuis le démarrage d'AstraHub. Elles s'affichent ici pendant la partie : essais, limite gardée, retour à Anti-Lag.", 12)
                    .Tweak(t => t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim")));
            foreach (var (at, text) in Enumerable.Reverse(history).Take(30))
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var time = new TextBlock { Text = at.ToString("HH:mm:ss"), FontSize = 11.5, Width = 62, VerticalAlignment = VerticalAlignment.Top };
                time.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
                DockPanel.SetDock(time, Dock.Left);
                row.Children.Add(time);
                var body = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
                body.SetResourceReference(TextBlock.ForegroundProperty, text.Contains("gardé ") && !text.Contains("Anti-Lag gardé") ? "Good" : "Text");
                row.Children.Add(body);
                _history.Children.Add(row);
            }
        }

        var released = AmdGameProfile.Released();
        _profileCount.Text = released.Count.ToString();
        _restore.Visibility = released.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _profiles.Children.Clear();
        _profiles.Children.Add(Dim(released.Count == 0
            ? "Aucun profil libéré. Si un jeu a son propre profil dans AMD Software qui règle Chill, Anti-Lag ou Boost, Latency intelligent lui donne une copie sans ces trois réglages pendant que c'est activé."
            : "Ces jeux utilisent une copie de leur profil AMD Software sans Chill, Anti-Lag ni Boost ; tous leurs autres réglages restent. Le profil d'origine revient à l'identique quand Latency intelligent ou le mode Latency est coupé.", 12)
            .Tweak(t => { t.Margin = new Thickness(0, 0, 0, 8); t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"); }));
        foreach (var g in released)
            _profiles.Children.Add(new TextBlock { Text = $"{System.IO.Path.GetFileNameWithoutExtension(g.Exe)}  ·  depuis le {g.At:dd'/'MM 'à' HH:mm}", FontSize = 12.5, Margin = new Thickness(0, 0, 0, 4) }
                .Tweak(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Text")));
    }
}
