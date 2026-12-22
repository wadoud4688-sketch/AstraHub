using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>
/// Accent : couleurs de base du mode Sombre (fond et carte teintés), et deux accents plus foncés pour le mode Clair,
/// lisibles sur fond blanc.
/// </summary>
public record ThemeDef(string Id, string Name, string Bg, string Card, string Accent, string Accent2, string LightAccent, string LightAccent2);

/// <summary>Mode d'affichage : Sombre, Noir OLED, Clair, ou celui de Windows.</summary>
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
        new("sombre", "Sombre"), new("oled", "Noir OLED"), new("clair", "Clair"), new("auto", "Suivre Windows"),
    };

    /// <summary>Accent choisi.</summary>
    public static string Current { get; private set; } = DefaultId;
    /// <summary>Mode choisi (« auto » compris).</summary>
    public static string Mode { get; private set; } = "sombre";
    /// <summary>Mode réellement affiché : sombre, oled ou clair.</summary>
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
        "DangerBg", "DangerLine",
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
        if (Shown == "sombre" && theme.Id == DefaultId)
        {
            foreach (string key in Keys) resources.Remove(key);   // retour aux valeurs de Theme.xaml
            return;
        }
        Fill(resources, Shown, theme);
    }

    /// <summary>
    /// Palette des pages où l'image du jeu occupe tout le fond : toujours sombre, même en mode Clair, avec des cartes
    /// translucides. À poser sur la page (et sur le dock et la barre du haut en mode Clair), pas sur l'application.
    /// </summary>
    public static ResourceDictionary Night()
    {
        var d = new ResourceDictionary();
        if (IsLight) Fill(d, "sombre", Get(Current));
        bool flat = SystemParameters.HighContrast;   // contraste élevé : cartes opaques
        d["Card"] = Solid(flat ? "#11141F" : "#C411141F");
        d["CardAlt"] = Solid(flat ? "#1B2030" : "#D01B2030");
        d["Raise0"] = Solid(flat ? "#11141F" : "#B811141F");
        d["Stroke"] = Solid("#17FFFFFF");
        d["Text"] = Solid("#E9ECF5");
        d["TextDim"] = Solid("#A3ABC2");
        return d;
    }

    /// <summary>Calcule toutes les couleurs d'un mode et d'un accent dans un dictionnaire.</summary>
    private static void Fill(ResourceDictionary resources, string shown, ThemeDef theme)
    {
        bool light = shown == "clair";
        var (bg, card, accent, accent2) = Preview(shown, theme);
        Color white = Colors.White;
        Color text = light ? Parse("#141722") : shown == "oled" ? Parse("#F3F3F6") : Parse("#E9ECF5");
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
        resources["GlowA"] = Radial(Alpha(accent, light ? (byte)0x1C : shown == "oled" ? (byte)0x26 : (byte)0x3D), Alpha(accent, 0));
        resources["GlowB"] = Radial(Alpha(accent2, light ? (byte)0x14 : shown == "oled" ? (byte)0x18 : (byte)0x24), Alpha(accent2, 0));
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
    }
}
