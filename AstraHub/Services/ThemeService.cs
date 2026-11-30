using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace AstraHub.Services;

/// <summary>Thème : quatre couleurs de base, toutes les autres nuances en sont dérivées.</summary>
public record ThemeDef(string Id, string Name, string Bg, string Card, string Accent, string Accent2);

/// <summary>
/// Thèmes de couleurs. Le thème par défaut est celui de Themes/Theme.xaml ; les autres remplacent ses
/// ressources au niveau de l'application. Themes/Theme.xaml et la fenêtre principale y sont liés par
/// DynamicResource (mise à jour immédiate) ; les pages sont reconstruites par la fenêtre après le changement.
/// </summary>
public static class ThemeService
{
    public const string DefaultId = "nebuleuse";

    public static readonly ThemeDef[] Themes =
    {
        new(DefaultId, "Nébuleuse", "#0A0C12", "#151925", "#7C5CFF", "#22D3EE"),
        new("ocean", "Océan", "#070C16", "#101A2B", "#3B82F6", "#38BDF8"),
        new("emeraude", "Émeraude", "#07100D", "#101C18", "#10B981", "#A3E635"),
        new("braise", "Braise", "#120A0B", "#1F1416", "#FF4D5E", "#FF9F43"),
        new("sakura", "Sakura", "#120A11", "#1F1420", "#F472B6", "#C084FC"),
        new("or", "Or noir", "#0D0B07", "#1A1610", "#F59E0B", "#FDE047"),
        new("graphite", "Graphite", "#0A0A0B", "#171718", "#A1A1AA", "#F4F4F5"),
    };

    public static string Current { get; private set; } = DefaultId;
    public static ThemeDef Get(string id) => Themes.FirstOrDefault(t => t.Id == id) ?? Themes[0];

    private static readonly string[] Keys =
    {
        "Bg0", "Bg1", "Card", "CardAlt", "Field", "Stroke", "TextDim", "Accent", "Accent2", "AccentGradient", "AccentSoft",
        "Raise0", "Raise1", "Raise2", "Raise3", "Raise4", "Raise5", "SidebarBg", "ToastBg", "AccentTint", "AccentWash", "Accent2Wash", "Accent2Line",
        "HeroGradient", "HeroGradient2", "CoverGradient", "GlowA", "GlowB", "AccentGlow", "Accent2Glow"
    };

    public static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Color Mix(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    private static Color Alpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    private static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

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

    /// <summary>Applique le thème à toute l'application. À appeler sur le fil d'interface.</summary>
    public static void Apply(string id)
    {
        var theme = Get(id);
        var resources = Application.Current.Resources;
        Current = theme.Id;
        if (theme.Id == DefaultId)
        {
            foreach (string key in Keys) resources.Remove(key);   // retour aux valeurs de Theme.xaml
            return;
        }

        Color bg = Parse(theme.Bg), card = Parse(theme.Card), accent = Parse(theme.Accent), accent2 = Parse(theme.Accent2);
        Color white = Colors.White, text = Parse("#E9ECF5");
        Color bg1 = Mix(bg, card, 0.35), cardAlt = Mix(card, white, 0.05);
        Color raise1 = Mix(card, bg, 0.12), raise2 = Mix(card, white, 0.07);

        resources["Bg0"] = Solid(bg);
        resources["Bg1"] = Solid(bg1);
        resources["Card"] = Solid(card);
        resources["CardAlt"] = Solid(cardAlt);
        resources["Field"] = Solid(Mix(bg, card, 0.2));
        resources["Stroke"] = Solid(Mix(card, white, 0.09));
        resources["TextDim"] = Solid(Mix(text, card, 0.45));
        resources["Accent"] = Solid(accent);
        resources["Accent2"] = Solid(accent2);
        resources["AccentGradient"] = Linear(new Point(0, 0), new Point(1, 1), (accent, 0), (accent2, 1));
        resources["AccentSoft"] = Linear(new Point(0, 0), new Point(1, 0), (Alpha(accent, 0x3D), 0), (Alpha(accent2, 0x0F), 1));
        resources["Raise0"] = Solid(Mix(bg, card, 0.7));
        resources["Raise1"] = Solid(raise1);
        resources["Raise2"] = Solid(raise2);
        resources["Raise3"] = Solid(Mix(card, white, 0.10));
        resources["Raise4"] = Solid(Mix(card, white, 0.16));
        resources["Raise5"] = Solid(Mix(card, white, 0.27));
        resources["SidebarBg"] = Solid(Alpha(bg1, 0xE6));
        resources["ToastBg"] = Solid(Alpha(cardAlt, 0xF0));
        resources["AccentTint"] = Solid(Mix(card, accent, 0.16));
        resources["AccentWash"] = Solid(Alpha(accent, 0x1F));
        resources["Accent2Wash"] = Solid(Alpha(accent2, 0x1F));
        resources["Accent2Line"] = Solid(Alpha(accent2, 0x40));
        resources["HeroGradient"] = Linear(new Point(0, 0), new Point(1, 1), (Mix(card, accent, 0.22), 0), (card, 0.55), (Mix(card, accent2, 0.16), 1));
        resources["HeroGradient2"] = Linear(new Point(0, 0), new Point(1, 1), (Mix(card, accent2, 0.16), 0), (card, 0.5), (Mix(card, accent, 0.22), 1));
        resources["CoverGradient"] = Linear(new Point(0, 0), new Point(1, 1), (raise2, 0), (raise1, 1));
        resources["GlowA"] = Radial(Alpha(accent, 0x3D), Alpha(accent, 0));
        resources["GlowB"] = Radial(Alpha(accent2, 0x24), Alpha(accent2, 0));
        resources["AccentGlow"] = Glow(accent, 24, 0.6);
        resources["Accent2Glow"] = Glow(accent2, 26, 0.5);
    }
}
