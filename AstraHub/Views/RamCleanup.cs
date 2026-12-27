using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Libérer la RAM, en discret : un petit bouton dans la case Mémoire de l'accueil (nettoyage profond d'office), un sur la carte
/// Mémoire et un autre dans la page Mémoire du Monitoring. Dans le Monitoring, clic droit (ou « … ») : nettoyage profond. Les programmes critiques de Windows et les jeux ne sont jamais touchés.
/// </summary>
internal static class RamCleanup
{
    /// <summary>Dernier résultat, commun aux boutons.</summary>
    public static event Action<RamCleaner.Result>? Done;
    private static bool _busy;
    /// <summary>Le nettoyage ; les contrôles mettent le leur, pour ne jamais vider la vraie mémoire.</summary>
    internal static Func<bool, RamCleaner.Result> Clean = App.CleanRam;

    private const string Tip = "Libérer la RAM : réduit la mémoire des programmes non essentiels. Les programmes critiques de Windows et les jeux ne sont jamais touchés.";

    private const string Deep = "Libérer la RAM, nettoyage profond : réduit la mémoire des programmes non essentiels et vide le cache de fichiers. Les programmes critiques de Windows et les jeux ne sont jamais touchés.";

    public static Button SmallButton()
    {
        var b = new Button { Style = Res<Style>("IconButton"), Width = 30, Height = 30, FontSize = 13, Content = "\uEA99", ToolTip = Tip + "\nClic droit : nettoyage profond.", ContextMenu = Menu() };
        System.Windows.Automation.AutomationProperties.SetName(b, "Libérer la RAM");
        b.Click += async (_, _) => { b.IsEnabled = false; try { await Run(); } finally { b.IsEnabled = true; } };
        return b;
    }

    /// <summary>Case Mémoire de l'accueil : un clic, nettoyage profond. Le balai balaie tant que ça travaille.</summary>
    public static Button HomeButton()
    {
        var sweep = new RotateTransform();
        var broom = Glyph("\uEA99", 15).Tweak(t => { t.RenderTransform = sweep; t.RenderTransformOrigin = new Point(.5, .2); });
        var b = new Button { Style = Res<Style>("IconButton"), Width = 32, Height = 32, BorderThickness = new Thickness(0), Foreground = Brushes.White, Content = broom, VerticalAlignment = VerticalAlignment.Center, ToolTip = Deep };
        b.SetResourceReference(Control.BackgroundProperty, "AccentGradient");   // gris sur gris, il ne se remarquait pas
        System.Windows.Automation.AutomationProperties.SetName(b, "Libérer la RAM");
        b.Click += async (_, e) =>
        {
            e.Handled = true;   // sinon le clic remonte à la case, qui ouvre le Monitoring
            b.IsEnabled = false;
            if (PopupMotion.Enabled)
                sweep.Loop(RotateTransform.AngleProperty, new DoubleAnimation(-16, 16, TimeSpan.FromMilliseconds(170)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            try { await Run(deep: true); }
            finally { b.IsEnabled = true; sweep.Loop(RotateTransform.AngleProperty, null); }
        };
        return b;
    }

    /// <summary>Bouton avec son texte, et « … » pour les options.</summary>
    public static StackPanel LabelledButton()
    {
        var clean = PerfParts.Button("\uEA99", "Libérer la RAM", "GhostButton", () => { }, out var label);
        clean.Padding = new Thickness(13, 7, 15, 7);
        clean.Margin = new Thickness(0, 0, 6, 0);
        clean.ToolTip = Tip;
        clean.Click += async (_, _) =>
        {
            clean.IsEnabled = false;
            label.Text = "Libération…";
            try { await Run(); }
            finally { clean.IsEnabled = true; label.Text = "Libérer la RAM"; }
        };
        var more = new Button { Style = Res<Style>("IconButton"), Content = "\uE712", ToolTip = "Options", ContextMenu = Menu(), VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(more, "Options de libération de la RAM");
        more.Click += (_, _) => { more.ContextMenu.PlacementTarget = more; more.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; more.ContextMenu.IsOpen = true; };
        return Row(clean, more).Tweak(r => r.VerticalAlignment = VerticalAlignment.Top);
    }

    private static ContextMenu Menu()
    {
        var menu = new ContextMenu { Style = Res<Style>("DarkMenu") };
        var deep = new MenuItem { Style = Res<Style>("DarkMenuItem"), Header = "Nettoyage profond",
            ToolTip = "Vide aussi le cache de fichiers gardé en mémoire. Libère davantage, mais les programmes relisent ensuite leurs fichiers depuis le disque. Administrateur requis." };
        deep.Click += (_, _) =>
        {
            App.Settings.DeepClean = !App.Settings.DeepClean;
            App.SaveSettings();
            if (App.Settings.DeepClean && !Admin.IsElevated) App.Toast("Le nettoyage profond nécessite les droits administrateur.", true);
            else App.Toast(App.Settings.DeepClean ? "Nettoyage profond activé pour la prochaine libération." : "Nettoyage profond coupé.");
        };
        menu.Items.Add(deep);
        menu.Opened += (_, _) => deep.Tag = App.Settings.DeepClean ? "\uE73E" : "\uE739";   // case cochée ou vide
        return menu;
    }

    private static async Task Run(bool deep = false)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var r = await Task.Run(() => Clean(deep));
            string skipped = (deep || App.Settings.DeepClean) && !r.StandbyPurged && !Admin.IsElevated ? " Nettoyage profond ignoré : administrateur requis." : "";
            App.Toast((r.Freed > 0 ? $"{Fmt.Bytes(r.Freed)} de RAM libérés ({Fmt.Bytes(r.UsedBefore)} → {Fmt.Bytes(r.UsedAfter)})." : "La mémoire était déjà optimisée.") + skipped);
            Done?.Invoke(r);
        }
        catch (Exception ex)
        {
            Log.Error("Nettoyage RAM", ex);
            App.Toast("Échec du nettoyage : " + ex.Message, true);
        }
        finally { _busy = false; }
    }
}
