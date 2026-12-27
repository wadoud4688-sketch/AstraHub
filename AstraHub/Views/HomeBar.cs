using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using AstraHub.Controls;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>Barre du bas de l'accueil : l'état du PC en cinq cases, en direct. Un clic ouvre le détail dans l'onglet Monitoring.</summary>
internal sealed class HomeBar : Border
{
    public sealed class Cell
    {
        public Button Root { get; }
        private readonly Run _main = new(), _live = new() { FontWeight = FontWeights.Normal };
        private readonly TextBlock _value, _icon;
        private readonly DockPanel _row;

        internal Cell(string glyph, string name, bool first, Action open)
        {
            _live.SetResourceReference(TextElement.ForegroundProperty, "TextDim");
            _value = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Inlines = { _main, _live } };
            _value.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            var icon = _icon = Glyph(glyph, 20).Tweak(t => { t.Margin = new Thickness(0, 0, 14, 0); t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"); });
            DockPanel.SetDock(icon, Dock.Left);
            var row = _row = new DockPanel { Margin = new Thickness(20, 0, 12, 0), Children = { icon, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Label(name), _value } } } };
            var line = new Border { BorderThickness = new Thickness(first ? 0 : 1, 0, 0, 0), Height = 36, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
            line.SetResourceReference(BorderBrushProperty, "Stroke");
            Root = new Button { Template = GameView.GlassTemplate(HorizontalAlignment.Stretch), Cursor = Cursors.Hand, FocusVisualStyle = Res<Style>("GlassKeyboardFocus"),
                Content = new Grid { Children = { line, row } }, ToolTip = "Voir le détail" };
            System.Windows.Automation.AutomationProperties.SetName(Root, name);
            Root.Click += (_, _) => open();
        }

        /// <summary>Petit bouton au bout de la case, à part du clic qui ouvre le détail.</summary>
        internal void Append(FrameworkElement item)
        {
            item.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(item, Dock.Right);
            _row.Children.Insert(1, item);
        }

        /// <summary>Fenêtre étroite : marges réduites, la valeur en direct reste lisible en entier.</summary>
        internal void Tighten(bool tight)
        {
            _icon.Margin = new Thickness(0, 0, tight ? 10 : 14, 0);
            _row.Margin = new Thickness(tight ? 14 : 20, 0, tight ? 4 : 12, 0);
        }

        public void Show(string main, string live = "", string? color = null)
        {
            if (_main.Text != main) _main.Text = main;
            string tail = live.Length > 0 && main.Length > 0 ? "  " + live : live;
            if (_live.Text != tail) _live.Text = tail;
            _value.SetResourceReference(TextBlock.ForegroundProperty, color ?? "Text");
        }
    }

    public Cell Cpu { get; }
    public Cell Gpu { get; }
    public Cell Ram { get; }
    public Cell Power { get; }
    public Cell Disks { get; }

    /// <param name="open">Ouvre l'onglet Monitoring sur une de ses pages.</param>
    public HomeBar(Action<string> open)
    {
        CornerRadius = new CornerRadius(18);
        BorderThickness = new Thickness(1);
        MinHeight = 74;
        SetResourceReference(BackgroundProperty, "Card");
        SetResourceReference(BorderBrushProperty, "Stroke");
        Cpu = new("\uE950", "Processeur", true, () => open("cpu"));
        Gpu = new("\uE7F4", "Carte graphique", false, () => open("gpu"));
        Ram = new("\uE964", "Mémoire", false, () => open("ram"));
        Ram.Append(RamCleanup.HomeButton());
        Power = new("\uE945", "Alimentation", false, () => open("ensemble"));
        Disks = new("\uEDA2", "Stockage", false, () => open("disques"));
        var cells = new UniformGrid { Rows = 1, Margin = new Thickness(0, 4, 0, 4) };
        foreach (var c in new[] { Cpu, Gpu, Ram, Power, Disks }) { c.Root.MinHeight = 62; cells.Children.Add(c.Root); }
        SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            cells.Rows = e.NewSize.Width < 860 ? 2 : 1;
            foreach (var c in new[] { Cpu, Gpu, Ram, Power, Disks }) c.Tighten(e.NewSize.Width < 1250);
        };
        Child = cells;
    }

    /// <summary>« AMD Ryzen 7 7800X3D 8-Core Processor » : « Ryzen 7 7800X3D ».</summary>
    internal static string ShortName(string name)
    {
        string s = Regex.Replace(name, @"\((R|TM|C)\)|[®™]", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+(@.*|CPU\b.*|\d+-Core\b.*|w/.*|with\b.*|Processor\b.*)$", "", RegexOptions.IgnoreCase);
        return Regex.Replace(Regex.Replace(s, @"\s+", " "), @"^\s*(AMD|NVIDIA|Intel)\s+", "", RegexOptions.IgnoreCase).Trim();
    }
}
