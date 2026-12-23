using System.Windows;
using AstraHub.Core;
using AstraHub.Models;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace AstraHub.Services;

/// <summary>
/// Icône d'AstraHub dans la zone de notification : double-clic pour ouvrir, clic droit pour le menu
/// (ouvrir, reprendre le dernier jeu, Super Boost, Latency, quitter). Fermer la fenêtre la réduit ici au lieu de quitter l'application.
/// </summary>
public sealed class TrayService : IDisposable
{
    private Forms.NotifyIcon? _icon;
    private Forms.ToolStripMenuItem? _boost, _latency, _resume;
    private Game? _last;
    private bool _hintShown;

    public void Start()
    {
        if (_icon != null) return;
        var font = new Drawing.Font("Segoe UI", 9.75f);
        var menu = new Forms.ContextMenuStrip
        {
            ShowImageMargin = false, ShowCheckMargin = true, Font = font,
            BackColor = Drawing.Color.FromArgb(21, 25, 37), ForeColor = Drawing.Color.FromArgb(233, 236, 245),
            Renderer = new Forms.ToolStripProfessionalRenderer(new DarkColors()) { RoundedEdges = false }
        };
        var open = new Forms.ToolStripMenuItem("Ouvrir AstraHub") { Font = new Drawing.Font(font, Drawing.FontStyle.Bold) };
        open.Click += (_, _) => App.ShowMain();
        // Reprendre : relance le dernier jeu PC joué, sans ouvrir AstraHub (profil et réglages du jeu appliqués comme d'habitude).
        _resume = new Forms.ToolStripMenuItem("Reprendre") { Visible = false };
        _resume.Click += async (_, _) =>
        {
            if (_last is not { } game) return;
            try { await App.Launcher.LaunchAsync(game); }
            catch (Exception ex) { Log.Error("Reprendre depuis la zone de notification", ex); Notify(game.Name, "Lancement impossible : " + ex.Message, error: true); }
        };
        _boost = new Forms.ToolStripMenuItem("Super Boost");
        _boost.Click += async (_, _) => await Toggle("Super Boost", () => App.Boost.NeedsRestore, () => App.Boost.Apply(), () => App.Boost.Restore());
        _latency = new Forms.ToolStripMenuItem("Latency");
        _latency.Click += async (_, _) => await Toggle("Mode Latency", () => App.Latency.IsActive, () => App.Latency.Apply(), () => App.Latency.Restore());
        var quit = new Forms.ToolStripMenuItem("Quitter AstraHub");
        quit.Click += (_, _) => App.Quit();
        menu.Items.AddRange(new Forms.ToolStripItem[] { open, _resume, new Forms.ToolStripSeparator(), _boost, _latency, new Forms.ToolStripSeparator(), quit });
        foreach (Forms.ToolStripItem item in menu.Items) item.ForeColor = menu.ForeColor;
        menu.Opening += (_, _) =>
        {
            Refresh();
            RefreshResume();
        };

        _icon = new Forms.NotifyIcon { Icon = LoadIcon(), ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) App.ShowMain(); };
        _icon.BalloonTipClicked += (_, _) => App.Current?.Dispatcher.BeginInvoke(OnBalloonClicked);
        _icon.BalloonTipClosed += (_, _) => _hintVisible = false;
        App.Boost.Changed += () => App.Current?.Dispatcher.BeginInvoke(Refresh);
        App.Latency.Changed += () => App.Current?.Dispatcher.BeginInvoke(Refresh);
        Refresh();
    }

    private static Drawing.Icon LoadIcon()
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (resource != null) return new Drawing.Icon(resource.Stream, Forms.SystemInformation.SmallIconSize);
        }
        catch (Exception e) { Log.Error("Icône de la zone de notification", e); }
        return Drawing.SystemIcons.Application;
    }

    /// <summary>Coches du menu et info-bulle : état actuel des deux modes.</summary>
    private void Refresh()
    {
        if (_icon == null) return;
        bool boost = App.Boost.IsActive, latency = App.Latency.IsActive;
        _boost!.Checked = boost;
        _latency!.Checked = latency;
        _boost.Text = "Super Boost • " + App.Boost.Label;
        _latency.Text = latency ? "Latency (actif)" : "Latency";
        string text = "AstraHub" + (boost || latency ? " — " + string.Join(" · ", new[] { boost ? "Super Boost" : "", latency ? "Latency" : "" }.Where(s => s.Length > 0)) + " actif" : "");
        _icon.Text = text.Length > 127 ? text[..127] : text;
    }

    // Le dernier jeu n'est nécessaire qu'à l'ouverture du menu, jamais pour l'info-bulle.
    private void RefreshResume()
    {
        _last = LastVisibleGame(App.Library.Snapshot(), App.Play.Sessions, id => SteamStats.Get(id).Last);
        _resume!.Visible = _last != null;
        if (_last != null)
        {
            string name = _last.Name.Replace("&", "&&");
            _resume.Text = "▶  Reprendre : " + (name.Length > 40 ? name[..39] + "…" : name) + (_last.IsRunning ? " (en cours)" : "");
            _resume.Enabled = !_last.IsRunning;
        }
    }

    internal static Game? LastVisibleGame(IEnumerable<Game> games, IEnumerable<PlaySession> sessions, Func<string, DateTime?> steamLast)
    {
        // Même priorité que PlayTracker.LastPlayed, avec un seul parcours du journal.
        var dates = new Dictionary<string, DateTime>();
        foreach (var session in sessions)
            if (session.Key.StartsWith("pc:", StringComparison.Ordinal)) dates[session.Key] = session.Start;
        Game? result = null;
        DateTime newest = default;
        foreach (var game in games)
        {
            if (game.Hidden) continue;
            var last = dates.GetValueOrDefault("pc:" + game.Id);
            if (game.LastPlayed > last) last = game.LastPlayed;
            if (game.SteamAppId.Length > 0 && steamLast(game.SteamAppId) is DateTime steam && steam > last) last = steam;
            if (last > newest) { result = game; newest = last; }
        }
        return result;
    }

    private async Task Toggle(string name, Func<bool> isActive, Action apply, Action restore)
    {
        bool wasActive = isActive();
        try
        {
            await Task.Run(() => { if (wasActive) restore(); else apply(); });
            Notify(name, name == "Super Boost" ? App.Boost.ResultText : wasActive ? "Désactivé : réglages d'origine restaurés." : "Activé.");
        }
        catch (Exception e)
        {
            Log.Error(name + " depuis la zone de notification", e);
            Notify(name, "Échec : " + e.Message, error: true);
        }
        Refresh();
    }

    /// <summary>Remplace l'icône (logo aux couleurs du thème).</summary>
    public void SetIcon(byte[] ico)
    {
        if (_icon == null) return;
        var old = _icon.Icon;
        _icon.Icon = new Drawing.Icon(new MemoryStream(ico), Forms.SystemInformation.SmallIconSize);
        if (old != null && !ReferenceEquals(old, Drawing.SystemIcons.Application)) old.Dispose();
    }

    /// <summary><paramref name="click"/> : ce que fait un clic sur la notification.</summary>
    public void Notify(string title, string text, bool error = false, Action? click = null)
    {
        _hintVisible = false;   // une autre notification remplace le rappel : son clic ne désactive rien
        _click = click;
        _icon?.ShowBalloonTip(3500, title, text, error ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    /// <summary>Première réduction de la session : rappelle où se trouve AstraHub et comment le quitter.</summary>
    public void HintOnce()
    {
        if (_hintShown || !App.Settings.TrayHint || _icon == null) return;
        _hintShown = true;
        Notify("AstraHub reste ouvert", "Il continue ici, dans la zone de notification. Clic droit sur l'icône → « Quitter AstraHub » pour le fermer.\nCliquez sur ce message pour ne plus jamais l'afficher.");
        _hintVisible = true;
    }

    private bool _hintVisible;
    private Action? _click;

    /// <summary>Clic sur une notification : son action, s'il y en a une ; sur le rappel « AstraHub reste ouvert », il ne s'affichera plus.</summary>
    private void OnBalloonClicked()
    {
        if (_click is { } run) { _click = null; run(); return; }
        if (!_hintVisible) return;
        _hintVisible = false;
        App.Settings.TrayHint = false;
        App.SaveSettings();
        Log.Info("Rappel « AstraHub reste ouvert » désactivé (clic sur la notification).");
    }

    public void Dispose()
    {
        if (_icon == null) return;
        _icon.Visible = false;
        _icon.Dispose();
        _icon = null;
    }

    private sealed class DarkColors : Forms.ProfessionalColorTable
    {
        private static readonly Drawing.Color Background = Drawing.Color.FromArgb(21, 25, 37), Hover = Drawing.Color.FromArgb(40, 46, 66), Line = Drawing.Color.FromArgb(46, 53, 74);
        public override Drawing.Color ToolStripDropDownBackground => Background;
        public override Drawing.Color MenuBorder => Line;
        public override Drawing.Color MenuItemBorder => Hover;
        public override Drawing.Color MenuItemSelected => Hover;
        public override Drawing.Color ImageMarginGradientBegin => Background;
        public override Drawing.Color ImageMarginGradientMiddle => Background;
        public override Drawing.Color ImageMarginGradientEnd => Background;
        public override Drawing.Color SeparatorDark => Line;
        public override Drawing.Color SeparatorLight => Background;
        public override Drawing.Color CheckBackground => Drawing.Color.FromArgb(124, 92, 255);
        public override Drawing.Color CheckSelectedBackground => Drawing.Color.FromArgb(124, 92, 255);
        public override Drawing.Color CheckPressedBackground => Drawing.Color.FromArgb(124, 92, 255);
    }
}
