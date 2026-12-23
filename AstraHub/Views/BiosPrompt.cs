using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>
/// Annonce d'un nouveau BIOS : la version du PC, la nouvelle, et un bouton vers la page du fabricant. AstraHub n'est pas
/// au premier plan : une notification de Windows, dont le clic ouvre la même page. Jamais pendant une partie ni par-dessus le mode canapé.
/// </summary>
public static class BiosPrompt
{
    private static Window? _open;
    private static (PartUpdate Update, PcSheet Sheet)? _pending;

    public static void OnFound(PartUpdate update, PcSheet sheet) => App.Current?.Dispatcher.BeginInvoke(() =>
    {
        _pending = (update, sheet);
        if (CouchWindow.Instance != null || UpdateService.Playing) return;   // annoncé au retour dans AstraHub
        if (App.Shell is { IsActive: true }) { ShowPending(); return; }
        // AstraHub caché ou derrière un autre programme : une notification, jamais une fenêtre qui prendrait le clavier.
        var o = App.Settings.Bios;
        o.Told = update.Version;
        o.Remind = DateTime.Now.AddDays(2);
        App.SaveSettings();
        string maker = PartUpdates.BiosPage(sheet.Board)?.Maker ?? "votre fabricant";
        App.Tray.Notify("Nouveau BIOS pour votre carte mère", $"{sheet.Board} : {update.Version} du {update.When}. Cliquez pour ouvrir la page de {maker}.", click: () => { _pending = null; Visit(update); });
    });

    /// <summary>AstraHub revient à l'écran : l'annonce en attente s'affiche, une seule fenêtre à la fois.</summary>
    public static void ShowPending()
    {
        if (_pending is not { } p || _open != null || UpdatePrompt.IsOpen || UpdateService.Playing || CouchWindow.Instance != null
            || App.Shell is not { IsVisible: true, Opening: false } shell || shell.WindowState == WindowState.Minimized) return;
        _pending = null;
        var o = App.Settings.Bios;
        (o.Told, o.Remind) = (p.Update.Version, DateTime.Now.AddDays(7));   // fermer la fenêtre vaut « Plus tard »
        App.SaveSettings();
        _open = Build(p.Update, p.Sheet);
        _open.Closed += (_, _) => _open = null;
        _open.Show();
    }

    private static void Skip(PartUpdate update) { App.Settings.Bios.Skipped = update.Version; App.SaveSettings(); }
    /// <summary>La page est ouverte : cette version n'est plus annoncée, elle reste en vert dans Monitoring.</summary>
    private static void Visit(PartUpdate update) { Skip(update); Admin.OpenInBackground(update.Url, null, null); }

    private static T Res<T>(string key) => (T)Application.Current.FindResource(key);

    internal static Window Build(PartUpdate update, PcSheet sheet)
    {
        string maker = PartUpdates.BiosPage(sheet.Board)?.Maker ?? "votre fabricant", of = maker[0] is 'A' ? "d'" + maker : "de " + maker;
        var content = new StackPanel();
        var tile = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(15), Background = Res<Brush>("AccentGradient"),
            Child = new TextBlock { Text = "\uE9F5", FontFamily = Res<FontFamily>("IconFont"), FontSize = 24, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(tile, Dock.Left);
        head.Children.Add(tile);
        head.Children.Add(new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children =
        {
            new TextBlock { Text = $"{maker} a publié un nouveau BIOS", FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = sheet.Board, Foreground = Res<Brush>("TextDim"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) },
        } });
        content.Children.Add(head);

        FrameworkElement Line(string label, string version, string day, string color)
        {
            var name = new TextBlock { Text = label, Foreground = Res<Brush>("TextDim"), Width = 110 };
            var date = new TextBlock { Text = day.Length > 0 ? "du " + day : "", Foreground = Res<Brush>("TextDim") };
            DockPanel.SetDock(name, Dock.Left);
            DockPanel.SetDock(date, Dock.Right);
            return new DockPanel { Margin = new Thickness(0, 4, 0, 4), Children = { name, date, new TextBlock { Text = version, FontWeight = FontWeights.SemiBold, Foreground = Res<Brush>(color) } } };
        }
        content.Children.Add(new Border { Background = Res<Brush>("CardAlt"), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 10, 16, 10), Child = new StackPanel { Children =
        {
            Line("Votre BIOS", sheet.Bios, sheet.BiosDate is { } built ? $"{built:dd/MM/yyyy}" : "", "Text"),
            Line("Nouveau", update.Version, update.When, "Good"),
        } } });
        content.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 16, 0, 0),
            Text = $"AstraHub vous emmène sur la page {of}, l'installation reste entre vos mains. Suivez les instructions du fabricant et ne coupez jamais le PC pendant l'opération. Si tout fonctionne bien, rien ne presse." });
        if (update.By.Length > 0)
            content.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Res<Brush>("TextDim"), Margin = new Thickness(0, 10, 0, 0),
                Text = $"Sortie repérée par {update.By}, un site indépendant : vérifiez la version sur la page {of}." });

        var win = Dialogs.Shell("Nouveau BIOS", content, 560, out var buttons);
        buttons.Children.Add(Dialogs.MakeButton("Ignorer cette version", "GhostButton", () => { Skip(update); win.Close(); }));
        buttons.Children.Add(Dialogs.MakeButton("Plus tard", "GhostButton", () => win.Close()));
        buttons.Children.Add(Dialogs.MakeButton($"Ouvrir le site {of}", "PrimaryButton", () => { Visit(update); win.Close(); }));
        return win;
    }
}
