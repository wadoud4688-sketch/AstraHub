using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraHub;
using AstraHub.Controls;
using AstraHub.Models;
using AstraHub.Services;
using AstraHub.Views;

// Contrôles volontaires, hors suite automatique. Aucun démarrage des services de l'application.
internal static class FieldChecks
{
    private static void Pump(Task task)
    {
        var frame = new DispatcherFrame();
        var dispatcher = Dispatcher.CurrentDispatcher;
        task.GetAwaiter().OnCompleted(() => dispatcher.BeginInvoke(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    private static void Render(FrameworkElement element, int width, int height)
    {
        element.Measure(new Size(width,height));
        element.Arrange(new Rect(0,0,width,height));
        element.UpdateLayout();
        var target = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        target.Render(element);
        var data = new int[width*height];
        target.CopyPixels(data,width*4,0);
        if (data.All(x => x == data[0])) throw new Exception("Rendu vide");
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    internal static void Library(string path)
    {
        string before = Hash(path);
        var games = LibraryService.ReadGames(path);
        App.Library.LoadGames(games);
        ThemeService.Apply("sombre", ThemeService.DefaultId);
        var page = new LibraryView();
        page.ImmerseMode.IsChecked = true;
        int posters = 0, scenes = 0, colors = 0, clipped = 0;
        var banner = page.Spotlight;
        foreach (Game game in page.GameList.Items)
        {
            Pump(banner.SelectAsync(game).WaitAsync(TimeSpan.FromSeconds(10)));
            Render(page,820,740);
            if (banner.Title.Text != game.Name) throw new Exception("Sélection incorrecte");
            if (banner.Poster.Background is ImageBrush) posters++;
            else if (!game.CoverIsIcon && File.Exists(game.CoverPath)) throw new Exception("Image non chargée");
            if (banner.Scene.Source != null) scenes++;
            if (banner.Atmosphere.Background is LinearGradientBrush gradient && gradient.GradientStops.Count == 2 &&
                !ReferenceEquals(gradient, page.FindResource("HeroGradient"))) colors++;
            else if (!game.CoverIsIcon) Console.WriteLine($"Repli thème pour {game.Name}, décor disponible = {banner.Scene.Source != null}");
            if (new FormattedText(game.Name, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(banner.Title.FontFamily,banner.Title.FontStyle,banner.Title.FontWeight,banner.Title.FontStretch),
                banner.Title.FontSize,Brushes.White,1).Width > banner.Title.ActualWidth) clipped++;
            Render(page,1140,740);
        }
        banner.Clear();
        if (Hash(path) != before) throw new Exception("Bibliothèque modifiée");
        Console.WriteLine($"{page.GameList.Items.Count} entrées visibles, {posters} jaquettes, {colors} teintes, {scenes} panoramas, {clipped} titres longs à 820 px. Bibliothèque inchangée.");
    }

    internal static void Network(int pid, int count = 30)
    {
        using var process = pid == 0 ? null : Process.GetProcessById(pid);
        string name = process?.ProcessName ?? "";
        var link = NetworkService.Active() ?? throw new Exception("Aucune passerelle");
        ThemeService.Apply("sombre", ThemeService.DefaultId);
        var graph = new NetworkGraph();
        var session = NetworkSession.Current;
        int frames = 0, foreground = 0;
        session.Changed += () =>
        {
            if (!session.Running || session.History.Count == 0) return;
            graph.Update(session.History);
            Render(graph,760,162);
            if (pid != 0 && AstraHub.Core.ProcessUtil.ForegroundPid() == pid) foreground++;
            if (++frames >= count) session.Stop();
        };
        Pump(session.Run(IPAddress.Parse(link.Gateway), () => process?.HasExited == true ? "" : name, NetworkSession.Probe));
        var page = new NetworkView();
        Render(page,820,740);
        Render(page,1140,740);
        Console.WriteLine($"Processus {name}, {frames} rendus, {session.Status}");
        static void Print(string label, NetworkSession.Series s) =>
            Console.WriteLine($"{label} : {s.Sent} sondes, {s.Missing} absentes, moyenne {s.MeanLabel}, pic {NetworkSession.Duration(s.Peak)}, gigue {s.Jitter:0.00} ms");
        Print("Box",session.Local);
        Print("Internet",session.Internet);
        graph.Update(session.LastMinute());
        Render(graph,760,162);
        Console.WriteLine($"Premier plan {foreground}/{frames}, zoom {session.LastMinute().Count}, P95 Internet {NetworkSession.Duration(NetworkSession.P95(session.History.Select(x => x.Remote)))}");
        if (frames != count || session.History.Count != frames || process?.HasExited == true) throw new Exception("Session incomplète");
    }

    internal static void Mods(string source, string asset)
    {
        string[] files = Directory.GetFiles(source, "*", new EnumerationOptions {
            RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false });
        var manifest = files.ToDictionary(f => Path.GetRelativePath(source,f), Hash);
        if (!manifest.ContainsKey(asset)) throw new Exception("Fichier absent de la copie");
        var root = Directory.CreateTempSubdirectory("AstraMods-");
        try
        {
            string copy = Path.Combine(root.FullName,"game");
            foreach (var rel in manifest.Keys)
            {
                string to = Path.Combine(copy,rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(Path.Combine(source,rel),to);
            }
            var game = new Game { Id = "copy", InstallDir = copy };
            var manager = new ModManager(game, root.FullName);
            string dest = Path.Combine(copy,asset);
            var pack = Directory.CreateDirectory(Path.Combine(root.FullName,"pack")).FullName;
            ModEntry Add(string name)
            {
                File.WriteAllText(Path.Combine(pack,Path.GetFileName(asset)),name);
                return manager.AddFromFolder(pack,name,Path.GetDirectoryName(asset)!);
            }
            var a = Add("alpha");
            var b = Add("bravo");
            if (manager.Conflicts([a,b]).Single().Winner != b) throw new Exception("Conflit non détecté");
            manager.SetEnabled(a,true);
            manager.SetEnabled(b,true);
            if (File.ReadAllText(dest) != "bravo") throw new Exception("Priorité incorrecte");
            manager.Move(b,-1);
            if (File.ReadAllText(dest) != "alpha") throw new Exception("Ordre incorrect");
            manager = new ModManager(game,root.FullName);
            manager.ApplyProfile(manager.State.History[0]);
            if (File.ReadAllText(dest) != "bravo") throw new Exception("Historique incorrect");
            File.WriteAllText(dest,"autre");
            try { manager.RestoreOriginal(); throw new Exception("Modification écrasée"); }
            catch (IOException) when (File.ReadAllText(dest) == "autre") { }
            File.WriteAllText(dest,"bravo");
            manager.RestoreOriginal();
            if (Directory.GetFiles(copy,"*",SearchOption.AllDirectories).Length != files.Length ||
                manifest.Any(kv => Hash(Path.Combine(copy,kv.Key)) != kv.Value || Hash(Path.Combine(source,kv.Key)) != kv.Value))
                throw new Exception("Écart après restauration");
            Console.WriteLine($"Mods : {files.Length} fichiers, priorité, historique, modification externe et restauration SHA-256 validés.");
        }
        finally { root.Delete(true); }
    }
}
