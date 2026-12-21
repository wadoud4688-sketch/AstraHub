using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AstraHub.Controls;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

public partial class GameSpotlight : UserControl
{
    internal Action<Game>? Open;
    internal Action<int>? Step;
    internal Func<Game, string>? Counter;
    internal Game? Selected { get; private set; }
    private int _version;
    private (string Cover, string Scene, bool Colors) _input;

    public GameSpotlight()
    {
        InitializeComponent();
        Stage.SizeChanged += (_, _) => GameView.ClipRounded(Stage, 18);
        Prev.Click += (_, _) => Step?.Invoke(-1);
        Next.Click += (_, _) => Step?.Invoke(1);
        Play.Click += async (_, _) =>
        {
            if (Selected is not { IsRunning: false } game) return;
            Play.IsEnabled = false;
            try { await App.Launcher.LaunchAsync(game); }
            finally { Play.ClearValue(IsEnabledProperty); }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (System.Windows.Input.Key.Left or System.Windows.Input.Key.Right) ||
                System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.None) return;
            Step?.Invoke(e.Key == System.Windows.Input.Key.Left ? -1 : 1);
            e.Handled = true;
        };
        Details.Click += (_, _) => { if (Selected != null) Open?.Invoke(Selected); };
    }

    internal void Clear()
    {
        _version++;
        Selected = null;
        Play.DataContext = null;
        Scene.BeginAnimation(OpacityProperty, null);
        Scene.Source = null;
        Poster.Background = null;
        Visibility = Visibility.Collapsed;
    }

    internal void Select(Game game) => _ = SelectAsync(game);

    internal async Task SelectAsync(Game game)
    {
        string cover = game.CoverIsIcon ? "" : game.CoverPath;
        string panorama = game.Panorama;
        bool colors = App.Settings.Couch.GameColors && !SystemParameters.HighContrast;
        Played.Text = new PlayedText().Convert(game, typeof(string), null!, System.Globalization.CultureInfo.CurrentCulture)?.ToString();
        Title.Text = game.Name;
        Title.ToolTip = game.Name;
        Position.Text = Counter?.Invoke(game) ?? "";
        Play.DataContext = game;
        Platform.Text = game.SourceLabel.ToUpperInvariant();
        if (game == Selected && _input == (cover, panorama, colors)) return;
        Selected = game;
        _input = (cover, panorama, colors);
        Visibility = Visibility.Visible;
        int version = ++_version;
        Scene.Source = null;
        Poster.Background = null;
        Poster.Visibility = Visibility.Collapsed;
        Atmosphere.SetResourceReference(Border.BackgroundProperty, "HeroGradient");
        Dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Accent2");
        // Traverser rapidement une rangée ne doit pas décoder chaque panorama.
        await Task.Delay(95);
        if (version != _version) return;
        try
        {
            bool steam = game.Source == GameSource.Steam;
            string id = game.SteamAppId, steamPath = App.Settings.SteamPath;
            var (poster, scene, tint) = await Task.Run(() =>
            {
                var art = CoverArt.Load(cover, 240);
                var wide = GameView.PanoramaImage(panorama);
                if (wide == null && steam && SteamScanner.FindSteamPath(steamPath) is { } folder &&
                    SteamScanner.FindLocalArt(folder, id, "library_hero") is string file)
                    wide = GameView.Load(file, 1200);
                var tone = colors && art != null ? CoverArt.TintOf(art) : null;
                // Une jaquette monochrome ne doit pas masquer les couleurs du décor.
                if (colors && tone == null && wide != null) tone = CoverArt.TintOf(wide);
                if (colors && tone == null && art != null) tone = CoverArt.TintOf(art, allowMuted: true);
                return (art, wide, tone);
            });
            if (version != _version) return;
            if (tint is { } palette)
            {
                Atmosphere.Background = new LinearGradientBrush(palette.Second, palette.Main, 16);
                Dot.Fill = new SolidColorBrush(palette.Main);
            }
            if (poster != null)
            {
                Poster.Background = new ImageBrush(poster) { Stretch = Stretch.UniformToFill };
                Poster.Visibility = Visibility.Visible;
            }
            Scene.Source = scene;
            Scene.BeginAnimation(OpacityProperty, scene != null && PopupMotion.Enabled && IsVisible
                ? new DoubleAnimation(0, .86, TimeSpan.FromMilliseconds(200)) { FillBehavior = FillBehavior.Stop } : null);
        }
        catch (Exception ex) { Core.Log.Error("Décor de la bibliothèque", ex); }
    }
}
