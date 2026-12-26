using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using Microsoft.Win32;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Sécurité : un bandeau avec l'état des quatre protections, l'anti-pub et ses listes, les trois protections
/// anti pop-up, les règles du gardien, les dernières fenêtres fermées, puis le périmètre et les limites.
/// </summary>
public sealed class SecurityView : UserControl
{
    private SecurityOptions Sec => App.Settings.Security;

    private readonly MediaHero _hero = new("Protections");
    private readonly Button _adButton;
    private readonly TextBlock _adButtonText;
    private readonly TextBlock _shieldGlyph = new(), _shieldMark = new();
    private readonly StackPanel _states = new() { VerticalAlignment = VerticalAlignment.Center };

    private readonly CheckBox _ad = new();
    private readonly TextBlock _adStatus = new() { FontSize = 11.8, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
    private readonly StackPanel _lists = new();
    private readonly CheckBox _winAds = new(), _browser = new(), _guard = new();
    private readonly StackPanel _rules = new();
    private readonly TextBlock _blockedTitle = new() { FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _blocked = new();
    private bool _adBusy;

    private readonly TextBlock _ytPill = new() { FontSize = 10.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _ytPillBox = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 3, 9, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _ytStep1 = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
    private readonly Button _ytPrepare, _ytFolder, _ytCopy;
    private readonly WrapPanel _ytBrowsers = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly Border _ytTile;
    private bool _ytActive;
    private readonly StackPanel _ytBridge = new() { Margin = new Thickness(0, 0, 0, 8) };

    public SecurityView()
    {
        // ── Bandeau ──
        _hero.Title.Text = "Protections";
        _hero.Desc.Text = "Protections réelles et réversibles, avec leur périmètre et leurs limites indiqués sans détour. Chacune se coupe d'un clic.";
        _adButton = Button("\uEA18", "Activer l'anti-pub", "PrimaryButton", async () => { _ad.IsChecked = !App.AdBlock.IsActive; await ApplyAdBlockAsync(_ad.IsChecked == true); }, out _adButtonText);
        _adButton.Padding = new Thickness(14, 8, 16, 8);
        _adButton.Margin = new Thickness(0, 0, 8, 0);
        _hero.Buttons.Children.Add(_adButton);
        _hero.Buttons.Children.Add(MediaHero.SmallButton("\uE8A5", "Voir le fichier hosts", OpenHosts, out _));
        _shieldGlyph.Text = "\uEA18";
        _shieldGlyph.FontFamily = Res<FontFamily>("IconFont");
        _shieldGlyph.FontSize = 104;
        _shieldMark.FontFamily = Res<FontFamily>("IconFont");
        _shieldMark.FontSize = 30;
        _shieldMark.FontWeight = FontWeights.Bold;
        var shield = new Grid { Width = 120, Height = 120, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 30, 0),
            Children = { _shieldGlyph.Tweak(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }),
                         _shieldMark.Tweak(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }) } };
        _hero.Right.Child = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { shield, _states } };

        // ── Anti-pub ──
        Switch(_ad, "Anti-pub");
        _ad.Click += async (_, _) => await ApplyAdBlockAsync(_ad.IsChecked == true);
        var adHead = Header("Anti-pub", null);
        DockPanel.SetDock(_ad, Dock.Right);
        adHead.Children.Insert(0, _ad);
        var adButtons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0), Children =
        {
            Small("\uE71B", "Ajouter une liste par URL", async () => await AddUrlAsync()),
            Small("\uE8B5", "Importer un fichier", async () => await AddFileAsync()),
            Small("\uE73E", "Liste blanche (exceptions)", async () => await WhitelistAsync()),
        } };
        var adCard = Card(adHead, new StackPanel { Children = {
            Dim("Bloque les domaines des listes pour tout le système (navigateurs, jeux, applications) via le fichier hosts de Windows.", 11.8), _adStatus, _lists, adButtons } }, new Thickness(0, 0, 6, 0));

        // ── Anti pop-up ──
        var popHead = Header("Anti pop-up", null);
        var popNote = Dim("chacune restaurable", 11.5);
        popNote.TextWrapping = TextWrapping.NoWrap;
        popNote.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(popNote, Dock.Right);
        popHead.Children.Insert(0, popNote);
        _winAds.Click += (_, _) => WinAdsClick();
        _browser.Click += (_, _) => BrowserClick();
        _guard.Click += (_, _) => GuardClick();
        var popCard = Card(popHead, new StackPanel { Children =
        {
            Protection("\uE770", "Suggestions et publicités de Windows", "Démarrer, Paramètres, Explorateur, écran « Terminons la configuration ». Compte Windows courant.",
                "Désactive les « conseils et astuces », suggestions du menu Démarrer et de Paramètres, promotions de l'Explorateur, écran « Terminons la configuration » et installations d'applications promues. Compte Windows courant ; certains réglages prennent effet à la prochaine ouverture de session.", _winAds, true),
            Protection("\uE774", "Pop-ups et notifications des sites web", "Chrome, Edge, Brave et Firefox. Administrateur requis ; le navigateur affiche « Géré par votre organisation ».",
                "Applique une stratégie à Chrome, Edge, Brave et Firefox : fenêtres pop-up des sites bloquées et demandes « Autoriser les notifications » refusées d'office (principale source de pop-ups indésirables). Administrateur requis ; le navigateur affichera « Géré par votre organisation » et doit être redémarré.", _browser, false),
            Protection("\uE8A7", "Gardien de fenêtres", "Ferme dès leur apparition les fenêtres qui correspondent à vos règles, tant qu'AstraHub est ouvert.",
                "Ferme automatiquement, dès leur apparition, les fenêtres d'applications qui correspondent à vos règles (nom du processus et/ou texte du titre). Actif tant qu'AstraHub est ouvert, y compris réduit.", _guard, false),
        } }, new Thickness(6, 0, 0, 0));

        // ── AstraBlocker ──
        _ytPrepare = Small("\uE8F4", "Préparer l'extension", PrepareYouTube, primary: true);
        _ytFolder = Small("\uE838", "Ouvrir le dossier", () => Try(AstraBlocker.OpenFolder));
        _ytCopy = Small("\uE8C8", "Copier le chemin du dossier", CopyYouTubeFolder);
        _ytPillBox.Child = _ytPill;
        DockPanel.SetDock(_ytPillBox, Dock.Right);
        var ytHead = Header("AstraBlocker", null);
        ytHead.Children.Insert(0, _ytPillBox);
        _ytTile = Tile("\uE714", false);
        _ytTile.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(_ytTile, Dock.Left);
        var ytIntro = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Children = { _ytTile, Dim("L'extension maison d'AstraHub pour Chrome, Edge et Brave. Elle bloque dans le navigateur ce que le fichier hosts ne peut pas toucher, "
            + "et les pages que vous visitez ne sont envoyées nulle part.", 11.8) } };
        var ytSteps = new StackPanel { Children =
        {
            ytIntro,
            _ytBridge,
            new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 4, 0, 6), Children =
            {
                Feature("\uE714", "Pubs YouTube et Shorts", "Vidéos sans pub, Shorts sponsorisés sautés"),
                Feature("\uE774", "Pubs de tous les sites", "Vos listes, sous-domaines compris"),
                Feature("\uE8A7", "Anti pop-up intelligent", "Rien ne s'ouvre sans un vrai clic"),
                Feature("\uE7ED", "Notifications refusées", "Sauf si vous cliquez pour les demander"),
                Feature("\uE9D9", "Détecteur qui apprend", "Reconnaît les pubs inconnues et bloque leur régie"),
                Feature("\uE7A8", "Bloquer un élément", "Un clic sur ce qui reste, bloqué pour de bon"),
                Feature("\uE71B", "Traceurs bloqués", "Mesure d'audience et pixels coupés, liens nettoyés"),
                Feature("\uE72E", "Cookies refusés", "« Tout refuser » cliqué pour vous sur les bandeaux courants"),
                Feature("\uEB9D", "Sponsors passés", "Les passages sponsorisés des vidéos YouTube sont sautés"),
                Feature("\uE730", "Bouclier anti-arnaque", "Vous prévient avant un site d'arnaque connu"),
            } },
            Step(1, "Préparer l'extension", _ytStep1, new WrapPanel { Margin = new Thickness(0, 8, 0, 0), Children = { _ytPrepare, _ytFolder } }),
            Step(2, "Ouvrir la page des extensions", Dim("Puis activez « Mode développeur » en haut à droite de la page.", 11.5).Tweak(t => t.Margin = new Thickness(0, 2, 0, 0)), _ytBrowsers),
            Step(3, "Charger l'extension non empaquetée", Dim("Cliquez sur « Charger l'extension non empaquetée » et choisissez le dossier de l'extension. Laissez le mode développeur activé, puis épinglez l'icône AstraBlocker pour voir ce qui est bloqué.", 11.5).Tweak(t => t.Margin = new Thickness(0, 2, 0, 0)),
                new WrapPanel { Margin = new Thickness(0, 8, 0, 0), Children = { _ytCopy } }),
        } };
        var ytLimits = new StackPanel { Margin = new Thickness(22, 0, 0, 0), Children =
        {
            Limit("Ce que ça bloque", "Good", "YouTube : les pubs des vidéos, de l'accueil et de la recherche, les Shorts sponsorisés et les promos (Premium, produits, billets). "
                + "Partout : les régies et les domaines de vos listes actives, sous-domaines compris, même avec le « DNS sécurisé » ; les emplacements de pub vides sont repliés. "
                + "Pop-ups : fenêtres ouvertes sans vrai clic ou par un calque invisible, liens détournés, pop-unders, onglets de régies, page rouverte en double par une régie (tab-under), onglets des « murs de pubs » (« 5 publicités à passer » : le site compte la pub comme bloquée, rien ne s'ouvre), redirection de l'onglet juste après un pop-up, "
                + "fenêtres « désactivez votre bloqueur » et demandes de notifications sans clic. "
                + "Détecteur : les pubs des régies inconnues sont reconnues à leur forme (formats de bannière, vignettes sponsorisées qui passent par un traceur, fausses notifications flottantes) et à leur comportement (pop-up forcé) ; "
                + "la régie prise sur le fait est apprise et ne se charge plus sur ce site, puis partout dès qu'elle est vue sur deux sites. Ce qui reste se retire d'un clic avec « Bloquer un élément » dans l'icône AstraBlocker. "
                + "Traceurs : la mesure d'audience, l'enregistrement des sessions et les pixels publicitaires (Google Analytics, Meta, Hotjar, Clarity…) n'envoient plus rien ; leurs scripts dont les sites ont besoin restent chargés, pour ne rien casser. "
                + "Liens : les paramètres de pistage des campagnes, des clics de pub et des réseaux sociaux sont retirés de l'adresse avant l'ouverture de la page. "
                + "Cookies : sur les bandeaux des gestionnaires courants (OneTrust, Didomi, Cookiebot, Sourcepoint, Quantcast, Usercentrics, Axeptio, tarteaucitron…), « Tout refuser » est cliqué pour vous ; jamais « Accepter ». "
                + "Twitch : quand une pub est collée dans un direct, la même image est redemandée sans la pub ; si Twitch n'en donne aucune, la pub passe sans le son. "
                + "Sponsors : les passages viennent de SponsorBlock (sponsor.ajay.app), qui reçoit un code commun à beaucoup de vidéos, jamais la vidéo regardée. "
                + "Bouclier : les sites d'arnaque sont comparés sur votre PC, l'adresse visitée n'est pas envoyée. "
                + "Les chiffres de l'extension arrivent dans ce hub par le navigateur lui-même, sans passer par Internet.", 0),
            Limit("Limites", "Warn", "Aucun bloqueur n'arrête toutes les pubs : les sites changent leur code, et une pub peut revenir jusqu'à la prochaine version d'AstraHub. "
                + "Si un site ne marche plus, cliquez sur « Ce site bugue » dans l'icône AstraBlocker, puis, si ça ne suffit pas, coupez AstraBlocker sur ce site depuis son icône dans le navigateur, ou effacez ce qu'il y a appris (« Oublier ce qu'AstraBlocker a appris sur ce site »). "
                + "Une pub d'une régie inconnue peut s'afficher une fois avant d'être apprise. Un lien sponsorisé ouvert dans un nouvel onglet est refermé. "
                + "Un bandeau de cookies sans bouton de refus sur son premier écran reste affiché : à vous de choisir. "
                + "Vos listes et les mises à jour sont prises en compte toutes seules dans la minute, pendant que vous naviguez (à partir d'AstraBlocker 1.4.1 ; avant, redémarrez une fois le navigateur). Sur YouTube, sauter loin dans les premières secondes d'une vidéo peut charger un court instant. "
                + "Firefox n'est pas pris en charge : il n'accepte que les extensions signées.", 0).Tweak(s => s.Margin = new Thickness(0, 12, 0, 0)),
        } };
        var ytBody = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 } } };
        Grid.SetColumn(ytLimits, 1);
        ytBody.Children.Add(ytSteps);
        ytBody.Children.Add(ytLimits);
        var ytCard = Card(ytHead, ytBody, new Thickness(0, 12, 0, 0));

        // ── Règles et fenêtres fermées ──
        var rulesCard = Card(Header("Règles du gardien", null), new StackPanel { Children =
        {
            _rules,
            new WrapPanel { Margin = new Thickness(0, 10, 0, 0), Children =
            {
                Small("\uE710", "Depuis une fenêtre ouverte", RuleFromWindow, primary: true),
                Small("\uE70F", "Règle manuelle", RuleManual),
            } },
        } }, new Thickness(0, 12, 6, 0));
        _blockedTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        var blockedCard = Card(new DockPanel { Margin = new Thickness(0, 0, 0, 6), Children = { _blockedTitle } },
            new ScrollViewer { Content = _blocked, MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }, new Thickness(6, 12, 0, 0));

        // ── Périmètre et limites ──
        var limits = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        for (int i = 0; i < 3; i++) limits.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        limits.Children.Add(Limit("Ce que ça bloque", "Good", "Les domaines des listes actives, pour tout le système (navigateurs, jeux, applications), via le fichier hosts de Windows. Droits administrateur requis.", 0));
        limits.Children.Add(Limit("Ce que ça ne bloque pas", "Warn", "Les pubs servies depuis le même domaine que le contenu (Twitch, Facebook, YouTube… : c'est le rôle d'AstraBlocker, dans le navigateur), les sous-domaines non listés (hosts n'accepte pas les jokers), ni les navigateurs avec « DNS sécurisé » (DNS-over-HTTPS) activé — désactivez-le dans Chrome/Edge/Firefox pour que le filtre s'applique (AstraBlocker n'est pas concerné).", 1));
        limits.Children.Add(Limit("À savoir", "Text", "Redémarrez le navigateur après activation. Un antivirus peut signaler ou annuler la modification du fichier hosts. Une très grande liste (> 100 000 domaines) peut ralentir la résolution DNS.", 2));
        var guardLimit = Dim("Gardien de fenêtres : il ne « devine » pas ce qui est indésirable, il applique vos règles, à des fenêtres d'applications (pas aux onglets ni aux pop-ups internes d'une page web, gérés par AstraBlocker et la protection « sites web »). "
            + "Il envoie une demande de fermeture normale : une application peut l'ignorer, et une fenêtre peut apparaître une fraction de seconde. En mode limité, il ne peut pas fermer les fenêtres de programmes lancés en administrateur. "
            + "Aucune de ces protections ne remplace un antivirus : un logiciel publicitaire installé doit être désinstallé.", 11.8);
        guardLimit.Margin = new Thickness(0, 12, 0, 0);
        var limitsCard = Card(Header("Périmètre et limites", null), new StackPanel { Children = { limits, guardLimit } }, new Thickness(0, 12, 0, 0));

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16), Children = { _hero, Pair(adCard, popCard, new Thickness(0, 14, 0, 0)), ytCard, Pair(rulesCard, blockedCard, new Thickness(0)), limitsCard } };
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        this.Bind<Action>(h => App.Guard.Blocked += h, h => App.Guard.Blocked -= h, () => Dispatcher.BeginInvoke(RefreshBlocked));
        // Retour dans AstraHub après avoir chargé l'extension dans le navigateur : l'état est relu.
        this.Bind<EventHandler>(h => Application.Current.Activated += h, h => Application.Current.Activated -= h, (_, _) => { if (IsVisible) _ = RefreshYouTubeAsync(); });
        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshAll(); };
        RefreshAll();
    }

    // ───────────── Construction ─────────────
    private static Grid Pair(FrameworkElement left, FrameworkElement right, Thickness margin)
    {
        var g = new Grid { Margin = margin };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 320 });
        Grid.SetColumn(right, 1);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

    private static CheckBox Switch(CheckBox c, string name)
    {
        c.Style = Res<Style>("Switch");
        c.VerticalAlignment = VerticalAlignment.Center;
        c.LayoutTransform = new ScaleTransform(0.85, 0.85);
        System.Windows.Automation.AutomationProperties.SetName(c, name);
        return c;
    }

    private static Button Small(string glyph, string text, Action click, bool primary = false)
    {
        var b = Button(glyph, text, primary ? "PrimaryButton" : "GhostButton", click, out _);
        b.Padding = new Thickness(11, 6, 13, 6);
        b.FontSize = 12;
        b.Margin = new Thickness(0, 0, 8, 6);
        return b;
    }

    private static Border Tile(string glyph, bool on)
    {
        var g = Glyph(glyph, 14);
        g.HorizontalAlignment = HorizontalAlignment.Center;
        g.SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent" : "TextDim");
        var t = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Child = g };
        t.SetResourceReference(Border.BackgroundProperty, on ? "AccentWash" : "Raise2");
        return t;
    }

    private static Border Protection(string glyph, string title, string shortText, string tip, CheckBox toggle, bool first)
    {
        Switch(toggle, title);
        toggle.Margin = new Thickness(10, 0, 0, 0);
        var tile = Tile(glyph, false);
        tile.VerticalAlignment = VerticalAlignment.Top;
        toggle.Checked += (_, _) => Paint(tile, true);
        toggle.Unchecked += (_, _) => Paint(tile, false);
        DockPanel.SetDock(tile, Dock.Left);
        DockPanel.SetDock(toggle, Dock.Right);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }, Dim(shortText, 11.2).Tweak(t => t.Margin = new Thickness(0, 2, 0, 0)) } };
        var row = new Border { BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0), Padding = new Thickness(0, 9, 0, 9), Background = Brushes.Transparent, ToolTip = tip, Child = new DockPanel { Children = { tile, toggle, text } } };
        ToolTipService.SetShowDuration(row, 30000);
        row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return row;
    }

    private static Border Feature(string glyph, string title, string text)
    {
        var tile = Tile(glyph, true);
        tile.Width = tile.Height = 28;
        tile.CornerRadius = new CornerRadius(8);
        tile.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(tile, Dock.Left);
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
        {
            new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
            Dim(text, 11).Tweak(t => t.Margin = new Thickness(0, 1, 0, 0)),
        } };
        var b = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 8, 8),
            Child = new DockPanel { Children = { tile, body } } };
        b.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return b;
    }

    private static void Paint(Border tile, bool on)
    {
        tile.SetResourceReference(Border.BackgroundProperty, on ? "AccentWash" : "Raise2");
        ((TextBlock)tile.Child).SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent" : "TextDim");
    }

    private static Border Step(int n, string title, UIElement text, UIElement actions)
    {
        var num = new TextBlock { Text = n.ToString(), FontSize = 11.5, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        num.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var badge = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(4, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top, Child = num };
        badge.SetResourceReference(Border.BackgroundProperty, "AccentWash");
        DockPanel.SetDock(badge, Dock.Left);
        var body = new StackPanel { Children = { new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold }, text, actions } };
        var row = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 4), Child = new DockPanel { Children = { badge, body } } };
        row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return row;
    }

    private static StackPanel Limit(string title, string key, string text, int column)
    {
        var t = new TextBlock { Text = title.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, key);
        var s = new StackPanel { Margin = new Thickness(column == 0 ? 0 : 8, 0, column == 2 ? 0 : 8, 0), Children = { t, Dim(text, 11.8) } };
        Grid.SetColumn(s, column);
        return s;
    }

    private static Border Empty(string text)
    {
        var b = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 4, 0, 0),
            Child = Dim(text, 12).Tweak(t => t.TextAlignment = TextAlignment.Center) };
        b.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return b;
    }

    // ───────────── État ─────────────
    private void RefreshAll()
    {
        RefreshLists();
        _winAds.IsChecked = RegTweaks.IsApplied(PopupTweaks.WindowsAds);
        _browser.IsChecked = RegTweaks.IsApplied(PopupTweaks.Browsers);
        _guard.IsChecked = Sec.GuardEnabled;
        RefreshAdStatus();
        RefreshRules();
        RefreshBlocked();
        _ = RefreshYouTubeAsync();
    }

    /// <summary>Bandeau : nombre de protections actives, bouclier et pastilles d'état.</summary>
    private void RefreshHero()
    {
        int domains = App.AdBlock.ActiveCount();
        var states = new (string Name, bool On)[]
        {
            ("Anti-pub", domains > 0),
            ("Pubs de Windows", _winAds.IsChecked == true),
            ("Pop-ups des sites", _browser.IsChecked == true),
            ("Gardien de fenêtres", _guard.IsChecked == true),
            ("AstraBlocker", _ytActive),
        };
        int on = states.Count(s => s.On);
        _hero.Title.Text = on == 0 ? "Aucune protection active" : on == states.Length ? "Toutes les protections actives" : $"{on} protection{(on > 1 ? "s" : "")} active{(on > 1 ? "s" : "")} sur {states.Length}";
        int ready = Sec.Lists.Where(l => l.Enabled).Sum(l => l.Count);
        _hero.SetMeta(new (string, string?, string?)[]
        {
            domains > 0 ? ("Domaines bloqués", $"{domains:N0}", null) : ("Domaines prêts à bloquer", $"{ready:N0}", null),
            ("Listes", $"{Sec.Lists.Count}", null),
            ("Règles de fenêtre", $"{Sec.Rules.Count}", null),
        }.Concat(App.Guard.BlockedCount > 0 ? new[] { ("Fenêtres fermées", (string?)$"{App.Guard.BlockedCount}", (string?)null) } : Array.Empty<(string, string?, string?)>()));
        _adButtonText.Text = domains > 0 ? "Couper l'anti-pub" : "Activer l'anti-pub";
        _adButton.Style = Res<Style>(domains > 0 ? "GhostButton" : "PrimaryButton");

        _shieldGlyph.SetResourceReference(TextBlock.ForegroundProperty, on > 0 ? "Accent" : "TextDim");
        _shieldMark.Text = on > 0 ? "\uE73E" : "!";
        if (on == 0) _shieldMark.FontFamily = new FontFamily("Segoe UI");
        else _shieldMark.FontFamily = Res<FontFamily>("IconFont");
        _shieldMark.SetResourceReference(TextBlock.ForegroundProperty, on > 0 ? "Good" : "Warn");
        _states.Children.Clear();
        foreach (var (name, active) in states)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, active ? "Good" : "Raise4");
            var t = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            t.Inlines.Add(new Run(name));
            t.Inlines.Add(new Run(active ? " · actif" : " · coupé").Tweak(r => r.SetResourceReference(TextElement.ForegroundProperty, "TextDim")));
            t.SetResourceReference(TextBlock.ForegroundProperty, active ? "Text" : "TextDim");
            _states.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4), Children = { dot, t } });
        }
    }

    // ═════════ Anti-pub ═════════
    private void RefreshLists()
    {
        _lists.Children.Clear();
        foreach (var list in Sec.Lists)
        {
            var toggle = Switch(new CheckBox { IsChecked = list.Enabled }, list.Name);
            toggle.Margin = new Thickness(6, 0, 0, 0);
            toggle.Click += async (_, _) => { list.Enabled = toggle.IsChecked == true; await ListsChangedAsync(); };
            var edit = new Button { Style = Res<Style>("IconButton"), Content = "\uE70F", FontSize = 12, Width = 28, Height = 28, ToolTip = "Modifier la liste", Margin = new Thickness(4, 0, 0, 0) };
            edit.Click += async (_, _) => await EditListAsync(list);
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            bool learned = list.File == BlockerBridge.LearnedListFile;
            if (!learned) right.Children.Add(edit);
            if (!list.BuiltIn)
            {
                var delete = new Button { Style = Res<Style>("IconButton"), Content = "\uE74D", FontSize = 12, Width = 28, Height = 28, ToolTip = "Supprimer la liste", Margin = new Thickness(4, 0, 0, 0) };
                delete.SetResourceReference(ForegroundProperty, "Bad");
                delete.Click += async (_, _) => await DeleteListAsync(list);
                right.Children.Add(delete);
            }
            right.Children.Add(toggle);
            var tile = Tile(learned ? "\uE9D9" : list.SourceUrl.Length > 0 ? "\uE71B" : list.File == "custom.txt" ? "\uE70F" : "\uE8FD", list.Enabled);
            DockPanel.SetDock(tile, Dock.Left);
            DockPanel.SetDock(right, Dock.Right);
            string sub = learned ? $"{list.CountText} · tenue à jour par AstraBlocker (régies vues sur plusieurs sites)"
                : (list.Count == 0 ? "vide · un domaine par ligne" : list.CountText) + (list.BuiltIn ? " · intégrée" : list.SourceUrl.Length > 0 ? " · " + list.SourceUrl : "");
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
            {
                new TextBlock { Text = list.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                Dim(sub, 11.2).Tweak(t => { t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; }),
            } };
            var row = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 8), Child = new DockPanel { Children = { tile, right, text } } };
            row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            _lists.Children.Add(row);
        }
    }

    private void RefreshAdStatus()
    {
        int n = App.AdBlock.ActiveCount();
        _ad.IsChecked = n > 0;
        _adStatus.Text = n > 0 ? $"Actif — {n:N0} domaines bloqués pour tout le système." : "Coupé — filtrage local par le fichier hosts, rien n'est envoyé à un service extérieur.";
        _adStatus.SetResourceReference(TextBlock.ForegroundProperty, n > 0 ? "Good" : "TextDim");
        RefreshHero();
    }

    /// <summary>Applique (ou retire) le bloc dans hosts hors du fil d'interface.</summary>
    private async Task ApplyAdBlockAsync(bool enable, bool quiet = false)
    {
        if (_adBusy) return;
        _adBusy = true;
        _ad.IsEnabled = _adButton.IsEnabled = false;
        _adStatus.Text = enable ? "Mise à jour du fichier hosts…" : "Restauration du fichier hosts…";
        try
        {
            var (ok, message) = await Task.Run(() => enable ? App.AdBlock.Enable(Sec) : App.AdBlock.Disable());
            if (!quiet || !ok) App.Toast(message, !ok);
        }
        finally
        {
            _adBusy = false;
            _ad.IsEnabled = _adButton.IsEnabled = true;
            RefreshAdStatus();
        }
    }

    /// <summary>Après une modification de liste : réapplique si la protection est active.</summary>
    private async Task ListsChangedAsync()
    {
        App.SaveSettings();
        _ = Task.Run(AstraBlocker.UpdateIfPrepared); // listes reprises par AstraBlocker dans la minute (il se recharge de lui-même)
        RefreshLists();
        RefreshHero();
        if (App.AdBlock.IsActive)
        {
            if (Sec.Lists.Any(l => l.Enabled && l.Count > 0)) await ApplyAdBlockAsync(true, quiet: true);
            else await ApplyAdBlockAsync(false);
        }
    }

    private async Task EditListAsync(BlockList list)
    {
        if (list.Count > 20000)
        {
            Dialogs.Info(list.Name, "Cette liste est trop volumineuse pour être modifiée ici. Désactivez-la, ou ajoutez vos exceptions dans la liste blanche.");
            return;
        }
        string? text = Dialogs.EditText(list.Name, "Un domaine par ligne (les lignes commençant par # sont des commentaires). Les formats « 0.0.0.0 domaine » et « ||domaine^ » sont acceptés.",
            App.AdBlock.ReadList(list), multiline: true);
        if (text == null) return;
        App.AdBlock.WriteList(list, text);
        App.Toast($"{list.Name} : {list.Count:N0} domaines valides.");
        await ListsChangedAsync();
    }

    private async Task DeleteListAsync(BlockList list)
    {
        if (list.BuiltIn) return;
        if (!Dialogs.Confirm("Supprimer la liste", $"Supprimer la liste « {list.Name} » ?", "Supprimer", true)) return;
        App.AdBlock.DeleteList(list);
        Sec.Lists.Remove(list);
        await ListsChangedAsync();
    }

    private async Task AddUrlAsync()
    {
        string? url = Dialogs.EditText("Ajouter une liste par URL",
            "Adresse https d'une liste au format hosts ou « un domaine par ligne ». Une liste publique reconnue est proposée par défaut ; elle est téléchargée une seule fois.",
            AdBlockService.SuggestedListUrl);
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            App.Toast("Téléchargement de la liste…");
            string name = Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ? $"Liste {uri.Host}" : "Liste externe";
            var list = await App.AdBlock.ImportUrlAsync(name, url.Trim());
            Sec.Lists.Add(list);
            App.Toast($"{list.Name} ajoutée : {list.Count:N0} domaines.");
            await ListsChangedAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Import de liste", ex);
            App.Toast("Import impossible : " + ex.Message, true);
        }
    }

    private async Task AddFileAsync()
    {
        var dlg = new OpenFileDialog { Title = "Liste de domaines", Filter = "Fichiers texte (*.txt;*.hosts;*.list)|*.txt;*.hosts;*.list|Tous les fichiers (*.*)|*.*" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var list = App.AdBlock.ImportText(Path.GetFileNameWithoutExtension(dlg.FileName), await File.ReadAllTextAsync(dlg.FileName));
            Sec.Lists.Add(list);
            App.Toast($"{list.Name} ajoutée : {list.Count:N0} domaines.");
            await ListsChangedAsync();
        }
        catch (Exception ex) { App.Toast("Import impossible : " + ex.Message, true); }
    }

    private async Task WhitelistAsync()
    {
        string? text = Dialogs.EditText("Liste blanche", "Domaines à ne jamais bloquer, un par ligne. Utile si un site ou un jeu ne fonctionne plus correctement.",
            App.AdBlock.ReadWhitelist(), multiline: true);
        if (text == null) return;
        App.AdBlock.WriteWhitelist(text);
        await ListsChangedAsync();
    }

    private static void OpenHosts()
    {
        try { Process.Start(new ProcessStartInfo(Admin.Notepad, $"\"{AdBlockService.HostsPath}\"") { UseShellExecute = true }); }
        catch (Exception ex) { App.Toast(ex.Message, true); }
    }

    // ═════════ AstraBlocker ═════════
    /// <summary>État de l'extension : dossier prêt, navigateurs installés et chargement (lecture seule des préférences).</summary>
    private async Task RefreshYouTubeAsync()
    {
        // Dossier d'AstraHub, ou copie que l'utilisateur a déplacée et chargée ailleurs (tenue à jour elle aussi).
        var (prepared, home) = await Task.Run(() => (AstraBlocker.IsInstalled, AstraBlocker.Home));
        var found = await Task.Run(() => AstraBlocker.Browsers().Select(b => (Browser: b, State: prepared ? AstraBlocker.StateIn(b) : AstraBlocker.State.Absent)).ToList());

        _ytStep1.Text = prepared ? $"Prête (version {ExtensionVersion.ReadIn(home) ?? AstraBlocker.Version}) dans {home}" : "AstraHub écrit l'extension dans son dossier de données. Rien n'est téléchargé.";
        _ytStep1.SetResourceReference(TextBlock.ForegroundProperty, prepared ? "Good" : "TextDim");
        _ytPrepare.Visibility = prepared ? Visibility.Collapsed : Visibility.Visible;
        _ytFolder.Visibility = prepared ? Visibility.Visible : Visibility.Collapsed;
        _ytCopy.IsEnabled = prepared;

        _ytBrowsers.Children.Clear();
        foreach (var (browser, _) in found)
        {
            var b = Small("\uE774", browser.Name, () => Try(() => AstraBlocker.OpenExtensionsPage(browser)));
            b.IsEnabled = prepared;
            b.ToolTip = $"Ouvre {browser.Page} dans {browser.Name}";
            _ytBrowsers.Children.Add(b);
        }
        if (found.Count == 0) _ytBrowsers.Children.Add(Dim("Aucun navigateur compatible trouvé (Chrome, Edge ou Brave).", 11.5));

        var active = found.Where(f => f.State == AstraBlocker.State.Active).Select(f => f.Browser.Name).ToList();
        var off = found.Where(f => f.State == AstraBlocker.State.Disabled).Select(f => f.Browser.Name).ToList();
        _ytActive = active.Count > 0;
        (string text, string key) = active.Count > 0 ? ("ACTIVE · " + string.Join(", ", active).ToUpperInvariant(), "Good")
            : off.Count > 0 ? ("DÉSACTIVÉE · " + string.Join(", ", off).ToUpperInvariant(), "Warn")
            : prepared ? ("PRÊTE · À CHARGER", "Accent") : ("NON INSTALLÉE", "TextDim");
        _ytPill.Text = text;
        _ytPill.SetResourceReference(TextBlock.ForegroundProperty, key);
        _ytPillBox.SetResourceReference(Border.BackgroundProperty, key == "Good" ? "Raise2" : key == "Warn" ? "WarnWash" : key == "Accent" ? "AccentWash" : "Raise2");
        Paint(_ytTile, _ytActive);
        RefreshHero();
        await RefreshBridgeAsync(prepared);
    }

    /// <summary>
    /// Chiffres envoyés par l'extension (pont avec le navigateur), et liste « Régies apprises par AstraBlocker » de
    /// l'anti-pub tenue à jour (réappliquée si elle est cochée et que l'anti-pub est actif).
    /// </summary>
    private async Task RefreshBridgeAsync(bool prepared)
    {
        var snap = await Task.Run(() => { BlockerBridge.RegisterIfPrepared(); return BlockerBridge.Load(); });
        try
        {
            if (BlockerBridge.SyncLearnedList(Sec, App.AdBlock, out var learned))
            {
                App.SaveSettings();
                RefreshLists();
                RefreshHero();
                if (learned!.Enabled && App.AdBlock.IsActive && Admin.IsElevated) await ApplyAdBlockAsync(true, quiet: true);
            }
        }
        catch (Exception ex) { Log.Error("Pont AstraBlocker", ex); }

        _ytBridge.Children.Clear();
        _ytBridge.Visibility = prepared ? Visibility.Visible : Visibility.Collapsed;
        if (!prepared) return;
        if (snap.Navigateurs.Count == 0)
        {
            _ytBridge.Children.Add(Dim("Les chiffres de l'extension s'afficheront ici dès qu'elle aura bloqué quelque chose, une fois le navigateur redémarré après cette mise à jour.", 11.2));
            return;
        }
        foreach (var (name, r) in snap.Navigateurs.OrderByDescending(kv => kv.Value.At))
        {
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 5 };
            foreach (var (value, label) in new[] { (r.Pub, "bloqués"), (r.Popup, "pop-ups stoppés"), (r.Lien, "liens nettoyés"), (r.Cookie, "cookies refusés"), ((long)r.Appris, r.Partout.Count > 0 ? $"régies apprises · {r.Partout.Count} partout" : "régies apprises") })
            {
                var v = new TextBlock { Text = $"{value:N0}", FontSize = 17, FontWeight = FontWeights.SemiBold };
                v.SetResourceReference(TextBlock.ForegroundProperty, "Text");
                var cell = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 6, 8, 7), Margin = new Thickness(0, 0, 6, 0),
                    Child = new StackPanel { Children = { v, Dim(label, 10.5) } } };
                cell.SetResourceReference(Border.BackgroundProperty, "Raise2");
                grid.Children.Add(cell);
            }
            _ytBridge.Children.Add(Dim($"{name} · depuis l'installation · {Ago(r.At)}".ToUpperInvariant(), 10.2).Tweak(t => { t.FontWeight = FontWeights.Bold; t.Margin = new Thickness(0, 4, 0, 4); }));
            _ytBridge.Children.Add(grid);
            if (WeekReport(r) is { } week) _ytBridge.Children.Add(week);
        }
    }

    /// <summary>Bilan des 7 derniers jours (jours donnés par l'extension), une barre par jour, comparé aux 7 jours d'avant.</summary>
    private static FrameworkElement? WeekReport(BlockerBridge.Report r)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var now = BlockerBridge.Sum(r, today, 7);
        long n = now.Pub + now.Popup;
        if (n == 0) return null;
        var before = BlockerBridge.Sum(r, today.AddDays(-7), 7);
        long prev = before.Pub + before.Popup;
        var days = Enumerable.Range(0, 7).Select(i => today.AddDays(i - 6)).Select(d => (d, v: BlockerBridge.Sum(r, d, 1))).ToList();
        double max = Math.Max(1, days.Max(x => x.v.Pub + x.v.Popup));
        var bars = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, Margin = new Thickness(0, 8, 0, 6) };
        foreach (var (d, v) in days)
        {
            var bar = new Border { Height = Math.Max(2, 40 * (v.Pub + v.Popup) / max), CornerRadius = new CornerRadius(3, 3, 0, 0), Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Bottom, Opacity = d == today ? 1 : 0.6 };
            bar.SetResourceReference(Border.BackgroundProperty, "Accent");
            bars.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, ToolTip = $"{d:dddd d MMMM} : {v.Pub:N0} pubs et traceurs, {v.Popup:N0} pop-ups",
                Children = { bar, Dim(d.ToString("ddd"), 10).Tweak(t => t.HorizontalAlignment = HorizontalAlignment.Center) } });
        }
        var parts = new List<string> { $"{now.Pub:N0} pubs et traceurs", $"{now.Popup:N0} pop-ups" };
        if (now.Gagne > 0) parts.Add($"{Span(now.Gagne)} de sponsors passés");
        if (now.Arnaque > 0) parts.Add(now.Arnaque == 1 ? "1 site dangereux arrêté" : $"{now.Arnaque:N0} sites dangereux arrêtés");
        string text = string.Join(" · ", parts);
        if (prev > 0) text += $"\nLes 7 jours d'avant : {prev:N0} éléments bloqués.";
        var box = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 8, 10, 9), Margin = new Thickness(0, 6, 6, 4),
            Child = new StackPanel { Children = { Dim("Vos 7 derniers jours", 10.5), bars, Dim(text, 11.5) } } };
        box.SetResourceReference(Border.BackgroundProperty, "Raise2");
        return box;
    }

    private static string Span(long s) => s < 60 ? $"{s} s" : s < 3600 ? $"{s / 60} min" : $"{s / 3600} h {s % 3600 / 60:00}";

    private static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        if (d.TotalMinutes < 1) return "à l'instant";
        if (d.TotalMinutes < 60) return $"il y a {(int)d.TotalMinutes} min";
        if (d.TotalHours < 24) return $"il y a {(int)d.TotalHours} h";
        return utc.ToLocalTime().ToString("'le' dd/MM 'à' HH:mm");
    }

    private void PrepareYouTube()
    {
        try
        {
            AstraBlocker.Sync();
            App.Toast("Extension prête. Ouvrez la page des extensions de votre navigateur (étape 2).");
        }
        catch (Exception ex) { Log.Error("AstraBlocker", ex); App.Toast("Impossible d'écrire l'extension : " + ex.Message, true); }
        _ = RefreshYouTubeAsync();
    }

    private static void CopyYouTubeFolder()
    {
        try { Clipboard.SetText(AstraBlocker.Home); App.Toast("Chemin copié : collez-le dans la fenêtre « Charger l'extension non empaquetée »."); }
        catch (Exception ex) { App.Toast("Copie impossible : " + ex.Message, true); }
    }

    private static void Try(Action a)
    {
        try { a(); }
        catch (Exception ex) { Log.Error("AstraBlocker", ex); App.Toast(ex.Message, true); }
    }

    // ═════════ Anti pop-up ═════════
    private void WinAdsClick()
    {
        try
        {
            if (_winAds.IsChecked == true)
            {
                RegTweaks.Apply(PopupTweaks.WindowsAds, PopupTweaks.WindowsAdsValues);
                App.Toast("Suggestions et publicités de Windows désactivées (valeurs d'origine sauvegardées).");
            }
            else
            {
                RegTweaks.Restore(PopupTweaks.WindowsAds);
                App.Toast("Réglages Windows d'origine restaurés.");
            }
        }
        catch (Exception ex) { Log.Error("Réglages Windows", ex); App.Toast(ex.Message, true); }
        _winAds.IsChecked = RegTweaks.IsApplied(PopupTweaks.WindowsAds);
        RefreshHero();
    }

    private void BrowserClick()
    {
        if (!Admin.IsElevated)
        {
            App.Toast("Droits administrateur requis pour les stratégies des navigateurs.", true);
            _browser.IsChecked = RegTweaks.IsApplied(PopupTweaks.Browsers);
            return;
        }
        try
        {
            if (_browser.IsChecked == true)
            {
                RegTweaks.Apply(PopupTweaks.Browsers, PopupTweaks.BrowserValues);
                App.Toast("Stratégie appliquée à Chrome, Edge, Brave et Firefox. Redémarrez vos navigateurs.");
            }
            else
            {
                RegTweaks.Restore(PopupTweaks.Browsers);
                App.Toast("Stratégies des navigateurs retirées. Redémarrez vos navigateurs.");
            }
        }
        catch (Exception ex) { Log.Error("Stratégies navigateurs", ex); App.Toast(ex.Message, true); }
        _browser.IsChecked = RegTweaks.IsApplied(PopupTweaks.Browsers);
        RefreshHero();
    }

    private void GuardClick()
    {
        Sec.GuardEnabled = _guard.IsChecked == true;
        App.SaveSettings();
        App.Guard.SetRules(Sec.Rules);
        if (Sec.GuardEnabled)
        {
            App.Guard.Start();
            App.Toast(Sec.Rules.Count == 0 ? "Gardien activé. Ajoutez une règle pour qu'il agisse." : "Gardien de fenêtres activé.");
        }
        else
        {
            App.Guard.Stop();
            App.Toast("Gardien de fenêtres désactivé.");
        }
        RefreshHero();
    }

    // ═════════ Règles du gardien ═════════
    private void RefreshRules()
    {
        _rules.Children.Clear();
        if (Sec.Rules.Count == 0) { _rules.Children.Add(Empty("Aucune règle. Une règle repère une fenêtre par le nom du programme et/ou un texte du titre.")); return; }
        bool first = true;
        foreach (var rule in Sec.Rules.ToList())
        {
            var toggle = Switch(new CheckBox { IsChecked = rule.Enabled }, rule.Summary);
            toggle.Margin = new Thickness(0, 0, 10, 0);
            toggle.Click += (_, _) => { rule.Enabled = toggle.IsChecked == true; App.SaveSettings(); App.Guard.SetRules(Sec.Rules); };
            var delete = new Button { Style = Res<Style>("IconButton"), Content = "\uE74D", FontSize = 12, Width = 28, Height = 28, ToolTip = "Supprimer la règle" };
            delete.SetResourceReference(ForegroundProperty, "Bad");
            delete.Click += (_, _) => { Sec.Rules.Remove(rule); RulesChanged(); };
            DockPanel.SetDock(toggle, Dock.Left);
            DockPanel.SetDock(delete, Dock.Right);
            var row = new Border { BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0), Padding = new Thickness(0, 7, 0, 7),
                Child = new DockPanel { Children = { toggle, delete, new TextBlock { Text = rule.Summary, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = rule.Summary } } } };
            row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            _rules.Children.Add(row);
            first = false;
        }
    }

    private void RulesChanged()
    {
        App.SaveSettings();
        App.Guard.SetRules(Sec.Rules);
        RefreshRules();
        RefreshHero();
    }

    private void RefreshBlocked()
    {
        _blockedTitle.Text = $"DERNIÈRES FENÊTRES FERMÉES ({App.Guard.BlockedCount})";
        _blocked.Children.Clear();
        if (App.Guard.BlockedLog.Count == 0) _blocked.Children.Add(Empty("Aucune fenêtre fermée pendant cette session."));
        foreach (string line in App.Guard.BlockedLog)
            _blocked.Children.Add(Dim(line, 11.5).Tweak(t => { t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; t.Margin = new Thickness(0, 2, 0, 2); t.ToolTip = line; }));
        RefreshHero();
    }

    private void AddRule(PopupRule rule)
    {
        if (!PopupGuard.IsValid(rule))
        {
            App.Toast("Règle refusée : elle est trop large ou vise un processus système protégé.", true);
            return;
        }
        Sec.Rules.Add(rule);
        RulesChanged();
        App.Toast(Sec.GuardEnabled ? "Règle ajoutée." : "Règle ajoutée. Activez le gardien pour qu'elle s'applique.");
    }

    private void RuleFromWindow()
    {
        var win = Dialogs.Pick("Créer une règle depuis une fenêtre ouverte",
            "Choisissez la fenêtre indésirable (elle doit être ouverte en ce moment). Vous pourrez ensuite ajuster le texte du titre à surveiller.",
            PopupGuard.ListWindows());
        if (win == null) return;
        string? title = Dialogs.EditText("Texte du titre à surveiller",
            $"Processus : {win.Process}. Indiquez le texte que le titre doit contenir. Laissez vide pour fermer TOUTES les fenêtres de ce programme.", win.Title);
        if (title == null) return;
        AddRule(new PopupRule { Process = win.Process, TitleContains = title.Trim() });
    }

    private void RuleManual()
    {
        string? process = Dialogs.EditText("Nouvelle règle — processus", "Nom du processus sans « .exe » (exemple : monlogiciel). Laissez vide pour viser tous les programmes.", "");
        if (process == null) return;
        string? title = Dialogs.EditText("Nouvelle règle — titre", "Texte que le titre de la fenêtre doit contenir (3 caractères minimum si aucun processus n'est indiqué).", "");
        if (title == null) return;
        AddRule(new PopupRule { Process = process.Trim(), TitleContains = title.Trim() });
    }
}
