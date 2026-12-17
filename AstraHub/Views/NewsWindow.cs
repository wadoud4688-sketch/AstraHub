using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>Actualités d'un jeu Steam : annonces officielles et notes de mise à jour, les plus récentes d'abord.</summary>
public static class NewsWindow
{
    private static T Res<T>(string key) => (T)Application.Current.FindResource(key);

    public static void Show(Game game)
    {
        var list = new StackPanel();
        var status = new TextBlock { Text = "Lecture des annonces sur Steam…", Foreground = Res<Brush>("TextDim"), TextWrapping = TextWrapping.Wrap };
        list.Children.Add(status);
        var scroll = new ScrollViewer { Content = list, MaxHeight = 540, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 6, 0) };
        var win = Dialogs.Shell("Actualités — " + game.Name, scroll, 600, out var buttons);
        buttons.Children.Add(Dialogs.MakeButton("Toutes les actus sur Steam", "GhostButton", () => Open($"https://store.steampowered.com/news/app/{game.SteamAppId}")));
        buttons.Children.Add(Dialogs.MakeButton("Fermer", "PrimaryButton", win.Close));
        win.Loaded += async (_, _) =>
        {
            try
            {
                var items = await SteamNews.GetAsync(game.SteamAppId);
                list.Children.Clear();
                if (items.Count == 0) { status.Text = "Aucune annonce officielle des développeurs sur Steam pour ce jeu."; list.Children.Add(status); return; }
                foreach (var item in items) list.Children.Add(Card(item));
            }
            catch (Exception ex)
            {
                Log.Error("Actualités Steam : " + game.Name, ex);
                status.Text = "Steam ne répond pas pour l'instant (connexion ?). Réessayez dans un moment.";
            }
        };
        win.ShowDialog();
    }

    private static Border Card(NewsItem item)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        if (item.Patch)
        {
            var badge = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            badge.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
            badge.Child = new TextBlock { Text = "MISE À JOUR", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White };
            head.Children.Add(badge);
        }
        head.Children.Add(new TextBlock { Text = item.When, FontSize = 11.5, Foreground = Res<Brush>("TextDim"), VerticalAlignment = VerticalAlignment.Center, ToolTip = item.Date.ToString("dddd d MMMM yyyy, HH:mm") });
        var body = new StackPanel();
        body.Children.Add(head);
        body.Children.Add(new TextBlock { Text = item.Title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        if (item.Text.Length > 0)
            body.Children.Add(new TextBlock { Text = item.Text, Foreground = Res<Brush>("TextDim"), TextWrapping = TextWrapping.Wrap, LineHeight = 19, MaxHeight = 19 * 4, TextTrimming = TextTrimming.WordEllipsis });
        var link = new TextBlock { Text = "Lire sur Steam  ↗", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0), Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left };
        link.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
        link.MouseLeftButtonUp += (_, _) => Open(item.Url);
        body.Children.Add(link);
        return new Border
        {
            Child = body,
            Padding = new Thickness(16, 13, 16, 13),
            Margin = new Thickness(0, 0, 0, 10),
            CornerRadius = new CornerRadius(12),
            Background = Res<Brush>("Raise1"),
            BorderBrush = Res<Brush>("Stroke"),
            BorderThickness = new Thickness(1),
        };
    }

    /// <summary>Ouvre une actualité dans le navigateur (adresses https seulement).</summary>
    public static void Open(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return;
        // Navigateur ouvert avec les droits normaux, jamais en administrateur (une page web n'a rien à faire avec ces droits).
        try { Admin.OpenInBackground(Admin.Explorer, $"\"{uri.AbsoluteUri}\"", null); }
        catch (Exception ex) { Log.Error("Ouverture d'une actualité Steam", ex); }
    }
}
