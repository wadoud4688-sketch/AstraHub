using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Drivers : un bandeau avec le résultat de la recherche (trois sources) et la carte graphique mise en avant, les
/// mises à jour avec leur niveau de confiance, l'installation automatique, les cartes graphiques et les pilotes installés.
/// </summary>
public sealed class DriversView : UserControl
{
    private readonly MediaHero _hero = new("Pilotes");
    private readonly Button _search, _installAll;
    private readonly TextBlock _searchText, _installAllText;
    private readonly Border _reboot;
    private readonly TextBlock _gpuName = new() { FontSize = 19, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _gpuVersion = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
    private readonly Button _gpuSiteButton;
    private readonly TextBlock _gpuSiteText;

    private readonly TextBlock _updatesTitle = new() { FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _updates = new();
    private readonly CheckBox _auto = new();
    private readonly TextBlock _autoState = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(38, 5, 0, 0) };
    private readonly StackPanel _gpus = new();
    private readonly TextBlock _gpuHelp = Dim("", 11.2);
    private readonly TextBlock _installedTitle = new() { FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl _installed = new();

    private (string Vendor, string Url)? _gpuSite;
    private string _state = "Cliquez sur « Rechercher les mises à jour » : Windows Update, le catalogue Microsoft et le site du fabricant sont interrogés pour les composants de ce PC (environ trente secondes).";
    private int _installedCount;
    private bool _busy;

    public DriversView()
    {
        // ── Bandeau ──
        _hero.Title.Text = "Mises à jour des pilotes";
        _search = Button("\uE721", "Rechercher les mises à jour", "PrimaryButton", async () => await SearchAsync(), out _searchText);
        _installAll = Button("\uE896", "Installer les versions stables", "PrimaryButton", async () => await InstallAsync(App.Drivers.AllUpdates.Where(Batchable).ToList()), out _installAllText);
        foreach (var b in new[] { _installAll, _search }) { b.Padding = new Thickness(14, 8, 16, 8); b.Margin = new Thickness(0, 0, 8, 0); }
        _hero.Buttons.Children.Add(_installAll);
        _hero.Buttons.Children.Add(_search);

        var kicker = new TextBlock { Text = "CARTE GRAPHIQUE", FontSize = 10.5, FontWeight = FontWeights.Bold };
        kicker.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        _gpuName.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        _gpuVersion.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        _gpuSiteButton = MediaHero.SmallButton("\uE774", "Page officielle des pilotes", OpenGpuSite, out _gpuSiteText);
        _gpuSiteButton.HorizontalAlignment = HorizontalAlignment.Left;
        _gpuSiteButton.Margin = new Thickness(0, 10, 0, 0);
        _gpuSiteButton.Visibility = Visibility.Collapsed;
        var ring = new Ellipse { Width = 180, Height = 180, StrokeThickness = 22, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -34, -48), Opacity = 0.22 };
        ring.SetResourceReference(Shape.StrokeProperty, "Accent");
        var gpuCard = new Border
        {
            CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Margin = new Thickness(26, 20, 24, 20), ClipToBounds = true,
            Child = new Grid { Children = { ring, new StackPanel { Margin = new Thickness(20, 16, 20, 16), VerticalAlignment = VerticalAlignment.Center, Children = { kicker, _gpuName, _gpuVersion.Tweak(t => t.Margin = new Thickness(0, 6, 0, 0)), _gpuSiteButton } } } },
        };
        gpuCard.SetResourceReference(Border.BackgroundProperty, "AccentWash");
        gpuCard.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        gpuCard.Loaded += (_, _) => GameView.ClipRounded(gpuCard, 16);
        gpuCard.SizeChanged += (_, _) => GameView.ClipRounded(gpuCard, 16);
        _hero.Right.Child = gpuCard;
        _hero.ShowRight(false);

        _reboot = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(16, 11, 16, 11), Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed,
            Child = new TextBlock { Text = "Un pilote vient d'être installé : redémarrez Windows pour terminer son installation.", TextWrapping = TextWrapping.Wrap }.Tweak(t => t.SetResourceReference(TextBlock.ForegroundProperty, "WarnText")) };
        _reboot.SetResourceReference(Border.BackgroundProperty, "WarnWash");
        _reboot.SetResourceReference(Border.BorderBrushProperty, "WarnLine");

        // ── Mises à jour ──
        _updatesTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        var updatesCard = Card(new DockPanel { Margin = new Thickness(0, 0, 0, 4), Children = { _updatesTitle } }, _updates, new Thickness(0, 0, 6, 0));
        updatesCard.VerticalAlignment = VerticalAlignment.Top;

        // ── Automatique ──
        _auto.Style = Res<Style>("Switch");
        _auto.LayoutTransform = new ScaleTransform(0.85, 0.85);
        _auto.VerticalAlignment = VerticalAlignment.Center;
        System.Windows.Automation.AutomationProperties.SetName(_auto, "Installer automatiquement les mises à jour de pilotes");
        _auto.Click += async (_, _) => await AutoClickAsync();
        _autoState.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
        var autoCard = new Border
        {
            Style = Res<Style>("CardBorder"), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(6, 0, 0, 12),
            Child = new StackPanel { Children =
            {
                Line("\uE895", "Installer seul les pilotes stables", _auto),
                Dim("Désactivé par défaut. Une fois activé, AstraHub vérifie à son démarrage, puis toutes les six heures, et installe seul les pilotes stables que Windows Update sélectionne d'office. "
                    + "Les versions bêta, les pilotes facultatifs et ceux du catalogue ou du site du fabricant restent soumis à votre accord.", 11.2).Tweak(t => t.Margin = new Thickness(38, 2, 0, 0)),
                _autoState,
            } },
        };

        // ── Cartes graphiques ──
        _gpuHelp.Margin = new Thickness(0, 8, 0, 0);
        var gpusCard = Card(Header("Cartes graphiques", null), new StackPanel { Children = { _gpus, _gpuHelp } }, new Thickness(6, 0, 0, 0));

        var side = new StackPanel { Children = { autoCard, gpusCard } };
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.55, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 320 });
        Grid.SetColumn(side, 1);
        body.Children.Add(updatesCard);
        body.Children.Add(side);

        // ── Pilotes installés ──
        _installedTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        var installedNote = Dim("pilotes des fabricants (ceux de Microsoft ne sont pas listés)", 11.5);
        installedNote.VerticalAlignment = VerticalAlignment.Center;
        installedNote.TextWrapping = TextWrapping.NoWrap;
        DockPanel.SetDock(installedNote, Dock.Right);
        var installedCard = Card(new DockPanel { Margin = new Thickness(0, 0, 0, 6), Children = { installedNote, _installedTitle } }, _installed, new Thickness(0, 12, 0, 0));

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16), Children = { _reboot, _hero, new Border { Height = 14 }, body, installedCard } };
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        _auto.IsChecked = App.Settings.Drivers.AutoInstall;
        this.Bind<Action>(h => App.Drivers.Changed += h, h => App.Drivers.Changed -= h, () => Dispatcher.BeginInvoke(ShowUpdates));
        IsVisibleChanged += (_, _) => { if (IsVisible) { ShowUpdates(); RefreshAuto(); } };
        Loaded += async (_, _) => await LoadInstalledAsync();
        ShowUpdates();
        RefreshAuto();
    }

    private static DockPanel Line(string glyph, string title, FrameworkElement right)
    {
        var g = Glyph(glyph, 13.5);
        g.HorizontalAlignment = HorizontalAlignment.Center;
        g.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var icon = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Child = g, Margin = new Thickness(0, 0, 10, 0) };
        icon.SetResourceReference(Border.BackgroundProperty, "AccentWash");
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        return new DockPanel { Children = { icon, right, new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap } } };
    }

    private static string GlyphOf(string category) => category.ToLowerInvariant() switch
    {
        var c when c.Contains("graph") || c.Contains("display") || c.Contains("affich") => "\uE7F4",
        var c when c.Contains("réseau") || c.Contains("net") => "\uE839",
        var c when c.Contains("son") || c.Contains("audio") || c.Contains("media") => "\uE767",
        var c when c.Contains("bluetooth") => "\uE702",
        var c when c.Contains("usb") => "\uE88E",
        var c when c.Contains("stockage") || c.Contains("disque") || c.Contains("storage") => "\uEDA2",
        _ => "\uE950",
    };

    // ───────────── Pilotes installés ─────────────
    private async Task LoadInstalledAsync()
    {
        var drivers = await Task.Run(DriverService.Installed);
        _installedCount = drivers.Count;
        _installedTitle.Text = $"PILOTES INSTALLÉS ({drivers.Count})";
        var rows = new List<UIElement>();
        foreach (var d in drivers.OrderBy(d => d.Category).ThenBy(d => d.Device))
        {
            var name = new TextBlock { Text = d.Device, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = d.Device };
            var sub = Dim($"{d.Category} · {d.Provider}", 10.8);
            sub.TextWrapping = TextWrapping.NoWrap;
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            var version = new TextBlock { Text = d.Version, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right };
            version.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Children = { version } };
            if (d.Date is DateTime date) right.Children.Add(Dim(date.ToString("dd/MM/yyyy"), 10.5).Tweak(t => t.TextAlignment = TextAlignment.Right));
            DockPanel.SetDock(right, Dock.Right);
            var line = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 7, 0, 7),
                Child = new DockPanel { Children = { right, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, sub } } } } };
            line.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            rows.Add(line);
        }
        var grid = Options(rows, 2);
        // Pas de trait au-dessus de la première ligne de chaque colonne.
        foreach (var b in rows.Take(2).OfType<Border>()) b.BorderThickness = new Thickness(0);
        _installed.Content = grid;

        var gpus = drivers.Where(d => d.Category == "Carte graphique").OrderByDescending(d => d.Date).ToList();
        var gpu = gpus.FirstOrDefault(g => g.Provider.Contains("Advanced Micro", StringComparison.OrdinalIgnoreCase) || g.Provider.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || g.Provider.Contains("Intel", StringComparison.OrdinalIgnoreCase)) ?? gpus.FirstOrDefault();
        // La carte principale : celle qu'AstraHub surveille (la plus puissante), sinon la plus récente.
        var main = gpus.FirstOrDefault(g => App.Sys.GpuName.Length > 0 && g.Device.Equals(App.Sys.GpuName, StringComparison.OrdinalIgnoreCase)) ?? gpu;
        string gpuName = main?.Device ?? App.Sys.GpuName;
        _gpuSite = DriverService.GpuVendorPage(gpuName);
        bool amdChecked = AmdSite.ProductPage(gpuName) != null;
        _hero.ShowRight(gpuName.Length > 0);
        _gpuName.Text = gpuName.Length > 0 ? gpuName : "Carte graphique";
        _gpuVersion.Text = main == null ? "" : $"Pilote {main.Version}" + (main.Date is DateTime d2 ? $"\ndu {d2:d MMMM yyyy}" : "") + (AmdSite.InstalledVersion(gpuName) is Version v ? $" · AMD Software {v}" : "");
        _gpuSiteButton.Visibility = _gpuSite != null ? Visibility.Visible : Visibility.Collapsed;
        if (_gpuSite != null) _gpuSiteText.Text = $"Page officielle des pilotes {_gpuSite.Value.Vendor}";

        _gpus.Children.Clear();
        foreach (var g in gpus)
        {
            var tile = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 10, 0), Child = Glyph("\uE7F4", 14).Tweak(t => t.HorizontalAlignment = HorizontalAlignment.Center) };
            tile.SetResourceReference(Border.BackgroundProperty, g == main ? "AccentWash" : "Raise2");
            DockPanel.SetDock(tile, Dock.Left);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
            {
                new TextBlock { Text = g.Device, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis },
                Dim($"{g.Version}" + (g.Date is DateTime gd ? $" · {gd:d MMM yyyy}" : "") + $" · {g.Provider}", 11).Tweak(t => { t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; }),
            } };
            _gpus.Children.Add(new DockPanel { Margin = new Thickness(0, 4, 0, 4), Children = { tile, text } });
        }
        _gpuHelp.Text = amdChecked
            ? "La recherche interroge la page officielle AMD de ce modèle et propose toute version plus récente, en signalant les versions « Optional » (non certifiées)."
            : "Pour cette carte, AstraHub ne sait pas lire le site du fabricant : la recherche se limite à Windows Update et au catalogue Microsoft. Le bouton du bandeau ouvre la page officielle.";
        RefreshHeroMeta();
    }

    private void OpenGpuSite()
    {
        if (_gpuSite != null) Admin.OpenInBackground(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), _gpuSite.Value.Url, null);
    }

    private void RefreshHeroMeta() => _hero.SetMeta(new (string, string?, string?)[]
    {
        ("Windows Update", null, "Ce que Windows propose à ce PC"),
        ("Catalogue Microsoft Update", null, "Tout ce que les fabricants y ont publié, même si Windows ne vous le propose pas encore"),
        ("Site du fabricant", null, "Page officielle de votre carte graphique, quand AstraHub sait la lire"),
        ("Pilotes installés", _installedCount > 0 ? $"{_installedCount}" : null, null),
    }.Where(m => m.Item1 != "Pilotes installés" || _installedCount > 0));

    // ───────────── Recherche ─────────────
    private async Task SearchAsync()
    {
        if (_busy) return;
        SetBusy(true, "Recherche…");
        try
        {
            SetState("1/2 — Windows Update…");
            try { await App.Drivers.SearchAsync(); }
            catch (Exception ex) { Log.Error("Recherche Windows Update", ex); App.Toast("Windows Update n'a pas répondu : " + ex.Message, true); }
            SetState("2/2 — Recherche approfondie : catalogue Microsoft et site du fabricant…");
            await App.Drivers.DeepSearchAsync(step => Dispatcher.BeginInvoke(() => SetState("2/2 — " + step)));
            int n = App.Drivers.AllUpdates.Count;
            App.Toast(n == 0 ? "Aucun pilote plus récent trouvé, ni chez Windows Update, ni dans le catalogue Microsoft, ni sur le site du fabricant."
                : $"{n} pilote{(n > 1 ? "s" : "")} plus récent{(n > 1 ? "s" : "")} trouvé{(n > 1 ? "s" : "")}.");
        }
        catch (Exception ex)
        {
            Log.Error("Recherche de pilotes", ex);
            App.Toast("Recherche impossible : " + ex.Message, true);
        }
        finally { SetBusy(false, null); ShowUpdates(); }
    }

    private void SetState(string text) { _state = text; _hero.Desc.Text = text; }

    private void SetBusy(bool busy, string? label)
    {
        _busy = busy;
        _search.IsEnabled = !busy;
        _searchText.Text = busy ? label! : "Rechercher les mises à jour";
        _updates.IsEnabled = !busy;
        _installAll.IsEnabled = !busy;
        if (busy) _hero.Title.Text = label!;
    }

    private static Border Badge(string text, string colorKey)
    {
        var color = ((SolidColorBrush)Res<Brush>(colorKey)).Color;
        return new Border
        {
            CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(0x26, color.R, color.G, color.B)),
            Child = new TextBlock { Text = text, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(color) },
        };
    }

    private static bool IsExternal(DriverUpdate u) => u.Source != DriverUpdate.WindowsUpdate;
    /// <summary>Installable en lot sans avertissement particulier : stable, et pas un installateur de fabricant à suivre à la main.</summary>
    private static bool Batchable(DriverUpdate u) => !u.Unstable && u.Source != DriverUpdate.Amd && (IsExternal(u) || !u.Optional);

    private void ShowUpdates()
    {
        var updates = App.Drivers.AllUpdates;
        _reboot.Visibility = App.Drivers.RebootPending ? Visibility.Visible : Visibility.Collapsed;
        _updates.Children.Clear();
        int batch = updates.Count(Batchable);
        // Bouton principal : installer s'il y a des versions stables, sinon rechercher.
        _installAll.Visibility = batch > 0 ? Visibility.Visible : Visibility.Collapsed;
        _installAll.IsEnabled = !_busy && Admin.IsElevated;
        _installAllText.Text = batch > 1 ? $"Installer les {batch} versions stables" : "Installer la version stable";
        _search.Style = Res<Style>(batch > 0 ? "GhostButton" : "PrimaryButton");
        _search.Padding = batch > 0 ? new Thickness(12, 7, 14, 7) : new Thickness(14, 8, 16, 8);
        _search.FontSize = batch > 0 ? 12.5 : 13;

        if (App.Drivers.LastSearch is not DateTime when)
        {
            _updatesTitle.Text = "MISES À JOUR DISPONIBLES";
            if (!_busy) { _hero.Title.Text = "Mises à jour des pilotes"; _hero.Desc.Text = _state; }
            _updates.Children.Add(Empty("Le pilote le plus récent de chaque composant est cherché à trois endroits. Les versions bêta et « Optional » sont signalées, jamais installées seules."));
            return;
        }
        _updatesTitle.Text = updates.Count == 0 ? "MISES À JOUR DISPONIBLES" : $"MISES À JOUR DISPONIBLES ({updates.Count})";
        if (!_busy)
        {
            _hero.Title.Text = updates.Count == 0 ? "Pilotes à jour" : updates.Count == 1 ? "1 mise à jour trouvée" : $"{updates.Count} mises à jour trouvées";
            _state = updates.Count == 0
                ? $"Aucun pilote plus récent trouvé (recherche de {when:HH:mm} : Windows Update, catalogue Microsoft, site du fabricant)."
                : $"Recherche de {when:HH:mm}. Les versions bêta et « Optional » sont signalées, jamais installées seules." + (Admin.IsElevated ? "" : " Installation indisponible en mode limité : relancez AstraHub en administrateur.");
            _hero.Desc.Text = _state;
        }
        if (updates.Count == 0) { _updates.Children.Add(Empty("Tout est à jour pour les composants de ce PC.")); return; }

        bool first = true;
        foreach (var u in updates)
        {
            var install = new Button { Style = Res<Style>(u.Unstable ? "GhostButton" : "PrimaryButton"), Padding = new Thickness(12, 6, 14, 6), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, IsEnabled = Admin.IsElevated,
                Content = Row(Glyph("\uE896", 13).Tweak(g => g.Margin = new Thickness(0, 0, 7, 0)), new TextBlock { Text = u.Source == DriverUpdate.Amd ? "Télécharger" : "Installer" }) };
            System.Windows.Automation.AutomationProperties.SetAutomationId(install, "Install_" + u.Id);
            install.Click += async (_, _) => await InstallAsync(new[] { u });
            DockPanel.SetDock(install, Dock.Right);

            var g = Glyph(GlyphOf(u.Class), 17);
            g.HorizontalAlignment = HorizontalAlignment.Center;
            g.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            var tile = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top, Child = g };
            tile.SetResourceReference(Border.BackgroundProperty, "Raise2");
            DockPanel.SetDock(tile, Dock.Left);

            var title = new WrapPanel();
            title.Children.Add(new TextBlock { Text = IsExternal(u) && u.Source != DriverUpdate.Amd ? u.Device : u.Title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 420, VerticalAlignment = VerticalAlignment.Center });
            if (u.Unstable) title.Children.Add(Badge(u.Source == DriverUpdate.Amd ? "OPTIONAL · NON CERTIFIÉE" : "BÊTA / PRÉVERSION", "Bad"));
            else if (u.Optional && !IsExternal(u)) title.Children.Add(Badge("FACULTATIF", "Warn"));
            else title.Children.Add(Badge("STABLE", "Good"));

            string details = IsExternal(u)
                ? string.Join("  ·  ", new[] { $"{u.CurrentVersion} → {u.NewVersion}", u.Source, u.Date?.ToString("d MMM yyyy") ?? "", u.Size > 0 ? Fmt.Bytes(u.Size) : "", u.Source == DriverUpdate.Amd ? "" : u.Title }.Where(s => s.Length > 0))
                : u.Details + $"  ·  {u.Source}" + (u.MayReboot ? "  ·  redémarrage possible" : "");
            var text = new StackPanel { Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, Children = { title, Dim(details, 11.5).Tweak(t => t.Margin = new Thickness(0, 3, 0, 0)) } };
            string? note = u.Unstable && u.Source == DriverUpdate.Amd ? "Version « Optional » d'AMD : pas encore certifiée, elle peut être instable."
                : u.Unstable ? "Version non définitive : elle peut être instable."
                : u.Source == DriverUpdate.Catalog ? "Trouvé par recherche approfondie : publié par le fabricant chez Microsoft, mais pas encore proposé à ce PC par Windows Update."
                : u.Optional ? "Windows ne l'installe pas de lui-même : à réserver au cas où ce composant pose un problème." : null;
            if (note != null) text.Children.Add(new TextBlock { Text = note, FontSize = 11.2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) }.Tweak(t => t.SetResourceReference(TextBlock.ForegroundProperty, u.Unstable ? "Bad" : "Warn")));

            var row = new Border { BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0), Padding = new Thickness(0, 10, 0, 10), Child = new DockPanel { Children = { install, tile, text } } };
            row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            _updates.Children.Add(row);
            first = false;
        }
        _updates.Children.Add(Dim("Après un pilote, Windows peut demander un redémarrage. En cas de souci, l'ancien pilote se rétablit dans le Gestionnaire de périphériques.", 11.2).Tweak(t => t.Margin = new Thickness(0, 6, 0, 0)));
    }

    private static Border Empty(string text)
    {
        var b = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), Padding = new Thickness(14), Margin = new Thickness(0, 4, 0, 2),
            Child = Dim(text, 12).Tweak(t => t.TextAlignment = TextAlignment.Center) };
        b.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return b;
    }

    // ───────────── Installation ─────────────
    /// <summary>Confirmation explicite, avec avertissement pour tout ce qui n'est pas une version stable proposée d'office, puis installation.</summary>
    private async Task InstallAsync(IReadOnlyList<DriverUpdate> updates)
    {
        if (_busy || updates.Count == 0) return;
        if (!Admin.IsElevated) { App.Toast("Droits administrateur requis pour installer un pilote.", true); return; }

        var message = new System.Text.StringBuilder();
        message.AppendLine(updates.Count == 1 ? "Installer ce pilote ?" : $"Installer ces {updates.Count} pilotes ?");
        foreach (var u in updates) message.AppendLine("• " + (IsExternal(u) ? $"{u.Device} : {u.CurrentVersion} → {u.NewVersion} ({u.Source})" : u.Title));
        bool risky = false;
        if (updates.Any(u => u.Unstable && u.Source == DriverUpdate.Amd))
        {
            risky = true;
            message.AppendLine().AppendLine("ATTENTION — VERSION « OPTIONAL » D'AMD : elle n'est pas certifiée WHQL, c'est l'équivalent d'une bêta. Elle peut provoquer des plantages, des écrans noirs ou des pertes de performances.");
        }
        if (updates.Any(u => u.Unstable && u.Source != DriverUpdate.Amd))
        {
            risky = true;
            message.AppendLine().AppendLine("ATTENTION — VERSION BÊTA OU PRÉVERSION : ce pilote n'est pas une version définitive. Il peut provoquer des plantages, des écrans noirs ou des pertes de performances.");
        }
        if (updates.Any(u => u.Source == DriverUpdate.Catalog))
        {
            risky = true;
            message.AppendLine().AppendLine("RECHERCHE APPROFONDIE : ce pilote vient du catalogue Microsoft Update, où le fabricant l'a publié, mais Windows Update ne le propose pas encore à ce PC. AstraHub a vérifié que le paquet déclare bien ce composant et ce Windows, et contrôlera son empreinte ; Windows garde le dernier mot à l'installation.");
        }
        if (updates.Any(u => u.Optional && !IsExternal(u)))
        {
            risky = true;
            message.AppendLine().AppendLine("PILOTE FACULTATIF : Windows ne l'installe pas de lui-même. Il peut être plus ancien que votre pilote actuel, ou viser un problème précis.");
        }
        if (updates.Any(u => u.Source == DriverUpdate.Amd))
            message.AppendLine().AppendLine("L'installateur officiel AMD (plusieurs centaines de Mo) sera téléchargé depuis drivers.amd.com, sa signature vérifiée, puis ouvert : c'est lui qui installe le pilote.");
        foreach (var u in updates.Where(u => !u.EulaAccepted && u.EulaText.Length > 0))
            message.AppendLine().AppendLine($"Contrat de licence de « {u.Title} » (accepté si vous confirmez) :").AppendLine(u.EulaText.Length > 900 ? u.EulaText[..900] + "…" : u.EulaText);
        message.AppendLine().Append("Un redémarrage peut être nécessaire. En cas de souci, un pilote se rétablit dans le Gestionnaire de périphériques (Propriétés du composant → Pilote → Restaurer le pilote).");
        if (!Dialogs.Confirm(risky ? "Installation d'un pilote : à lire avant de confirmer" : "Installation de pilotes", message.ToString(), risky ? "Installer quand même" : "Installer", danger: risky)) return;

        SetBusy(true, "Installation…");
        var lines = new List<string>();
        bool success = true;
        void Step(string s) => Dispatcher.BeginInvoke(() => SetState(s));
        try
        {
            var fromWindowsUpdate = updates.Where(u => !IsExternal(u)).Select(u => u.Id).ToList();
            if (fromWindowsUpdate.Count > 0)
            {
                var result = await App.Drivers.InstallAsync(fromWindowsUpdate, Step);
                lines.AddRange(result.Lines); success &= result.Success;
            }
            foreach (var u in updates.Where(IsExternal))
            {
                var result = await App.Drivers.InstallExternalAsync(u, Step);
                lines.AddRange(result.Lines); success &= result.Success;
            }
            App.Toast(string.Join("  ", lines), !success);
        }
        catch (Exception ex)
        {
            Log.Error("Installation de pilotes", ex);
            App.Toast("Installation impossible : " + ex.Message, true);
        }
        finally { SetBusy(false, null); ShowUpdates(); _ = LoadInstalledAsync(); }
    }

    // ───────────── Mode automatique ─────────────
    private void RefreshAuto()
    {
        var o = App.Settings.Drivers;
        _auto.IsChecked = o.AutoInstall;
        _autoState.Text = !o.AutoInstall ? "" : !Admin.IsElevated ? "Activé, mais inactif en mode limité (droits administrateur requis)."
            : o.LastAutoCheck.Year > 2000 ? $"Activé — dernière vérification le {o.LastAutoCheck:dd/MM à HH:mm}." : "Activé — première vérification en cours ou au prochain démarrage.";
        _autoState.Visibility = _autoState.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task AutoClickAsync()
    {
        bool wanted = _auto.IsChecked == true;
        if (wanted && !Dialogs.Confirm("Installation automatique des pilotes",
                "AstraHub installera seul, sans vous demander, les mises à jour de pilotes stables que Windows Update sélectionne d'office.\n\nLes versions bêta, les pilotes facultatifs et ceux trouvés par recherche approfondie (catalogue Microsoft, site du fabricant) resteront soumis à votre accord. Un pilote, même stable, peut modifier le comportement d'un composant ; un redémarrage peut être demandé.",
                "Activer"))
        {
            _auto.IsChecked = false;
            return;
        }
        App.Settings.Drivers.AutoInstall = wanted;
        App.SaveSettings();
        RefreshAuto();
        if (wanted) await App.RunDriverAutoUpdateAsync();
        RefreshAuto();
    }
}
