using System.Windows;
using System.Windows.Controls;
using AstraHub.Core;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Libérer la RAM, en discret : un petit bouton sur la carte Mémoire et un autre dans la page Mémoire du Monitoring. Clic droit
/// (ou « … ») : nettoyage profond. Les programmes critiques de Windows et les jeux ne sont jamais touchés.
/// </summary>
internal static class RamCleanup
{
    /// <summary>Dernier résultat, commun aux boutons.</summary>
    public static event Action<RamCleaner.Result>? Done;
    private static bool _busy;

    private const string Tip = "Libérer la RAM : réduit la mémoire des programmes non essentiels. Les programmes critiques de Windows et les jeux ne sont jamais touchés.";

    public static Button SmallButton()
    {
        var b = new Button { Style = Res<Style>("IconButton"), Width = 30, Height = 30, FontSize = 13, Content = "\uEA99", ToolTip = Tip + "\nClic droit : nettoyage profond.", ContextMenu = Menu() };
        System.Windows.Automation.AutomationProperties.SetName(b, "Libérer la RAM");
        b.Click += async (_, _) => { b.IsEnabled = false; try { await Run(); } finally { b.IsEnabled = true; } };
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

    private static async Task Run()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var r = await Task.Run(App.CleanRam);
            string skipped = App.Settings.DeepClean && !r.StandbyPurged && !Admin.IsElevated ? " Nettoyage profond ignoré : administrateur requis." : "";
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
