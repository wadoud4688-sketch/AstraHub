using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>
/// Collection de trophées de la PlayStation 3 dans le mode canapé, devant la vague de la console : les jeux, puis leurs trophées un par
/// un, comme dans son menu (le choix reste en place, la liste défile derrière). Trophées lus chez RPCS3 ; coupes, cadenas et images par
/// défaut lus en mémoire dans le firmware de l'utilisateur.
/// </summary>
public partial class CouchWindow
{
    private const double TrophyLeft = 800, TrophyWidth = 1024, TrophyTop = 196, TrophySlot = 132;
    /// <summary>Rang, à l'écran, du trophée choisi, et lignes gardées au-dessus et en dessous.</summary>
    private const int TrophyFocus = 1, TrophyAbove = 2, TrophyBelow = 6;

    private Grid? _trophies;
    private List<TrophySet> _sets = new();
    private int _set, _trophy;
    private Canvas? _trophyList, _trophySide;
    private readonly TranslateTransform _trophyShift = new();
    private readonly Dictionary<int, FrameworkElement> _trophyRows = new();
    private StackPanel? _trophyLegend;
    /// <summary>Dessins d'origine de la console, gardés tant que la page est ouverte.</summary>
    private Dictionary<string, BitmapSource> _trophyArt = new();
    /// <summary>Fond demandé par la page : la vague, même ouverte depuis un autre rayon.</summary>
    private ConsoleTheme? _page;

    private const string LockCup = "trophy128_tex_grade_lock", HiddenCup = "trophy128_tex_grade_hidden", NoIcon = "trophy_tex_default", NoImage = "trophy_tex_default2";
    private static string Cup(char grade) => "trophy128_tex_grade_" + grade switch { 'P' => "platinum", 'G' => "gold", 'S' => "silver", _ => "bronze" };
    private static string GradeName(char grade) => grade switch { 'P' => "Platine", 'G' => "Or", 'S' => "Argent", _ => "Bronze" };

    /// <summary>RPCS3 garde au moins une liste de trophées. (Quelques noms de dossiers à lire : assez court pour l'ouverture d'un menu.)</summary>
    private static bool HasTrophies()
    {
        try { return Ps3Trophies.Homes(App.Settings.Emulators.ToList()).Any(h => Ps3Trophies.Folders(h.Home).Any()); }
        catch (Exception ex) { Log.Error("Trophées du mode canapé", ex); return false; }
    }

    /// <summary>Ouvre la collection, sur ce jeu s'il est donné.</summary>
    private async void OpenTrophies(Item? item)
    {
        var emulators = App.Settings.Emulators.ToList();
        var roms = item?.Emu?.Copies.Select(c => c.Rom.Path).ToList() ?? new();
        List<TrophySet> sets;
        List<string> ids;
        Dictionary<string, BitmapSource> art;
        try
        {
            (sets, ids, art) = await Task.Run(() =>
            {
                var images = ConsoleFiles.Ps3() is { } folder ? Ps3Firmware.Images(folder, Cup('P'), Cup('G'), Cup('S'), Cup('B'), LockCup, HiddenCup, NoIcon, NoImage) : new();
                return (Ps3Trophies.All(emulators), roms.SelectMany(Ps3Trophies.IdsOf).Distinct().ToList(), images.ToDictionary(i => i.Key, i => Picture(i.Value)));
            });
        }
        catch (Exception ex) { Log.Error("Trophées du mode canapé", ex); Note("Les trophées de RPCS3 n'ont pas pu être lus."); return; }
        if (_trophies != null || _launching || _sheet || _album != null || !IsLoaded) return;
        int at = ids.Count == 0 ? 0 : sets.FindIndex(s => ids.Contains(s.Id, StringComparer.OrdinalIgnoreCase));
        if (sets.Count == 0 || at < 0)
        {
            CloseMenu();
            Note(sets.Count == 0 ? "Aucun trophée. Ceux que vous obtenez dans RPCS3 apparaîtront ici." : "Aucun trophée pour ce jeu. RPCS3 crée sa liste la première fois que vous y jouez.");
            return;
        }
        MenuLayer.Visibility = Visibility.Collapsed;
        (_sets, _set, _trophyArt) = (sets, at, art);
        UiSounds.Console = "ps3";
        UiSounds.Play(UiSounds.Kind.Select);
        BuildTrophies();
        _page = ConsoleTheme.Of("ps3");
        if (_theme != _page) ShowScene();
        foreach (var layer in new[] { BoxLayer, LowLayer, TopLayer }) Fade(layer, 0);
        _trophies!.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260))));
        ShowSet(0);
    }

    private static BitmapSource Picture((int Width, int Height, byte[] Rgba) image)
    {
        var bgra = image.Rgba;
        for (int i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
        var source = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, bgra, image.Width * 4);
        source.Freeze();
        return Displayable(source)!;
    }

    private void CloseTrophies()
    {
        if (_trophies is not { } page) return;
        UiSounds.Play(UiSounds.Kind.Back);
        _trophies = null;
        bool other = _theme != _page;
        _page = null;
        UiSounds.Console = _theme?.Id;
        if (other) ShowScene();
        page.IsHitTestVisible = false;
        var fade = F(new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)));
        fade.Completed += (_, _) => Ahead.Children.Remove(page);
        page.BeginAnimation(OpacityProperty, fade);
        foreach (var layer in new[] { BoxLayer, LowLayer, TopLayer }) layer.BeginAnimation(OpacityProperty, F(new DoubleAnimation(1, TimeSpan.FromMilliseconds(300)) { FillBehavior = FillBehavior.Stop }));
        _trophyRows.Clear();
        _trophyArt = new();
        _sets = new();
        (_trophyList, _trophySide, _trophyLegend) = (null, null, null);
    }

    // ───────────── Page ─────────────

    private void BuildTrophies()
    {
        var stage = new Canvas { Width = 1920, Height = 1080 };
        stage.Children.Add(At(Line("Collection de trophées", 36, 0xFFFFFF, light: true), 96, 62));
        _trophySide = new Canvas();
        stage.Children.Add(_trophySide);
        // Le choix ne bouge pas : c'est la liste qui défile derrière, comme dans le menu de la console.
        var glass = new Border
        {
            Width = TrophyWidth + 48, Height = TrophySlot - 8, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1.5), IsHitTestVisible = false,
            Background = new LinearGradientBrush(Color.FromArgb(0x3C, 255, 255, 255), Color.FromArgb(0x16, 255, 255, 255), 90), BorderBrush = new SolidColorBrush(Color.FromArgb(0x78, 255, 255, 255)),
        };
        stage.Children.Add(At(glass, TrophyLeft - 24, TrophyTop + TrophyFocus * TrophySlot));
        _trophyList = new Canvas { RenderTransform = _trophyShift };
        stage.Children.Add(At(new Canvas { Width = TrophyWidth + 48, Height = 6 * TrophySlot - 8, ClipToBounds = true, Background = Brushes.Transparent, Children = { _trophyList } }, TrophyLeft - 24, TrophyTop));
        _trophyLegend = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 96, 30), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        _trophyLegend.MouseLeftButtonDown += (_, e) => { e.Handled = true; CloseTrophies(); };
        _trophies = new Grid { Background = Paint(0, 0x30), Children = { new Viewbox { Child = new Grid { Width = 1920, Height = 1080, Children = { stage, _trophyLegend } } } } };
        Ahead.Children.Add(_trophies);
        TrophyLegend();
    }

    private void TrophyLegend()
    {
        if (_trophyLegend == null) return;
        bool ps = _pad.Kind == "playstation", pad = _pad.Kind.Length > 0;
        _trophyLegend.Children.Clear();
        void Add(string text, params string[] glyphs)
        {
            foreach (string glyph in glyphs)
            {
                var button = Glyph(glyph, pad ? FaceColor(glyph) : null);
                button.Margin = new Thickness(0, 0, 8, 0);
                _trophyLegend.Children.Add(button);
            }
            _trophyLegend.Children.Add(new TextBlock { Text = text, FontSize = 20, Foreground = Paint(0xE2E6EE), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 34, 0) });
        }
        if (_sets.Count > 1) { if (pad) Add("Changer de jeu", ps ? "L1" : "LB", ps ? "R1" : "RB"); else Add("Changer de jeu", "◀", "▶"); }
        Add("Revenir", pad ? ps ? "○" : "B" : "Échap");
        ((FrameworkElement)_trophyLegend.Children[^1]).Margin = new Thickness(4, 0, 0, 0);
    }

    /// <summary>Change de jeu : son image, sa progression et ses coupes à gauche, ses trophées à droite.</summary>
    private void ShowSet(int delta)
    {
        if (_trophySide is not { } side) return;
        if (delta != 0 && _sets.Count < 2) return;
        if (delta != 0) UiSounds.Play(UiSounds.Kind.Shelf);
        _set = (_set + delta + _sets.Count) % _sets.Count;
        var set = _sets[_set];
        side.Children.Clear();
        const double left = 96, width = 560;
        var icon = new Image { Width = width, Height = width * 176 / 320, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        icon.Source = _trophyArt.GetValueOrDefault(NoIcon);
        Load(icon, set.Icon, 308);
        side.Children.Add(At(icon, left, TrophyTop));
        double y = TrophyTop + icon.Height + 28;
        var title = Line(set.Title, 34, 0xFFFFFF);
        (title.Width, title.TextWrapping, title.MaxHeight) = (width, TextWrapping.Wrap, 92);
        title.Measure(new Size(width, 92));
        side.Children.Add(At(title, left, y));
        y += title.DesiredSize.Height + 22;
        int all = set.Trophies.Count, won = set.Earned;
        side.Children.Add(At(new Border { Width = width, Height = 10, CornerRadius = new CornerRadius(5), Background = Paint(0xFFFFFF, 0x38) }, left, y));
        if (won > 0) side.Children.Add(At(new Border { Width = Math.Max(10, width * won / all), Height = 10, CornerRadius = new CornerRadius(5), Background = Paint(0xFFFFFF) }, left, y));
        y += 24;
        side.Children.Add(At(Line($"{won} sur {all}", 24, 0xF2F4F8), left, y));
        var share = Line($"{100 * won / all} %", 24, 0xF2F4F8);
        (share.Width, share.TextAlignment) = (width, TextAlignment.Right);
        side.Children.Add(At(share, left, y));
        y += 62;
        double x = left;
        foreach (char grade in "PGSB")
        {
            var of = set.Trophies.Where(t => t.Grade == grade).ToList();
            if (of.Count == 0 && grade == 'P') continue;   // les petits jeux n'ont pas de platine
            side.Children.Add(At(CupImage(Cup(grade), GradeName(grade), 76), x + 12, y));
            var count = Line($"{of.Count(t => t.Earned != null)} / {of.Count}", 22, 0xF2F4F8);
            (count.Width, count.TextAlignment) = (100, TextAlignment.Center);
            side.Children.Add(At(count, x, y + 84));
            x += 144;
        }
        if (_sets.Count > 1) side.Children.Add(At(Line($"Jeu {_set + 1} sur {_sets.Count}", 20, 0xD5DAE6), left, 1016));
        side.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(260))));
        _trophyList!.Children.Clear();
        _trophyRows.Clear();
        _trophy = 0;
        ShowTrophies(false);
        _trophyList.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260))));
    }

    /// <summary>Seules les lignes proches de l'écran existent.</summary>
    private void ShowTrophies(bool slide)
    {
        var trophies = _sets[_set].Trophies;
        double to = (TrophyFocus - _trophy) * TrophySlot;
        _trophyShift.BeginAnimation(TranslateTransform.YProperty, F(new DoubleAnimation(to, TimeSpan.FromMilliseconds(slide ? 190 : 0)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }));
        int first = Math.Max(0, _trophy - TrophyFocus - TrophyAbove), last = Math.Min(trophies.Count - 1, _trophy + TrophyBelow);
        foreach (int far in _trophyRows.Keys.Where(i => i < first || i > last).ToList()) { _trophyList!.Children.Remove(_trophyRows[far]); _trophyRows.Remove(far); }
        for (int i = first; i <= last; i++)
        {
            if (!_trophyRows.TryGetValue(i, out var row))
            {
                _trophyRows[i] = row = TrophyRow(trophies[i], i);
                Canvas.SetTop(row, i * TrophySlot);
                _trophyList!.Children.Add(row);
            }
            row.BeginAnimation(OpacityProperty, F(new DoubleAnimation(i == _trophy ? 1 : 0.72, TimeSpan.FromMilliseconds(slide ? 150 : 0))));
        }
    }

    private FrameworkElement TrophyRow(Trophy trophy, int index)
    {
        bool won = trophy.Earned != null, secret = trophy.Hidden && !won;
        var row = new Canvas { Width = TrophyWidth + 48, Height = TrophySlot - 8, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        if (won)
        {
            var image = new Image { Width = 96, Height = 96, Stretch = Stretch.Uniform, Source = _trophyArt.GetValueOrDefault(NoImage) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            Load(image, trophy.Image, 96);
            row.Children.Add(At(image, 24, 14));
        }
        else row.Children.Add(At(CupImage(secret ? HiddenCup : LockCup, "\uE72E", 88), 28, 18));
        const double text = 148, room = TrophyWidth - 150 - 220;
        var name = Line(secret ? "Trophée masqué" : trophy.Name, 28, 0xFFFFFF);
        (name.Width, name.TextTrimming) = (room, TextTrimming.CharacterEllipsis);
        var detail = Line(secret ? "" : trophy.Detail, 20, 0xE2E6EE);
        (detail.Width, detail.TextWrapping, detail.TextTrimming, detail.MaxHeight) = (room, TextWrapping.Wrap, TextTrimming.WordEllipsis, 56);
        detail.Measure(new Size(room, 56));
        double top = secret ? 42 : detail.DesiredSize.Height > 32 ? 8 : 22;
        row.Children.Add(At(name, text, top));
        row.Children.Add(At(detail, text, top + 42));
        if (!secret) row.Children.Add(At(CupImage(Cup(trophy.Grade), GradeName(trophy.Grade), 52), TrophyWidth - 60, won ? 14 : 36));
        if (trophy.Earned is { } when && when != DateTime.MinValue)
        {
            var date = Line(when.ToString("dd/MM/yyyy HH:mm"), 18, 0xE2E6EE);
            (date.Width, date.TextAlignment) = (190, TextAlignment.Right);
            row.Children.Add(At(date, TrophyWidth - 190, 78));
        }
        row.MouseLeftButtonDown += (_, e) => { e.Handled = true; TrophyMove(index - _trophy); };
        Still(row);
        return row;
    }

    private void TrophyMove(int delta)
    {
        int to = Math.Clamp(_trophy + delta, 0, _sets[_set].Trophies.Count - 1);
        if (to == _trophy) return;
        UiSounds.Play(UiSounds.Kind.Move);
        _trophy = to;
        ShowTrophies(true);
    }

    private void TrophyPad(Pad p)
    {
        switch (p)
        {
            case Pad.Up: TrophyMove(-1); break;
            case Pad.Down: TrophyMove(1); break;
            case Pad.LT: TrophyMove(-5); break;
            case Pad.RT: TrophyMove(5); break;
            case Pad.Left or Pad.LB: ShowSet(-1); break;
            case Pad.Right or Pad.RB: ShowSet(1); break;
            case Pad.B or Pad.Back or Pad.Start: CloseTrophies(); break;
        }
    }

    // ───────────── Éléments ─────────────

    private static T At<T>(T element, double x, double y) where T : UIElement
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        return element;
    }

    private static SolidColorBrush Paint(uint rgb, byte alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    private static TextBlock Line(string text, double size, uint color, bool light = false) => new()
    {
        Text = text, FontSize = size, Foreground = Paint(color), FontWeight = light ? FontWeight.FromOpenTypeWeight(350) : FontWeights.Normal, IsHitTestVisible = false,
        FontFamily = new FontFamily(size > 26 ? "Segoe UI Variable Display, Segoe UI" : "Segoe UI Variable Text, Segoe UI"),
    };

    /// <summary>Coupe de la console ; sans son firmware, le nom du trophée (ou un cadenas).</summary>
    private FrameworkElement CupImage(string name, string otherwise, double size)
    {
        if (_trophyArt.TryGetValue(name, out var art))
        {
            var image = new Image { Source = art, Width = size, Height = size, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            return image;
        }
        var text = Line(otherwise, otherwise.Length == 1 ? size * 0.5 : Math.Min(18, size * 0.32), 0xE2E6EE);
        (text.Width, text.TextAlignment, text.Margin) = (size, TextAlignment.Center, new Thickness(0, size * 0.28, 0, 0));
        if (otherwise.Length == 1) text.FontFamily = (FontFamily)FindResource("IconFont");
        return text;
    }

    /// <summary>Image d'un jeu ou d'un trophée, décodée hors du fil d'interface.</summary>
    private async void Load(Image image, string path, double height)
    {
        int pixels = (int)Math.Round(height * _scale);
        try { if (await Task.Run(() => Displayable(CoverArt.Load(path, pixels))) is { } source) image.Source = source; }
        catch (Exception ex) { Log.Error("Image de trophée", ex); }
    }
}
