using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using AstraHubMac.Services;
using AstraHubMac.Ui;

namespace AstraHubMac;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        AppPaths.Ensure();
        if (args.Contains("--diagnostic")) return Diagnostic.Run();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}

/// <summary>Application : services, fenêtre, icône de la barre des menus (profil d'image et modes gardés fenêtre fermée).</summary>
public class App : Application
{
    public static AppSettings Settings { get; private set; } = new();
    public static MacSystem Sys { get; } = new();
    public static MacJournal Journal { get; } = new();
    public static List<Game> Games { get; private set; } = new();
    public static bool Scanning { get; private set; }
    public static event Action? LibraryChanged;
    private static MainWindow? _window;
    private static Border? _toast;
    private static string SettingsFile => AppPaths.Settings;

    public override void Initialize()
    {
        Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public static void SaveSettings() => Store.Save(SettingsFile, Settings);

    public override void OnFrameworkInitializationCompleted()
    {
        Settings = Store.Load<AppSettings>(SettingsFile);
        Kit.ApplyTheme(Settings.Theme);
        MacModes.Load();
        string? resumed = MacModes.Resume();
        Sys.Start();
        Journal.Games = () => Games;
        Journal.Start();
        _ = ScanLibraryAsync();
        if (MacModes.State.Picture != "defaut") MacModes.ApplyPicture(MacModes.State.Picture);
        DispatcherTimer.Run(() => { MacModes.KeepPicture(); return true; }, TimeSpan.FromSeconds(20));

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _window = new MainWindow();
            // Fermer la fenêtre la cache : AstraHub reste dans la barre des menus (profil d'image, modes, journal).
            _window.Closing += (_, e) => { if (!_quitting) { e.Cancel = true; _window.Hide(); } };
            desktop.MainWindow = _window;
            ApplyIcon();
            _window.Show();
            SetupTray(desktop);
            if (resumed != null) DispatcherTimer.RunOnce(() => Toast(resumed), TimeSpan.FromSeconds(2));
            if (Settings.AutoUpdate) _ = AutoUpdateAsync();
            // Essais : « --capture dossier » enregistre chaque page en image puis quitte.
            int capture = Array.IndexOf(desktop.Args ?? Array.Empty<string>(), "--capture");
            if (capture >= 0 && desktop.Args!.Length > capture + 1) _ = CaptureAsync(desktop.Args[capture + 1], desktop);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static bool _quitting;

    private void SetupTray(IClassicDesktopStyleApplicationLifetime desktop)
    {
        try
        {
            var open = new NativeMenuItem("Ouvrir AstraHub");
            open.Click += (_, _) => { _window?.Show(); _window?.Activate(); };
            var quit = new NativeMenuItem("Quitter AstraHub");
            quit.Click += (_, _) => { _quitting = true; Sys.Dispose(); Journal.Dispose(); desktop.Shutdown(); };
            var icon = new TrayIcon { ToolTipText = "AstraHub", Menu = new NativeMenu { open, new NativeMenuItemSeparator(), quit } };
            var uri = new Uri("avares://AstraHub/Assets/tray.png");
            if (Avalonia.Platform.AssetLoader.Exists(uri)) icon.Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(uri));
            TrayIcon.SetIcons(this, new TrayIcons { icon });
        }
        catch (Exception e) { Log.Error("Barre des menus", e); }
    }

    /// <summary>Change le thème : couleurs de toute l'interface et logo du Dock, tout de suite.</summary>
    public static void SetTheme(string id)
    {
        Kit.ApplyTheme(id);
        Settings.Theme = Kit.CurrentTheme;
        SaveSettings();
        if (_toast?.Parent is Panel p) p.Children.Remove(_toast);
        _toast = null;
        _window?.Build();
        _window?.Show(_window.Current.Length > 0 ? _window.Current : "home");
        ApplyIcon();
        Toast($"Thème {Kit.Themes.First(t => t.Id == Kit.CurrentTheme).Name} appliqué.");
    }

    /// <summary>Logo aux couleurs du thème dans le Dock et la fenêtre (le Dock reprend l'icône d'origine quand AstraHub est fermé).</summary>
    private static void ApplyIcon()
    {
        try { if (_window != null) _window.Icon = new WindowIcon(Kit.Logo(512)); }
        catch (Exception e) { Log.Error("Icône du thème", e); }
    }

    private static async Task CaptureAsync(string dir, IClassicDesktopStyleApplicationLifetime desktop)
    {
        Directory.CreateDirectory(dir);
        await Task.Delay(4000);
        foreach (string page in new[] { "home", "games", "mods", "perf", "media", "atmos", "care", "settings" })
        try
        {
            if (page == "atmos") MediaPage.Open = "atmos";
            _window!.Show(page == "mods" ? "games" : page == "atmos" ? "media" : page);
            if (page == "mods" && _window.Page("games") is GamesPage gp) gp.ShowTab("mods");
            await Task.Delay(1500);
            var size = new PixelSize((int)_window.Bounds.Width, (int)_window.Bounds.Height);
            using var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(size, new Vector(96, 96));
            rtb.Render(_window);
            rtb.Save(Path.Combine(dir, page + ".png"));
        }
        catch (Exception e) { File.WriteAllText(Path.Combine(dir, page + ".txt"), e.ToString()); }
        try
        {
            string before = Kit.CurrentTheme;
            PerfPage.Open = "latency";
            _window!.Show("perf"); await Task.Delay(800); Snap(Path.Combine(dir, "latency.png"));
            SetTheme("braise"); _window.Show("home"); await Task.Delay(1500); Snap(Path.Combine(dir, "theme-braise.png"));
            Kit.Logo(256).Save(Path.Combine(dir, "logo-braise.png"));
            SetTheme(before);
        }
        catch (Exception e) { File.WriteAllText(Path.Combine(dir, "theme.txt"), e.ToString()); }
        _quitting = true;
        desktop.Shutdown();
    }

    private static void Snap(string file)
    {
        using var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)_window!.Bounds.Width, (int)_window.Bounds.Height), new Vector(96, 96));
        rtb.Render(_window);
        rtb.Save(file);
    }

    public static async Task ScanLibraryAsync()
    {
        Scanning = true;
        LibraryChanged?.Invoke();
        try
        {
            Games = await Task.Run(() => MacLibrary.Scan(Settings));
            foreach (var g in Games.Where(g => g.IsSteam && (g.CoverPath.Length == 0 || !File.Exists(g.CoverPath))).ToList())
                if (await MacLibrary.SteamCoverAsync(g) is string cover) g.CoverPath = cover;
        }
        catch (Exception e) { Log.Error("Bibliothèque", e); }
        finally { Scanning = false; LibraryChanged?.Invoke(); }
    }

    private static async Task AutoUpdateAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30));
            if (await MacUpdate.CheckAsync() is { } info) await InstallUpdateAsync(info);
        }
        catch (Exception e) { Log.Error("Mise à jour automatique", e); }
    }

    public static async Task InstallUpdateAsync(MacUpdate.Info info)
    {
        Toast($"Téléchargement d'AstraHub {info.Label}…");
        var dmg = await MacUpdate.DownloadAsync(info, null);
        if (dmg == null) { Toast("Téléchargement refusé : l'empreinte ne correspond pas à celle publiée."); return; }
        if (!MacUpdate.Install(dmg)) { Launcher.Start(Launcher.Open(dmg)); Toast("Glissez AstraHub dans Applications pour finir la mise à jour."); return; }
        Toast("AstraHub se met à jour et va se rouvrir…");
        await Task.Delay(800);
        _quitting = true;
        (Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }

    /// <summary>Message en bas de la fenêtre.</summary>
    public static void Toast(string text) => Dispatcher.UIThread.Post(() =>
    {
        if (_window == null) return;
        _toast ??= new Border { Background = Kit.B(Kit.ToastBg), BorderBrush = Kit.B(Kit.Stroke), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 12), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 28), IsHitTestVisible = false };
        _toast.Child = new TextBlock { Text = text.TrimStart('✓', '✗', '•', ' '), Foreground = Kit.B(Kit.Text), TextWrapping = TextWrapping.Wrap, MaxWidth = 600 };
        ShowToastLayer();
    });

    private static void ShowToastLayer()
    {
        if (_window == null || _toast == null) return;
        if (_toast.Parent == null && _window.Content is Control content)
        {
            var overlay = new Grid();
            _window.Content = null;
            overlay.Children.Add(content);
            overlay.Children.Add(_toast);
            _window.Content = overlay;
        }
        _toast.Opacity = 1;
        var id = Guid.NewGuid();
        _toast.Tag = id;
        DispatcherTimer.RunOnce(() => { if (Equals(_toast?.Tag, id)) _toast!.Opacity = 0; }, TimeSpan.FromSeconds(4));
    }
}
