using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Esthétique : l'apparence de Windows. Première partie : la barre des tâches (normale, transparente ou floue), sa
/// teinte, et le moment où l'effet s'applique. Chaque choix agit tout de suite et s'annule avec « Normale ».
/// </summary>
public sealed class LooksView : UserControl
{
    private static readonly (string Look, string Icon, string Name, string Text)[] Looks =
    {
        (TaskbarLook.Normal, "\uE777", "Normale", "La barre de Windows, sans aucun changement."),
        (TaskbarLook.Clear, "\uE7B3", "Transparente", "Le fond disparaît : seules les icônes restent sur votre fond d'écran."),
        (TaskbarLook.Blur, "\uE706", "Floue", "Effet verre dépoli : le fond d'écran se devine derrière la barre."),
    };

    private static readonly (string Color, string Name)[] Tints =
    {
        ("#000000", "Noir"), ("#FFFFFF", "Blanc"), ("#7C3AED", "Violet"), ("#2563EB", "Bleu"),
        ("#0891B2", "Turquoise"), ("#059669", "Vert"), ("#EA580C", "Orange"), ("#DB2777", "Rose"),
    };

    private readonly MediaHero _hero = new("Barre des tâches");
    private readonly Dictionary<string, RadioButton> _cards = new();
    private readonly Dictionary<string, RadioButton> _tints = new();
    private readonly Dictionary<string, Border> _bars = new();
    private readonly Slider _tint = new() { Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10, TickFrequency = 5, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _tintText = new() { Width = 50, TextAlignment = TextAlignment.Right, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = Dim("", 11.5);
    private readonly Border _rival, _tintCard;
    private readonly DispatcherTimer _apply = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private bool _loading;

    private static Models.TaskbarOptions Opt => App.Settings.Taskbar;

    public LooksView()
    {
        _hero.MinHeight = 150;
        _hero.ShowRight(false);

        var rivalText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12,
            Text = "TranslucentTB est ouvert : il repeint la même barre qu'AstraHub, et les deux se contredisent. Quittez-le depuis son icône, à côté de l'heure, pour voir l'effet d'AstraHub." };
        rivalText.SetResourceReference(TextBlock.ForegroundProperty, "WarnText");
        _rival = new Border { Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(14, 11, 14, 11), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = rivalText };
        _rival.SetResourceReference(Border.BackgroundProperty, "WarnWash");
        _rival.SetResourceReference(Border.BorderBrushProperty, "WarnLine");

        var looks = new UniformGrid { Rows = 1, Columns = Looks.Length, Margin = new Thickness(0, 14, -12, 14) };
        foreach (var look in Looks) looks.Children.Add(LookCard(look.Look, look.Icon, look.Name, look.Text));

        // ── Teinte ──
        var colors = new WrapPanel { Margin = new Thickness(0, 6, 0, 8) };
        foreach (var (color, name) in Tints) colors.Children.Add(TintChip(color, name));
        _tintText.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        AutomationProperties.SetAutomationId(_tint, "TaskbarTint");
        AutomationProperties.SetName(_tint, "Force de la teinte");
        _tint.ValueChanged += (_, e) =>
        {
            _tintText.Text = $"{e.NewValue:0} %";
            if (_loading) return;
            Opt.Tint = (int)Math.Round(e.NewValue);
            ShowPreview();
            _apply.Stop();
            _apply.Start();
        };
        _apply.Tick += (_, _) => { _apply.Stop(); Save(); };
        var force = new TextBlock { Text = "Force", Width = 60, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(force, Dock.Left);
        DockPanel.SetDock(_tintText, Dock.Right);
        var tintBody = new StackPanel { Children = { colors, new DockPanel { Children = { force, _tintText, _tint } }, Dim("À 0 %, aucune couleur n'est ajoutée.", 11).Tweak(t => t.Margin = new Thickness(0, 6, 0, 0)) } };
        _tintCard = Card(Header("Teinte", null), tintBody, new Thickness(0, 0, 12, 0));

        // ── Moment ──
        var desktop = new Option("\uE740", "Barre normale quand une fenêtre est agrandie", null,
            "Dès qu'une fenêtre est agrandie sur l'écran principal, la barre reprend son fond de Windows. L'effet revient quand le bureau est visible. Demande qu'AstraHub soit ouvert.",
            () => Opt.OnlyOnDesktop, v => Opt.OnlyOnDesktop = v);
        var keep = new Option("\uE72E", "Garder l'effet quand AstraHub est fermé", null,
            "L'effet reste en place après avoir quitté AstraHub. Il s'en va si l'Explorateur ou le PC redémarre, et revient à l'ouverture d'AstraHub.",
            () => Opt.KeepAfterExit, v => Opt.KeepAfterExit = v);
        desktop.Changed += () => _ = App.Taskbar.ApplyAsync();
        var options = Card(Header("Quand", null), Options(new UIElement[] { desktop.Root, keep.Root }, 1), new Thickness(0));

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(options, 1);
        row.Children.Add(_tintCard);
        row.Children.Add(options);

        _status.Margin = new Thickness(2, 12, 0, 0);
        var note = Dim("Sous Windows 11, le fond de la barre est dessiné par l'Explorateur : AstraHub y charge un petit module maison qui ne change que ce fond. Aucun fichier de Windows ni registre n'est modifié. Après une grosse mise à jour de Windows, l'effet peut cesser de marcher jusqu'à une mise à jour d'AstraHub.", 11);
        note.Margin = new Thickness(2, 6, 0, 12);

        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
            Content = new StackPanel { Margin = new Thickness(0, 0, 10, 16), Children = { _hero, _rival, looks, row, _status, note } } };

        Load();
        Loaded += (_, _) => { App.Taskbar.Changed += OnChanged; Load(); };
        Unloaded += (_, _) => App.Taskbar.Changed -= OnChanged;
    }

    private void OnChanged() => Dispatcher.BeginInvoke(Load);

    private RadioButton LookCard(string look, string icon, string title, string text)
    {
        var glyph = Glyph(icon, 17);
        glyph.Foreground = Brushes.White;
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Child = glyph, Margin = new Thickness(0, 0, 10, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
        var name = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        DockPanel.SetDock(tile, Dock.Left);

        // Petit bureau : fond coloré, et la barre telle qu'elle sera.
        var icons = Row();
        icons.HorizontalAlignment = HorizontalAlignment.Center;
        icons.VerticalAlignment = VerticalAlignment.Center;
        for (int i = 0; i < 5; i++) icons.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2.5), Background = Brushes.White, Margin = new Thickness(3, 0, 3, 0) });
        var bar = _bars[look] = new Border { Height = 18, VerticalAlignment = VerticalAlignment.Bottom };
        icons.Height = 18;
        icons.VerticalAlignment = VerticalAlignment.Bottom;
        var desk = new Grid { Height = 74, Margin = new Thickness(0, 10, 0, 8), ClipToBounds = true, Children = {
            new Border { Background = new LinearGradientBrush(Color.FromRgb(0x4C, 0x1D, 0x95), Color.FromRgb(0x0E, 0x74, 0x90), 20) }, bar, icons } };
        var about = Dim(text, 11.5);
        about.MinHeight = 32;

        var card = new RadioButton { Style = Res<Style>("MediaCard"), GroupName = "TaskbarLook",
            Content = new StackPanel { Margin = new Thickness(12, 12, 12, 10), Children = { new DockPanel { Children = { tile, name } }, desk, about } } };
        AutomationProperties.SetAutomationId(card, "TaskbarLook_" + look);
        AutomationProperties.SetName(card, title);
        card.Checked += (_, _) =>
        {
            name.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            if (_loading) return;
            Opt.Look = look;
            Save();
            Load();
        };
        card.Unchecked += (_, _) => name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        return _cards[look] = card;
    }

    private RadioButton TintChip(string color, string name)
    {
        var dot = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)) };
        dot.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        var chip = new RadioButton { Style = Res<Style>("Chip"), GroupName = "TaskbarTint", Content = dot, ToolTip = name, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 4, 4) };
        AutomationProperties.SetName(chip, name);
        chip.Checked += (_, _) =>
        {
            if (_loading) return;
            Opt.Color = color;
            // Une couleur choisie à 0 % ne se verrait pas.
            if (Opt.Tint == 0) Opt.Tint = 30;
            Save();
            Load();
        };
        return _tints[color] = chip;
    }

    private static void Save()
    {
        App.SaveSettings();
        _ = App.Taskbar.ApplyAsync();
    }

    private void Load()
    {
        _loading = true;
        var look = Looks.FirstOrDefault(l => l.Look == Opt.Look, Looks[0]);
        _cards[look.Look].IsChecked = true;
        foreach (var (color, chip) in _tints) chip.IsChecked = string.Equals(color, Opt.Color, StringComparison.OrdinalIgnoreCase);
        _tint.Value = Opt.Tint;
        _tintText.Text = $"{Opt.Tint} %";
        _hero.Title.Text = look.Name;
        _hero.Desc.Text = look.Text;
        bool on = look.Look != TaskbarLook.Normal;
        _tintCard.IsEnabled = on;
        _tintCard.Opacity = on ? 1 : 0.5;
        _rival.Visibility = TaskbarLook.RivalRunning ? Visibility.Visible : Visibility.Collapsed;
        _status.Text = App.Taskbar.Status;
        _status.SetResourceReference(TextBlock.ForegroundProperty, App.Taskbar.Failed ? "WarnText" : "TextDim");
        _status.Visibility = App.Taskbar.Status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowPreview();
        _loading = false;
    }

    private void ShowPreview()
    {
        uint c = TaskbarLook.Color(Opt);
        Color tint = Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
        _bars[TaskbarLook.Normal].Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
        _bars[TaskbarLook.Clear].Background = new SolidColorBrush(tint);
        // Le dépoli n'est pas calculé ici : un voile clair le représente sous la teinte.
        var veil = new DrawingGroup();
        veil.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)), null, new RectangleGeometry(new Rect(0, 0, 1, 1))));
        veil.Children.Add(new GeometryDrawing(new SolidColorBrush(tint), null, new RectangleGeometry(new Rect(0, 0, 1, 1))));
        _bars[TaskbarLook.Blur].Background = new DrawingBrush(veil);
    }
}
