using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AstraHub.Core;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>Carte d'un disque : état, température, espace, activité.</summary>
internal sealed class DiskCard
{
    public Border Root { get; }
    public bool Filled { get; private set; }
    private readonly FrameworkElement _owner;
    private readonly TextBlock _name = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _sub, _badgeText = new() { FontSize = 12, FontWeight = FontWeights.SemiBold }, _footer;
    private readonly Border _badge = new() { CornerRadius = new CornerRadius(9), Padding = new Thickness(11, 6, 12, 6), VerticalAlignment = VerticalAlignment.Center };
    private readonly System.Windows.Shapes.Ellipse _badgeDot = new() { Width = 8, Height = 8, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _health, _healthSub, _temp, _tempSub, _space, _spaceSub, _activity, _activitySub;
    private readonly ProgressBar _spaceBar, _activityBar;

    private Style Res(string key) => (Style)_owner.FindResource(key);
    private Brush Color(string key) => (Brush)_owner.FindResource(key);
    private TextBlock Big() => new() { FontSize = 24, FontWeight = FontWeights.SemiBold };
    private TextBlock Small() => new() { Style = Res("Dim"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap };

    /// <summary>Suite de la carte (courbe et latence de la page Stockage).</summary>
    public StackPanel Extra { get; } = new();

    /// <summary>Une carte par disque dans <paramref name="panel"/> ; reconstruites quand un disque est ajouté ou retiré.</summary>
    public static void Sync(FrameworkElement owner, Panel panel, Dictionary<int, DiskCard> cards, IReadOnlyList<DiskInfo> disks, Action<int, DiskCard>? created = null)
    {
        if (cards.Keys.Order().SequenceEqual(disks.Select(d => d.Index).Order())) return;
        panel.Children.Clear();
        cards.Clear();
        foreach (var disk in disks)
        {
            var card = cards[disk.Index] = new DiskCard(owner);
            panel.Children.Add(card.Root);
            created?.Invoke(disk.Index, card);
        }
    }

    public DiskCard(FrameworkElement owner)
    {
        _owner = owner;
        _sub = Small(); _footer = Small();
        _health = Big(); _healthSub = Small(); _temp = Big(); _tempSub = Small();
        _space = Big(); _spaceSub = Small(); _activity = Big(); _activitySub = Small();
        _spaceBar = new ProgressBar { Style = Res("MiniBar"), Margin = new Thickness(0, 6, 0, 6) };
        _activityBar = new ProgressBar { Style = Res("MiniBar"), Margin = new Thickness(0, 6, 0, 6), Foreground = Color("GreenGradient") };

        var icon = new Border
        {
            Width = 46, Height = 46, CornerRadius = new CornerRadius(13), Background = Color("AccentWash"), Margin = new Thickness(0, 0, 14, 0),
            Child = new TextBlock { Text = "", Style = Res("Icon"), FontSize = 20, Foreground = Color("Accent"), HorizontalAlignment = HorizontalAlignment.Center }
        };
        var badgeRow = new StackPanel { Orientation = Orientation.Horizontal };
        badgeRow.Children.Add(_badgeDot);
        badgeRow.Children.Add(_badgeText);
        _badge.Child = badgeRow;
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(_name);
        title.Children.Add(_sub);
        var header = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(_badge, Dock.Right);
        header.Children.Add(icon);
        header.Children.Add(_badge);
        header.Children.Add(title);

        var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(-10, 16, -10, 0) };
        tiles.Children.Add(Tile("DURÉE DE VIE", _health, null, _healthSub));
        tiles.Children.Add(Tile("TEMPÉRATURE", _temp, null, _tempSub));
        tiles.Children.Add(Tile("ESPACE UTILISÉ", _space, _spaceBar, _spaceSub));
        tiles.Children.Add(Tile("ACTIVITÉ", _activity, _activityBar, _activitySub));

        var content = new StackPanel();
        content.Children.Add(header);
        content.Children.Add(tiles);
        _footer.Margin = new Thickness(0, 12, 0, 0);
        content.Children.Add(_footer);
        content.Children.Add(Extra);
        Root = new Border { Style = Res("CardBorder"), Margin = new Thickness(0, 16, 0, 0), Child = content };
    }

    private StackPanel Tile(string label, TextBlock value, ProgressBar? bar, TextBlock sub)
    {
        var p = new StackPanel { Margin = new Thickness(10, 0, 10, 0) };
        p.Children.Add(new TextBlock { Text = label, Style = Res("Label") });
        p.Children.Add(value);
        if (bar != null) p.Children.Add(bar);
        p.Children.Add(sub);
        return p;
    }

    private static string Rate(double bytesPerSecond) => bytesPerSecond < 1024 ? "0 Ko/s" : Fmt.Bytes(bytesPerSecond) + "/s";

    public void Update(DiskInfo disk, DiskMonitor.Activity? activity)
    {
        Filled = true;
        var h = disk.Health;
        _name.Text = disk.Model;
        _sub.Text = $"{(disk.IsSsd ? "SSD" : "Disque dur")} {disk.Bus}  ·  {Fmt.Bytes(disk.Size)}" + (disk.Volumes.Count > 0 ? "  ·  " + string.Join(" ", disk.Volumes.Select(v => v.Letter)) : "");

        // État
        string key = h.Level switch { 0 => "Good", 1 => "Warn", 2 => "Bad", _ => "TextDim" };
        var tone = Color(key);
        _badgeText.Text = "État : " + h.Status;
        _badgeText.Foreground = tone;
        _badgeDot.Fill = tone;
        _badge.Background = new SolidColorBrush(((SolidColorBrush)tone).Color) { Opacity = 0.13 };
        _badge.ToolTip = h.Detail;

        _health.Text = h.LifePercent is int life ? life + " %" : "—";
        _health.Foreground = h.LifePercent is int l2 ? Color(l2 <= 10 ? "Bad" : l2 <= 20 ? "Warn" : "Text") : Color("TextDim");
        _healthSub.Text = h.LifePercent != null ? "restante, d'après l'usure mesurée par le disque" : h.Detail;

        _temp.Text = h.TemperatureC is int t ? t + " °C" : "—";
        _temp.Foreground = h.TemperatureC is int t2 ? Color(t2 >= 80 ? "Bad" : t2 >= 70 ? "Warn" : "Text") : Color("TextDim");
        _tempSub.Text = h.TemperatureC is int t3 ? (t3 >= 80 ? "trop chaud : le disque va ralentir" : t3 >= 70 ? "chaud" : "normale") : "non fournie par ce disque";

        // Espace : le volume le plus rempli donne le chiffre, le détail liste tous les volumes.
        if (disk.Volumes.Count == 0)
        {
            _space.Text = "—"; _spaceBar.Value = 0; _spaceSub.Text = "aucun volume avec lettre de lecteur";
        }
        else
        {
            var fullest = disk.Volumes.OrderByDescending(v => v.UsedPercent).First();
            _space.Text = $"{fullest.UsedPercent:0} %";
            _space.Foreground = Color(fullest.UsedPercent >= 95 ? "Bad" : fullest.UsedPercent >= 90 ? "Warn" : "Text");
            _spaceBar.Value = fullest.UsedPercent;
            _spaceBar.Foreground = Color(fullest.UsedPercent >= 95 ? "Bad" : fullest.UsedPercent >= 90 ? "Warn" : "AccentGradient");
            _spaceSub.Text = string.Join("\n", disk.Volumes.Select(v => $"{v.Letter}  {Fmt.Bytes(v.Used)} sur {Fmt.Bytes(v.Total)} · {Fmt.Bytes(v.Free)} libres"));
        }

        // Activité
        if (activity == null)
        {
            _activity.Text = "—"; _activityBar.Value = 0; _activitySub.Text = "mesure en cours…";
        }
        else
        {
            _activity.Text = $"{activity.ActivePercent:0} %";
            _activityBar.Value = activity.ActivePercent;
            _activitySub.Text = $"lecture {Rate(activity.ReadPerSec)}\nécriture {Rate(activity.WritePerSec)}";
        }

        var facts = new List<string>();
        if (h.PowerOnHours is long hours) facts.Add($"allumé {hours:N0} h");
        if (h.WrittenTB is double tb) facts.Add(tb >= 1 ? $"{tb:0.0} To écrits" : $"{tb * 1000:0} Go écrits");
        if (h.MediaErrors is long errors) facts.Add(errors == 0 ? "aucune erreur de données" : Fmt.Agree(errors, $"{errors} erreur(s) de données"));
        if (h.SparePercent is int spare) facts.Add($"réserve de blocs {spare} %");
        if (h.Level > 0) facts.Insert(0, h.Detail);
        _footer.Text = facts.Count == 0 ? h.Detail : char.ToUpper(facts[0][0]) + string.Join("  ·  ", facts)[1..] + (h.Source.Length > 0 ? $"  —  {h.Source}" : "");
    }
}
