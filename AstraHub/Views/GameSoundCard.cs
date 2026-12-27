using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Thème Jeux : les jeux de tir et compétitifs trouvés sur le PC, et pour chacun le réglage publié qui lui convient (<see cref="GameSound"/>).
/// Choisir un jeu montre son réglage ; seul « Appliquer » change le son.
/// </summary>
internal sealed class GameSoundCard : Border
{
    private readonly Func<string, Task> _apply;
    private readonly WrapPanel _tiles = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _count = new(), _none = Dim("Aucun jeu de tir ou compétitif trouvé dans votre bibliothèque. Choisissez le vôtre dans la liste : son réglage s'affiche ici.", 12);
    private readonly Border _countPill;
    private readonly ComboBox _others = new() { Width = 236, DisplayMemberPath = "Name" };
    private readonly TextBlock _name = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _stateText = new() { FontSize = 9.5, FontWeight = FontWeights.Bold };
    private readonly Border _state;
    private readonly TextBlock _about = Dim("", 12.5), _credit = Dim("", 11.5);
    private readonly MiniCurve _curve = new() { Height = 54, Margin = new Thickness(0, 10, 0, 8) };
    private readonly WrapPanel _filters = new();
    private readonly StackPanel _advice = new();
    private readonly Border _adviceBox;
    private readonly Button _use, _back;
    private readonly Grid _detail = new() { Margin = new Thickness(0, 4, 0, 0) };

    private List<SoundGame> _games = new();
    private GamePreset? _shown;
    private string _title = "", _drawn = "?";
    private bool _filling, _reading;

    private sealed record Choice(string Name, GamePreset? Preset) { public override string ToString() => Name; }

    /// <summary>Le thème Jeux vient d'être choisi : une fois la carte remplie, la page glisse jusqu'à elle, sous cet élément.</summary>
    public FrameworkElement? RevealUnder { get; set; }

    public GameSoundCard(Func<string, Task> apply)
    {
        _apply = apply;
        Style = Res<Style>("CardBorder");
        Padding = new Thickness(16, 14, 16, 14);
        Margin = new Thickness(0, 0, 0, 14);
        Visibility = Visibility.Collapsed;

        _countPill = Count(_count);
        _countPill.Margin = new Thickness(10, 0, 0, 0);
        var choices = new List<Choice> { new("Un autre jeu…", null) };
        choices.AddRange(GameSound.Presets.Where(p => !p.General).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Select(p => new Choice(p.Name, p)));
        choices.Add(new Choice(GameSound.General.Name, GameSound.General));
        _others.ItemsSource = choices;
        _others.SelectedIndex = 0;
        _others.ToolTip = "Tous les jeux dont le réglage a été publié.";
        AutomationProperties.SetAutomationId(_others, "GameSoundOthers");
        AutomationProperties.SetName(_others, "Un autre jeu");
        _others.SelectionChanged += (_, _) => { if (!_filling && _others.SelectedItem is Choice { Preset: { } p }) Show(p, p.Name); };
        DockPanel.SetDock(_others, Dock.Right);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 4), Children = { _others, Row(Label("Jeux compétitifs et jeux de tir"), _countPill) } };

        _name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        _state = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = _stateText };
        _about.Margin = new Thickness(0, 5, 0, 0);
        _use = PerfParts.Button("\uE73E", "Appliquer ce réglage", "PrimaryButton", () => _ = UseAsync(_shown?.Id ?? ""), out _);
        AutomationProperties.SetAutomationId(_use, "GameSoundUse");
        _back = MediaHero.SmallButton("\uE777", "Revenir au thème Jeux", () => _ = UseAsync(""), out _);
        _back.ToolTip = "Remet la courbe d'origine du thème Jeux.";
        AutomationProperties.SetAutomationId(_back, "GameSoundBack");
        var source = MediaHero.SmallButton("\uE8A7", "Voir la source", () => { if (_shown != null) NewsWindow.Open(_shown.Page); }, out _);
        source.ToolTip = "Ouvre dans le navigateur la page d'où viennent ces valeurs.";
        var name = new DockPanel { Children = { _name } };
        DockPanel.SetDock(_name, Dock.Left);
        name.Children.Add(_state.Tweak(s => s.HorizontalAlignment = HorizontalAlignment.Left));
        var left = new StackPanel { Children = { name, _about, _curve, _filters, Row(_use, _back, source).Tweak(r => r.Margin = new Thickness(0, 8, 0, 0)) } };

        _adviceBox = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 13, 16, 13), Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Stretch, Child = _advice };
        _adviceBox.SetResourceReference(BackgroundProperty, "Raise1");
        _detail.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        _detail.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        _detail.Children.Add(left);
        Grid.SetColumn(_adviceBox, 1);
        _detail.Children.Add(_adviceBox);

        _none.Margin = new Thickness(0, 6, 0, 2);
        _credit.Margin = new Thickness(0, 12, 0, 0);
        Child = new StackPanel { Children = { header, _none, _tiles, _detail, _credit } };
        Refresh();
    }

    private static string Applied => AudioService.PresetOf(AudioService.GamesId)?.Id ?? "";

    /// <summary>Visible seulement dans le thème Jeux. Les jeux installés sont relus à chaque fois, hors du fil d'interface.</summary>
    public async void Refresh()
    {
        bool games = App.Settings.Audio.Active == AudioService.GamesId;
        Visibility = games ? Visibility.Visible : Visibility.Collapsed;
        if (!games) { _drawn = "?"; return; }
        if (_shown != null) Show(_shown, _title);
        if (_reading) return;
        _reading = true;
        try
        {
            var found = await Task.Run(GameSound.Detect);
            string now = string.Join("|", found.Select(f => f.Key + f.Name + f.Preset.Id));
            if (now != _drawn)
            {
                _drawn = now;
                _games = found;
                Tiles();
            }
            if (RevealUnder is { } above) { RevealUnder = null; _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => ScrollMotion.Reveal(this, above)); }
        }
        catch (Exception e) { Log.Error("Jeux du thème sonore", e); }
        finally { _reading = false; }
    }

    private void Tiles()
    {
        _filling = true;
        _tiles.Children.Clear();
        var shown = _games.Take(8).ToList();
        foreach (var g in shown) _tiles.Children.Add(Tile(g));
        _count.Text = _games.Count > 1 ? $"{_games.Count} trouvés" : "1 trouvé";
        _countPill.Visibility = _games.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _none.Visibility = _games.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        _filling = false;
        // D'abord le jeu en cours, puis celui dont le réglage est appliqué, puis le premier de la liste.
        string playing = App.Play.Current;
        int at = Math.Max(shown.FindIndex(g => g.Name == playing), -1);
        if (at < 0) at = shown.FindIndex(g => g.Preset.Id == Applied);
        if (at < 0 && Applied.Length > 0) { var p = GameSound.Find(Applied)!; Show(p, p.Name); return; }
        if (at < 0 && shown.Count > 0) at = 0;
        if (at >= 0) ((RadioButton)_tiles.Children[at]).IsChecked = true;
        else if (_shown == null) _detail.Visibility = _credit.Visibility = Visibility.Collapsed;
    }

    private RadioButton Tile(SoundGame g)
    {
        var name = new TextBlock { Text = g.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170 };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var kind = Dim(g.Preset.General ? "Réglage général" : "Son réglage a été publié", 11);
        kind.SetResourceReference(TextBlock.ForegroundProperty, g.Preset.General ? "TextDim" : "Accent2");
        kind.Margin = new Thickness(0, 2, 0, 0);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 4, 0), Children = { name, kind } };
        var tile = new RadioButton { Style = Res<Style>("MediaCard"), GroupName = "AudioGame", Margin = new Thickness(0, 0, 10, 10), Content = Row(JournalView.Cover(g.Key, 34, 48), texts).Tweak(r => r.Margin = new Thickness(8, 7, 12, 7)) };
        AutomationProperties.SetAutomationId(tile, "GameSound_" + g.Preset.Id);
        AutomationProperties.SetName(tile, g.Name);
        tile.Checked += (_, _) => { if (!_filling) Show(g.Preset, g.Name); };
        return tile;
    }

    private void Show(GamePreset p, string title)
    {
        _shown = p;
        _title = title;
        _filling = true;
        bool tile = false;
        for (int i = 0; i < _tiles.Children.Count; i++) { var r = (RadioButton)_tiles.Children[i]; r.IsChecked = _games[i].Name == title && _games[i].Preset.Id == p.Id; tile |= r.IsChecked == true; }
        _others.SelectedItem = _others.Items.Cast<Choice>().First(c => tile ? c.Preset == null : c.Preset?.Id == p.Id);
        _filling = false;

        bool on = Applied == p.Id;
        _name.Text = title;
        _stateText.Text = on ? "APPLIQUÉ" : p.General ? "RÉGLAGE GÉNÉRAL" : "SUGGÉRÉ";
        _stateText.SetResourceReference(TextBlock.ForegroundProperty, on ? "Good" : p.General ? "TextDim" : "Accent2");
        _state.SetResourceReference(BackgroundProperty, on ? "AccentWash" : "Raise1");
        _about.Text = p.About;
        _curve.SetCurve(EqCurve.Response(new double[10], p.Filters, 120));
        _filters.Children.Clear();
        foreach (var f in p.Filters.OrderBy(f => f.Freq))
        {
            var text = new TextBlock { Text = f.Describe(), FontSize = 11.5 };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            var chip = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(9, 3, 9, 4), Margin = new Thickness(0, 0, 6, 6), Child = text };
            chip.SetResourceReference(BackgroundProperty, "Raise1");
            chip.SetResourceReference(BorderBrushProperty, "Stroke");
            _filters.Children.Add(chip);
        }
        _use.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        _back.Visibility = Applied.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        _advice.Children.Clear();
        if (p.Advice.Length > 0) Advise("Dans le jeu", p.Advice);
        var here = new List<string>();
        if (p.Quiet) here.Add("« Sons faibles » sur « Remontés », en haut de cette page : le guide le conseille aussi");
        if (p.Spatial == "off") here.Add("Son 3D de Windows coupé avec ce réglage : le jeu place déjà les sons, et deux effets superposés brouillent la direction");
        if (here.Count > 0) Advise("Dans AstraHub", here);
        if (p.General) _advice.Children.Add(Label("À savoir").Tweak(t => t.Margin = new Thickness(0, 0, 0, 8)));
        if (p.General) _advice.Children.Add(Dim("AstraHub ne connaît pas de réglage publié pour ce jeu précis. Celui-ci l'a été pour Apex, Valorant, CS2, PUBG et Rainbow Six : essayez-le, et gardez-le seulement s'il vous aide.", 12));
        _credit.Text = $"Valeurs publiées sur Internet par {p.Author}, reprises sans y toucher : AstraHub ajuste seulement le volume général pour que rien ne sature. D'un casque à l'autre, le résultat change un peu.";
        _detail.Visibility = _credit.Visibility = Visibility.Visible;
    }

    private void Advise(string where, IReadOnlyList<string> lines)
    {
        _advice.Children.Add(Label(where).Tweak(t => t.Margin = new Thickness(0, _advice.Children.Count > 0 ? 8 : 0, 0, 7)));
        foreach (string line in lines)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 5, Height = 5, Margin = new Thickness(1, 7, 9, 0), VerticalAlignment = VerticalAlignment.Top };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Accent2");
            DockPanel.SetDock(dot, Dock.Left);
            var text = new TextBlock { Text = line, FontSize = 12.3, TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            _advice.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 0, 6), Children = { dot, text } });
        }
    }

    private async Task UseAsync(string presetId)
    {
        IsEnabled = false;
        try { await _apply(presetId); }
        finally { IsEnabled = true; if (_shown != null) Show(_shown, _title); }
    }
}
