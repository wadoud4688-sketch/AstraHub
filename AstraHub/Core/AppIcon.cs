using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Services;

namespace AstraHub.Core;

/// <summary>
/// Logo d'AstraHub aux couleurs du thème : carré arrondi en dégradé, éclair découpé (transparent). Il est redessiné
/// à chaque changement de thème pour la fenêtre (barre des tâches, Alt+Tab), la zone de notification et les
/// raccourcis qui lancent AstraHub. Le dessin est celui de l'icône de l'exécutable (tools/make-icon.ps1).
/// </summary>
public static class AppIcon
{
    public const string PathData = "F0 M24,0 H76 A24,24 0 0 1 100,24 V76 A24,24 0 0 1 76,100 H24 A24,24 0 0 1 0,76 V24 A24,24 0 0 1 24,0 Z M58,14 L27,56 L47,56 L41,86 L73,43 L53,43 Z";
    private static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
    private static readonly Dictionary<string, byte[]> Cache = new();

    /// <summary>Fichier .ico (images PNG de 16 à 256 px) du logo aux couleurs du thème. À appeler sur le fil d'interface.</summary>
    public static byte[] Build(ThemeDef theme)
    {
        if (Cache.TryGetValue(theme.Id, out var cached)) return cached;
        // Le logo du thème d'origine est déjà compilé dans les ressources de l'application.
        if (theme.Id == ThemeService.DefaultId)
        {
            using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/AstraHub;component/Assets/app.ico")).Stream;
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return Cache[theme.Id] = buffer.ToArray();
        }
        var geometry = Geometry.Parse(PathData);
        var brush = new LinearGradientBrush(ThemeService.Parse(theme.Accent), ThemeService.Parse(theme.Accent2), new Point(0, 0), new Point(1, 1));
        var frames = new List<byte[]>();
        foreach (int size in Sizes)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(size / 100.0, size / 100.0));
                dc.DrawGeometry(brush, null, geometry);
            }
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            frames.Add(ms.ToArray());
        }
        // Format ICO : en-tête, un répertoire de 16 octets par image, puis les images PNG.
        using var ico = new MemoryStream();
        using var w = new BinaryWriter(ico);
        w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)Sizes.Length);
        int offset = 6 + 16 * Sizes.Length;
        for (int i = 0; i < Sizes.Length; i++)
        {
            byte dim = (byte)(Sizes[i] >= 256 ? 0 : Sizes[i]);
            w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
            w.Write((ushort)1); w.Write((ushort)32);
            w.Write((uint)frames[i].Length); w.Write((uint)offset);
            offset += frames[i].Length;
        }
        foreach (var f in frames) w.Write(f);
        w.Flush();
        return Cache[theme.Id] = ico.ToArray();
    }

    /// <summary>Icône de la fenêtre (Windows choisit la bonne taille pour la barre des tâches et la barre de titre).</summary>
    public static ImageSource WindowIcon(byte[] ico)
    {
        var decoder = new IconBitmapDecoder(new MemoryStream(ico), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        return decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
    }

    /// <summary>Applique le logo du thème actuel à la fenêtre et à la zone de notification, puis aux raccourcis (en arrière-plan).</summary>
    public static void Refresh()
    {
        try
        {
            var theme = ThemeService.Get(ThemeService.Current);
            byte[] ico = Build(theme);
            if (App.Shell is Window window) window.Icon = WindowIcon(ico);
            App.Tray.SetIcon(ico);
            string file = Path.Combine(AppPaths.Root, "icones", $"logo-{theme.Id}.ico");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            if (!File.Exists(file) || !File.ReadAllBytes(file).AsSpan().SequenceEqual(ico)) File.WriteAllBytes(file, ico);
            string? exe = Environment.ProcessPath;
            // Thème d'origine : les raccourcis reprennent simplement l'icône de l'exécutable.
            string location = theme.Id == ThemeService.DefaultId && exe != null ? exe + ",0" : file + ",0";
            if (exe != null) Task.Run(() => UpdateShortcuts(exe, location));
        }
        catch (Exception e) { Log.Error("Logo du thème", e); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int eventId, uint flags, string item1, IntPtr item2);

    private static IEnumerable<string> ShortcutFolders()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        // Raccourcis posés par l'installeur pour tous les utilisateurs (modifiables seulement en administrateur).
        yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "AstraHub");
        yield return Path.Combine(appData, @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        yield return Path.Combine(appData, @"Microsoft\Internet Explorer\Quick Launch\User Pinned\StartMenu");
    }

    /// <summary>Raccourcis qui lancent cet exécutable (Bureau, menu Démarrer, épinglés) : icône aux couleurs du thème.</summary>
    public static int UpdateShortcuts(string exe, string iconLocation, IEnumerable<string>? folders = null)
    {
        int updated = 0;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return 0;
            dynamic shell = Activator.CreateInstance(shellType)!;
            foreach (string folder in (folders ?? ShortcutFolders()).Where(Directory.Exists))
                foreach (string lnk in Directory.EnumerateFiles(folder, "*.lnk", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        dynamic sc = shell.CreateShortcut(lnk);
                        if (!string.Equals(Path.GetFullPath((string)sc.TargetPath), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)) continue;
                        if (string.Equals((string)sc.IconLocation, iconLocation, StringComparison.OrdinalIgnoreCase)) continue;
                        sc.IconLocation = iconLocation;
                        sc.Save();
                        SHChangeNotify(0x00002000 /*SHCNE_UPDATEITEM*/, 0x0005 /*SHCNF_PATHW*/, lnk, IntPtr.Zero);
                        updated++;
                    }
                    catch { }
                }
            if (updated > 0) SHChangeNotify(0x08000000 /*SHCNE_ASSOCCHANGED*/, 0, null!, IntPtr.Zero);
        }
        catch (Exception e) { Log.Error("Icône des raccourcis", e); }
        return updated;
    }
}
