using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AstraHub.Controls;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>
/// Fenêtre de mise à jour. Manuelle : la nouvelle version et ses nouveautés, « Mettre à jour », « Plus tard » ou « Ignorer
/// cette version ». Automatique : AstraHub annonce qu'il se met à jour, télécharge, puis se ferme et se rouvre.
/// </summary>
public static class UpdatePrompt
{
    private static Window? _open;
    private static UpdateInfo? _pending;
    private static bool _pendingAuto;
    internal static bool IsOpen => _open != null;

    /// <summary>Fenêtre principale cachée (zone de notification) : notification, et la fenêtre attend son retour.</summary>
    public static void Show(UpdateInfo info, bool auto)
    {
        var shell = App.Shell;
        if (shell is { Opening: true }) { (_pending, _pendingAuto) = (info, auto); return; }   // proposée juste après l'animation d'ouverture
        if (shell == null || !shell.IsVisible || shell.WindowState == WindowState.Minimized)
        {
            // Une seule notification par version : AstraHub caché des jours entiers la répétait à chaque recherche (toutes les 6 h).
            bool told = _pending?.Label == info.Label && _pendingAuto == auto;
            _pending = info;
            _pendingAuto = auto;
            if (told) return;
            App.Tray.Notify($"AstraHub {info.Label} est disponible", auto ? "Elle s'installera à la réouverture d'AstraHub." : "Ouvrez AstraHub pour mettre à jour.");
            return;
        }
        Open(info, auto);
    }

    /// <summary>La fenêtre principale réapparaît : mise à jour en attente proposée.</summary>
    public static void ShowPending()
    {
        if (_pending == null || App.Shell is not { IsVisible: true, Opening: false }) return;
        var info = _pending;
        _pending = null;
        Open(info, _pendingAuto);
    }

    private static T Res<T>(string key) => (T)Application.Current.FindResource(key);

    private static void Open(UpdateInfo info, bool auto)
    {
        if (_open != null) { _open.Activate(); return; }
        // Largeur intérieure de la fenêtre : celle passée à Dialogs.Shell moins ses marges (48) ; le contenu s'y plie.
        var content = new StackPanel();

        // En-tête : tuile allumée, version et taille
        var tile = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(15), Background = Res<Brush>("AccentGradient"), Effect = Res<System.Windows.Media.Effects.Effect>("AccentGlow"), RenderTransformOrigin = new Point(0.5, 0.5),
            Child = new TextBlock { Text = "", FontFamily = Res<FontFamily>("IconFont"), FontSize = 24, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        var bob = new TranslateTransform();
        tile.Child.RenderTransform = bob;
        tile.Unloaded += (_, _) => bob.Loop(TranslateTransform.YProperty, null);
        bob.Loop(TranslateTransform.YProperty, new DoubleAnimation(-2, 3, TimeSpan.FromSeconds(0.9)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(tile, Dock.Left);
        head.Children.Add(tile);
        var lines = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        lines.Children.Add(new TextBlock { Text = auto ? $"AstraHub se met à jour vers la {info.Label}" : $"AstraHub {info.Label} est disponible", FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        lines.Children.Add(new TextBlock { Text = $"Vous avez la {App.VersionLabel} · {Core.Fmt.Bytes(info.Size)} à télécharger", Foreground = Res<Brush>("TextDim"), Margin = new Thickness(0, 3, 0, 0) });
        head.Children.Add(lines);
        content.Children.Add(head);

        // Nouveautés (notes de la release, sans la mise en forme Markdown)
        string notes = Regex.Replace(info.Notes.Replace("\r", ""), @"\*\*(.+?)\*\*", "$1");
        // Les lignes du README sont coupées à la main : une ligne qui continue la précédente lui est recollée.
        notes = Regex.Replace(notes, @"\n[ \t]{2,}(?!-)", " ");
        notes = Regex.Replace(notes, @"(?m)^\s*-\s+", "•  ").Trim();
        notes = Regex.Replace(notes, @"\n(?=•)", "\n\n");
        if (notes.Length > 0)
        {
            content.Children.Add(new TextBlock { Text = "NOUVEAUTÉS", Style = Res<Style>("Label") });
            content.Children.Add(new Border
            {
                Background = Res<Brush>("CardAlt"), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 10),
                Child = new ScrollViewer { MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 6, 0),
                    Content = new TextBlock { Text = notes, TextWrapping = TextWrapping.Wrap, LineHeight = 19, FontSize = 12.5 } },
            });
        }

        // Progression
        var bar = new ProgressBar { Style = Res<Style>("MiniBar"), Maximum = 1, Height = 6 };
        var percent = new TextBlock { Foreground = Res<Brush>("TextDim"), FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
        var progressBox = new StackPanel { Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed, Children = { bar, percent } };
        content.Children.Add(progressBox);

        var win = Dialogs.Shell("Mise à jour", content, 600, out var buttons);
        _open = win;
        var cancel = new CancellationTokenSource();
        win.Closed += (_, _) => { _open = null; cancel.Cancel(); };

        async Task Run()
        {
            buttons.Children.Clear();
            var stop = Dialogs.MakeButton("Annuler", "GhostButton", () => win.Close());
            buttons.Children.Add(stop);
            progressBox.Visibility = Visibility.Visible;
            percent.Text = "Téléchargement…";
            var progress = new Progress<double>(p => { bar.Value = p; percent.Text = $"Téléchargement… {p:P0}"; });
            string? setup = await App.Updates.DownloadAsync(info, progress, cancel.Token);
            if (cancel.IsCancellationRequested) return;
            if (setup == null)
            {
                percent.Text = App.Updates.Status;
                percent.Foreground = Res<Brush>("Bad");
                buttons.Children.Clear();
                buttons.Children.Add(Dialogs.MakeButton("Fermer", "GhostButton", () => win.Close()));
                buttons.Children.Add(Dialogs.MakeButton("Réessayer", "PrimaryButton", () => _ = Run()));
                return;
            }
            bar.Value = 1;
            percent.Text = "Vérifié. AstraHub va se fermer, s'installer et se rouvrir…";
            stop.IsEnabled = false;
            await Task.Delay(1500);
            if (!UpdateService.Install(setup)) { percent.Text = "Lancement de l'installation impossible."; percent.Foreground = Res<Brush>("Bad"); stop.IsEnabled = true; }
        }

        if (auto) _ = Run();
        else
        {
            buttons.Children.Add(Dialogs.MakeButton("Ignorer cette version", "GhostButton", () =>
            {
                App.Settings.Updates.Skipped = info.Label;
                App.SaveSettings();
                win.Close();
            }));
            buttons.Children.Add(Dialogs.MakeButton("Plus tard", "GhostButton", () => win.Close()));
            buttons.Children.Add(Dialogs.MakeButton("Mettre à jour", "PrimaryButton", () => _ = Run()));
        }
        win.Show();
        tile.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300)));
    }

    /// <summary>Nouvelle version trouvée : proposée, ou installée d'office (jamais pendant une partie).</summary>
    public static async void OnFound(UpdateInfo info)
    {
        try
        {
            bool auto = App.Settings.Updates.Auto;
            if (auto)
                while (UpdateService.Playing) await Task.Delay(TimeSpan.FromMinutes(1));
            App.Current?.Dispatcher.BeginInvoke(() => Show(info, auto));
        }
        catch (Exception e) { Core.Log.Error("Mise à jour trouvée", e); }
    }
}
