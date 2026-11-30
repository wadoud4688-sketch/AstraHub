using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AstraHub.Views;

/// <summary>
/// Onglet Bibliothèque : jeux, sauvegardes et journal sous un même onglet. Une nouvelle fonction liée aux jeux s'ajoute
/// ici comme une vue de plus, sans allonger le menu.
/// </summary>
public sealed class LibraryHubView : UserControl
{
    private readonly Dictionary<string, UserControl> _views = new();
    private readonly ContentControl _host = new() { Focusable = false };
    private readonly Dictionary<string, RadioButton> _tabs = new();
    private static string _last = "jeux";

    public LibraryHubView()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (key, icon, text) in new[] { ("jeux", "", "Jeux"), ("sauvegardes", "", "Sauvegardes"), ("journal", "", "Journal") })
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock { Text = icon, Style = (Style)FindResource("Icon"), FontSize = 12, Margin = new Thickness(0, 0, 7, 0) });
            content.Children.Add(new TextBlock { Text = text });
            var tab = new RadioButton { Style = (Style)FindResource("Chip"), GroupName = "LibraryHub", Content = content, Margin = new Thickness(_tabs.Count == 0 ? 0 : 2, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(tab, text);
            tab.Checked += (_, _) => Show(key);
            _tabs[key] = tab;
            bar.Children.Add(tab);
        }
        var box = new Border { CornerRadius = new CornerRadius(11), Padding = new Thickness(3), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16), Child = bar };
        box.SetResourceReference(Border.BackgroundProperty, "Raise0");
        box.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        var root = new DockPanel();
        DockPanel.SetDock(box, Dock.Top);
        root.Children.Add(box);
        root.Children.Add(_host);
        Content = root;
        _tabs[_last].IsChecked = true;
    }

    public void Open(string key) { if (_tabs.TryGetValue(key, out var tab)) tab.IsChecked = true; }

    private void Show(string key)
    {
        _last = key;
        if (!_views.TryGetValue(key, out var view))
            _views[key] = view = key switch { "sauvegardes" => new SavesView(), "journal" => new JournalView(), _ => new LibraryView() };
        _host.Content = view;
        _host.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
    }
}
