using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Microsoft.Win32;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Accent : couleurs de base du mode Sombre (fond et carte teintés), et deux accents plus foncés pour le mode Clair,
/// lisibles sur fond blanc.
/// </summary>
public record ThemeDef(string Id, string Name, string Bg, string Card, string Accent, string Accent2, string LightAccent, string LightAccent2);

/// <summary>Mode d'affichage : Sombre, Noir OLED, Clair, Liquid Glass, ou celui de Windows.</summary>
public record ThemeMode(string Id, string Name);

/// <summary>
/// Thèmes : un mode (Sombre, Noir OLED, Clair, Suivre Windows) et un accent (Nébuleuse, Océan…). Le Sombre + Nébuleuse
/// est celui de Themes/Theme.xaml ; les autres remplacent ses ressources au niveau de l'application. Themes/Theme.xaml et
/// la fenêtre principale y sont liés par DynamicResource (mise à jour immédiate) ; les pages sont reconstruites par la
/// fenêtre après le changement (événement <see cref="Changed"/>).
/// </summary>
public static class ThemeService
{
    public const string DefaultId = "nebuleuse";

    public static readonly ThemeDef[] Themes =
    {
        new(DefaultId, "Nébuleuse", "#0A0C12", "#151925", "#7C5CFF", "#22D3EE", "#6447F0", "#0891B2"),
        new("ocean", "Océan", "#070C16", "#101A2B", "#3B82F6", "#38BDF8", "#2563EB", "#0284C7"),
        new("emeraude", "Émeraude", "#07100D", "#101C18", "#10B981", "#A3E635", "#059669", "#4D7C0F"),
        new("braise", "Braise", "#120A0B", "#1F1416", "#FF4D5E", "#FF9F43", "#E11D48", "#EA580C"),
        new("sakura", "Sakura", "#120A11", "#1F1420", "#F472B6", "#C084FC", "#DB2777", "#9333EA"),
        new("or", "Or noir", "#0D0B07", "#1A1610", "#F59E0B", "#FDE047", "#B45309", "#A16207"),
        new("graphite", "Graphite", "#0A0A0B", "#171718", "#A1A1AA", "#F4F4F5", "#52525B", "#71717A"),
    };

    public static readonly ThemeMode[] Modes =
    {
        new("sombre", "Sombre"), new("oled", "Noir OLED"), new("clair", "Clair"), new("verre", "Liquid Glass"), new("auto", "Suivre Windows"),
    };

    /// <summary>Accent choisi.</summary>
    public static string Current { get; private set; } = DefaultId;
    /// <summary>Mode choisi (« auto » compris).</summary>
    public static string Mode { get; private set; } = "sombre";
    /// <summary>Mode réellement affiché : sombre, oled, clair ou verre.</summary>
    public static string Shown { get; private set; } = "sombre";
    public static bool IsLight => Shown == "clair";
    /// <summary>Le thème affiché a changé (choix de l'utilisateur, ou Windows passé en clair ou en sombre).</summary>
    public static event Action? Changed;

    public static ThemeDef Get(string id) => Themes.FirstOrDefault(t => t.Id == id) ?? Themes[0];
    public static string ModeId(string? id) => Modes.Any(m => m.Id == id) ? id! : "sombre";

    private static readonly string[] Keys =
    {
        "Bg0", "Bg1", "Card", "CardAlt", "Field", "Stroke", "Text", "TextDim", "Accent", "Accent2", "AccentGradient", "AccentSoft",
        "Raise0", "Raise1", "Raise2", "Raise3", "Raise4", "Raise5", "SidebarBg", "ToastBg", "AccentTint", "AccentWash", "Accent2Wash", "Accent2Line",
        "HeroGradient", "HeroGradient2", "CoverGradient", "GlowA", "GlowB", "AccentGlow", "Accent2Glow",
        "Good", "Warn", "Bad", "HoverWash", "TitleHover", "WarnText", "WarnWash", "WarnLine", "BadText", "BadWash", "BadLine", "InfoText",
        "DangerBg", "DangerLine", "Pane", "TipBg", "DockTileOn", "LensFill", "LensRim",
        "LiquidSheen", "LiquidShade", "LiquidRim", "LiquidDrop", "HoverLine", "SelectLine", "CardHoverLine", "SelectGlow",
    };

    public static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Color Mix(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    private static Color Alpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    private static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static Brush Solid(string hex) => Solid(Parse(hex));

    private static Brush Linear(Point start, Point end, params (Color color, double offset)[] stops)
    {
        var b = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var (color, offset) in stops) b.GradientStops.Add(new GradientStop(color, offset));
        b.Freeze();
        return b;
    }

    private static Brush Radial(Color inner, Color outer)
    {
        var b = new RadialGradientBrush();
        b.GradientStops.Add(new GradientStop(inner, 0));
        b.GradientStops.Add(new GradientStop(outer, 1));
        b.Freeze();
        return b;
    }

    private static Effect Glow(Color c, double blur, double opacity)
    {
        var e = new DropShadowEffect { Color = c, BlurRadius = blur, ShadowDepth = 0, Opacity = opacity };
        e.Freeze();
        return e;
    }

    /// <summary>Windows est-il réglé en mode clair pour les applications ?</summary>
    public static bool WindowsIsLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v != 0;
        }
        catch { return false; }
    }

    private static bool _listening;

    /// <summary>Fond et carte d'un accent dans un mode, pour l'aperçu des pastilles.</summary>
    public static (Color Bg, Color Card, Color A, Color B) Preview(string shown, ThemeDef t) => shown switch
    {
        "clair" => (Parse("#F2F3F7"), Colors.White, Parse(t.LightAccent), Parse(t.LightAccent2)),
        "oled" => (Colors.Black, Parse("#0B0B0E"), Parse(t.Accent), Parse(t.Accent2)),
        "verre" => (Mix(Parse(t.Bg), Parse(t.Accent), 0.10), Mix(Parse(t.Card), Colors.White, 0.12), Parse(t.Accent), Parse(t.Accent2)),
        _ => (Parse(t.Bg), Parse(t.Card), Parse(t.Accent), Parse(t.Accent2)),
    };

    /// <summary>Applique un mode et un accent à toute l'application. À appeler sur le fil d'interface.</summary>
    public static void Apply(string mode, string id)
    {
        var theme = Get(id);
        Mode = ModeId(mode);
        Current = theme.Id;
        Shown = Mode == "auto" ? (WindowsIsLight() ? "clair" : "sombre") : Mode;
        if (Mode == "auto" && !_listening)
        {
            // Windows passe du clair au sombre (réglage, ou programmation jour / nuit) : AstraHub suit tout de suite.
            _listening = true;
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category != UserPreferenceCategory.General || Mode != "auto") return;
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    string now = WindowsIsLight() ? "clair" : "sombre";
                    if (now == Shown) return;
                    Apply(Mode, Current);
                    Changed?.Invoke();
                });
            };
        }

        var resources = Application.Current.Resources;
        if (Shown == "verre")
        {
            ApplyGlass(resources, theme);
            RefreshWindows();
            return;
        }
        if (Shown == "sombre" && theme.Id == DefaultId)
        {
            foreach (string key in Keys) resources.Remove(key);   // retour aux valeurs de Theme.xaml
            RefreshWindows();
            return;
        }

        bool light = Shown == "clair";
        var (bg, card, accent, accent2) = Preview(Shown, theme);
        Color white = Colors.White;
        Color text = light ? Parse("#141722") : Shown == "oled" ? Parse("#F3F3F6") : Parse("#E9ECF5");
        // « Relief » : vers le blanc en sombre, vers l'encre en clair.
        Color lift = light ? text : white;
        Color bg1 = light ? Parse("#F7F8FB") : Mix(bg, card, 0.35);
        Color cardAlt = Mix(card, lift, light ? 0.035 : 0.05);
        Color raise1 = light ? Mix(card, bg, 0.5) : Mix(card, bg, 0.12);
        Color raise2 = Mix(card, lift, light ? 0.06 : 0.07);

        resources["Bg0"] = Solid(bg);
        resources["Bg1"] = Solid(bg1);
        resources["Card"] = Solid(card);
        resources["CardAlt"] = Solid(cardAlt);
        resources["Field"] = Solid(light ? white : Mix(bg, card, 0.2));
        resources["Stroke"] = Solid(Mix(card, lift, light ? 0.12 : 0.09));
        resources["Text"] = Solid(text);
        resources["TextDim"] = Solid(light ? Parse("#5F6577") : Mix(text, card, 0.45));
        resources["Accent"] = Solid(accent);
        resources["Accent2"] = Solid(accent2);
        resources["AccentGradient"] = Linear(new Point(0, 0), new Point(1, 1), (accent, 0), (accent2, 1));
        resources["AccentSoft"] = Linear(new Point(0, 0), new Point(1, 0), (Alpha(accent, light ? (byte)0x24 : (byte)0x3D), 0), (Alpha(accent2, light ? (byte)0x0A : (byte)0x0F), 1));
        resources["Raise0"] = Solid(light ? Mix(bg, card, 0.6) : Mix(bg, card, 0.7));
        resources["Raise1"] = Solid(raise1);
        resources["Raise2"] = Solid(raise2);
        resources["Raise3"] = Solid(Mix(card, lift, light ? 0.09 : 0.10));
        resources["Raise4"] = Solid(Mix(card, lift, light ? 0.14 : 0.16));
        resources["Raise5"] = Solid(Mix(card, lift, light ? 0.28 : 0.27));
        resources["SidebarBg"] = Solid(Alpha(bg1, light ? (byte)0xF5 : (byte)0xE6));
        resources["ToastBg"] = Solid(Alpha(cardAlt, light ? (byte)0xF8 : (byte)0xF0));
        resources["AccentTint"] = Solid(Mix(card, accent, light ? 0.12 : 0.16));
        resources["AccentWash"] = Solid(Alpha(accent, light ? (byte)0x1A : (byte)0x1F));
        resources["Accent2Wash"] = Solid(Alpha(accent2, light ? (byte)0x1A : (byte)0x1F));
        resources["Accent2Line"] = Solid(Alpha(accent2, light ? (byte)0x55 : (byte)0x40));
        resources["HeroGradient"] = Linear(new Point(0, 0), new Point(1, 1), (Mix(card, accent, light ? 0.12 : 0.22), 0), (card, 0.55), (Mix(card, accent2, light ? 0.10 : 0.16), 1));
        resources["HeroGradient2"] = Linear(new Point(0, 0), new Point(1, 1), (Mix(card, accent2, light ? 0.10 : 0.16), 0), (card, 0.5), (Mix(card, accent, light ? 0.12 : 0.22), 1));
        resources["CoverGradient"] = Linear(new Point(0, 0), new Point(1, 1), (raise2, 0), (raise1, 1));
        resources["GlowA"] = Radial(Alpha(accent, light ? (byte)0x1C : Shown == "oled" ? (byte)0x26 : (byte)0x3D), Alpha(accent, 0));
        resources["GlowB"] = Radial(Alpha(accent2, light ? (byte)0x14 : Shown == "oled" ? (byte)0x18 : (byte)0x24), Alpha(accent2, 0));
        resources["AccentGlow"] = Glow(accent, 24, light ? 0.45 : 0.6);
        resources["Accent2Glow"] = Glow(accent2, 26, light ? 0.4 : 0.5);

        // Couleurs d'état, d'alerte et de survol : plus foncées en clair, pour rester lisibles sur fond blanc.
        resources["Good"] = Solid(light ? "#059669" : "#34D399");
        resources["Warn"] = Solid(light ? "#B45309" : "#FBBF24");
        resources["Bad"] = Solid(light ? "#DC2626" : "#F87171");
        resources["HoverWash"] = Solid(light ? text : white);
        resources["TitleHover"] = Solid(light ? "#14000000" : "#22FFFFFF");
        resources["WarnText"] = Solid(light ? "#92400E" : "#FDE68A");
        resources["WarnWash"] = Solid(light ? "#1FF59E0B" : "#1AFBBF24");
        resources["WarnLine"] = Solid(light ? "#55D97706" : "#40FBBF24");
        resources["BadText"] = Solid(light ? "#991B1B" : "#FECACA");
        resources["BadWash"] = Solid(light ? "#18DC2626" : "#1FF87171");
        resources["BadLine"] = Solid(light ? "#50DC2626" : "#40F87171");
        resources["InfoText"] = Solid(light ? "#075985" : "#BAE6FD");
        resources["DangerBg"] = Solid(light ? "#FDECEC" : "#2A1820");
        resources["DangerLine"] = Solid(light ? "#F5C2C7" : "#5A2A33");
        // Hors Liquid Glass : panneaux, bulles et tuile du dock gardent leur aspect habituel.
        resources["Pane"] = resources["Card"];
        resources["TipBg"] = resources["CardAlt"];
        resources["DockTileOn"] = resources["AccentGradient"];
        resources["LensFill"] = Brushes.Transparent;
        resources["LensRim"] = Brushes.Transparent;
        foreach (string key in new[] { "LiquidSheen", "LiquidShade", "LiquidRim", "LiquidDrop" }) resources[key] = Brushes.Transparent;
        resources["HoverLine"] = resources["Accent"];
        resources["SelectLine"] = resources["Accent"];
        resources["CardHoverLine"] = resources["Accent2Line"];
        resources["SelectGlow"] = resources["AccentGlow"];
        RefreshWindows();
    }

    /// <summary>
    /// Liquid Glass : panneaux translucides posés sur le fond acrylique de Windows 11, liserés de lumière (reflet en haut
    /// à gauche, rappel en bas à droite) et lentille de verre dans le dock. Les fenêtres et bulles flottantes (menus,
    /// infobulles, boîtes de dialogue, superposition en jeu) restent presque opaques : elles s'affichent au-dessus de
    /// n'importe quoi et doivent rester lisibles. Sans fond acrylique (Windows 10), le fond de la fenêtre reste opaque et
    /// les panneaux de verre se posent sur les lueurs d'ambiance du thème.
    /// </summary>
    private static void ApplyGlass(ResourceDictionary resources, ThemeDef theme)
    {
        Color white = Colors.White, black = Colors.Black;
        Color bg = Parse(theme.Bg), card = Parse(theme.Card), accent = Parse(theme.Accent), accent2 = Parse(theme.Accent2);
        bool acrylic = GlassBackdrop.Supported;
        Color tint = Mix(Mix(bg, accent, 0.06), black, 0.25);
        Color solid = Mix(card, white, 0.05);
        Color text = Parse("#F6F8FC");

        // Fond : voile teinté sur l'acrylique de Windows (assez dense pour garder le texte lisible sur un bureau clair).
        resources["Bg0"] = Solid(acrylic ? Alpha(tint, 0x9E) : Mix(bg, accent, 0.05));
        resources["Bg1"] = Solid(acrylic ? Alpha(tint, 0xB8) : Mix(bg, card, 0.35));
        // Panneau de verre : givre plus clair en haut, comme une plaque éclairée par au-dessus.
        resources["Pane"] = Linear(new Point(0, 0), new Point(0, 1), (Alpha(white, 0x1C), 0), (Alpha(white, 0x0D), 0.6), (Alpha(white, 0x0A), 1));
        resources["Card"] = Solid(Alpha(solid, 0xF2));
        resources["CardAlt"] = Solid(Alpha(white, 0x12));
        resources["TipBg"] = Solid(Alpha(Mix(solid, white, 0.04), 0xF6));
        resources["Field"] = Solid(Alpha(black, 0x4A));
        // Liseré spéculaire : la lumière accroche le bord haut gauche et revient faiblement en bas à droite.
        resources["Stroke"] = Linear(new Point(0, 0), new Point(1, 1),
            (Alpha(white, 0x6E), 0), (Alpha(white, 0x24), 0.32), (Alpha(white, 0x10), 0.62), (Alpha(white, 0x36), 1));
        resources["Text"] = Solid(text);
        resources["TextDim"] = Solid(Parse("#BAC1D4"));
        resources["Accent"] = Solid(accent);
        resources["Accent2"] = Solid(accent2);
        resources["AccentGradient"] = Linear(new Point(0, 0), new Point(1, 1), (accent, 0), (accent2, 1));
        resources["AccentSoft"] = Linear(new Point(0, 0), new Point(1, 0), (Alpha(accent, 0x4A), 0), (Alpha(accent2, 0x14), 1));
        resources["Raise0"] = Solid(Alpha(white, 0x06));
        resources["Raise1"] = Solid(Alpha(white, 0x0A));
        resources["Raise2"] = Solid(Alpha(white, 0x14));
        resources["Raise3"] = Solid(Alpha(white, 0x1C));
        resources["Raise4"] = Solid(Alpha(white, 0x28));
        resources["Raise5"] = Solid(Alpha(white, 0x46));
        resources["SidebarBg"] = Solid(Alpha(tint, 0x60));
        resources["ToastBg"] = Solid(Alpha(solid, 0xF2));
        resources["AccentTint"] = Solid(Alpha(accent, 0x30));
        resources["AccentWash"] = Solid(Alpha(accent, 0x26));
        resources["Accent2Wash"] = Solid(Alpha(accent2, 0x24));
        resources["Accent2Line"] = Solid(Alpha(accent2, 0x50));
        resources["HeroGradient"] = Linear(new Point(0, 0), new Point(1, 1), (Alpha(accent, 0x55), 0), (Alpha(white, 0x0C), 0.55), (Alpha(accent2, 0x40), 1));
        resources["HeroGradient2"] = Linear(new Point(0, 0), new Point(1, 1), (Alpha(accent2, 0x40), 0), (Alpha(white, 0x0C), 0.5), (Alpha(accent, 0x55), 1));
        resources["CoverGradient"] = Linear(new Point(0, 0), new Point(1, 1), (Alpha(white, 0x1C), 0), (Alpha(white, 0x08), 1));
        resources["GlowA"] = Radial(Alpha(accent, 0x58), Alpha(accent, 0));
        resources["GlowB"] = Radial(Alpha(accent2, 0x3C), Alpha(accent2, 0));
        resources["AccentGlow"] = Glow(accent, 24, 0.6);
        resources["Accent2Glow"] = Glow(accent2, 26, 0.5);
        // La tuile choisie du dock laisse la place à la lentille de verre, qui glisse d'un onglet à l'autre.
        resources["DockTileOn"] = Brushes.Transparent;
        resources["LensFill"] = Linear(new Point(0, 0), new Point(0, 1),
            (Alpha(Mix(white, accent, 0.25), 0x40), 0), (Alpha(accent, 0x30), 0.55), (Alpha(accent2, 0x38), 1));
        resources["LensRim"] = Linear(new Point(0, 0), new Point(1, 1),
            (Alpha(white, 0xC8), 0), (Alpha(white, 0x30), 0.4), (Alpha(white, 0x14), 0.7), (Alpha(white, 0x70), 1));

        // Boutons en verre liquide : lèvre de lumière en haut, surface bombée (plus sombre en bas), liseré qui accroche
        // la lumière en haut à gauche et la renvoie en bas à droite, ombre portée douce. Plus aucun contour violet :
        // survol et sélection se marquent par un liseré de lumière blanche.
        resources["LiquidSheen"] = Linear(new Point(0, 0), new Point(0, 1), (Alpha(white, 0x6A), 0), (Alpha(white, 0x24), 0.5), (Alpha(white, 0), 1));
        resources["LiquidShade"] = Linear(new Point(0, 0), new Point(0, 1), (Alpha(black, 0), 0.45), (Alpha(black, 0x40), 1));
        resources["LiquidRim"] = Linear(new Point(0, 0), new Point(1, 1),
            (Alpha(white, 0xD0), 0), (Alpha(white, 0x40), 0.32), (Alpha(white, 0x16), 0.62), (Alpha(white, 0x78), 1));
        resources["LiquidDrop"] = Solid(Alpha(black, 0x38));
        resources["HoverLine"] = Solid(Alpha(white, 0x96));
        resources["SelectLine"] = Solid(Alpha(white, 0xB4));
        resources["CardHoverLine"] = Solid(Alpha(white, 0x64));
        resources["SelectGlow"] = Glow(white, 18, 0.28);

        resources["Good"] = Solid("#34D399");
        resources["Warn"] = Solid("#FBBF24");
        resources["Bad"] = Solid("#F87171");
        resources["HoverWash"] = Solid(white);
        resources["TitleHover"] = Solid("#26FFFFFF");
        resources["WarnText"] = Solid("#FDE68A");
        resources["WarnWash"] = Solid("#22FBBF24");
        resources["WarnLine"] = Solid("#50FBBF24");
        resources["BadText"] = Solid("#FECACA");
        resources["BadWash"] = Solid("#26F87171");
        resources["BadLine"] = Solid("#50F87171");
        resources["InfoText"] = Solid("#BAE6FD");
        resources["DangerBg"] = Solid(Alpha(Parse("#2A1820"), 0xE6));
        resources["DangerLine"] = Solid("#5A2A33");
    }

    private static bool _windowHook;

    /// <summary>Pose ou retire le fond acrylique sur les fenêtres ouvertes, et sur celles qui s'ouvriront.</summary>
    private static void RefreshWindows()
    {
        if (!GlassBackdrop.Supported || Application.Current == null) return;
        if (!_windowHook)
        {
            _windowHook = true;
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
            {
                if (Shown == "verre" && sender is Window w) GlassBackdrop.Set(w, true);
            }));
        }
        foreach (Window w in Application.Current.Windows)
            if (w.IsLoaded) GlassBackdrop.Set(w, Shown == "verre");
    }
}
