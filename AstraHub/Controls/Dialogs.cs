using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace AstraHub.Controls;

/// <summary>Boîtes de dialogue sombres, construites en code avec les styles du thème.</summary>
public static class Dialogs
{
    private static T Res<T>(string key) => (T)Application.Current.FindResource(key);

    /// <summary>Crée une fenêtre modale au style de l'application.</summary>
    /// <summary>Essais : placer la fenêtre hors de l'écran avant son affichage.</summary>
    public static Action<Window>? Created { get; set; }

    public static Window Shell(string title, UIElement content, double width, out StackPanel buttons)
    {
        var win = new Window
        {
            Title = title,
            Width = width + 48,
            SizeToContent = SizeToContent.Height,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Foreground = Res<Brush>("Text"),
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 13,
            UseLayoutRounding = true,
        };
        var owner = Application.Current.MainWindow;
        if (owner != null && owner.IsLoaded && owner != win) win.Owner = owner;
        else win.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var titleBlock = new TextBlock { Text = title, Style = Res<Style>("H2"), Margin = new Thickness(0, 0, 0, 14) };
        buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var stack = new DockPanel();
        DockPanel.SetDock(titleBlock, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        stack.Children.Add(titleBlock);
        stack.Children.Add(buttons);
        stack.Children.Add(content);

        var border = new Border
        {
            Margin = new Thickness(24),
            Padding = new Thickness(24),
            CornerRadius = new CornerRadius(16),
            Background = Res<Brush>("Card"),
            BorderBrush = Res<Brush>("Stroke"),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.55, Color = Colors.Black },
            Child = stack,
        };
        border.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is Border or TextBlock or DockPanel) { try { win.DragMove(); } catch { } } };
        win.Content = border;
        PopupMotion.Attach(win);
        win.KeyDown += (_, e) => { if (e.Key == Key.Escape) win.Close(); };
        Created?.Invoke(win);
        return win;
    }

    public static Button MakeButton(string text, string style, Action onClick)
    {
        var b = new Button { Content = text, Style = Res<Style>(style), Margin = new Thickness(8, 0, 0, 0), MinWidth = 96 };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static TextBlock Message(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Foreground = Res<Brush>("TextDim"),
        LineHeight = 20,
    };

    public static bool Confirm(string title, string message, string ok = "Confirmer", bool danger = false)
    {
        bool result = false;
        var win = Shell(title, Message(message), 440, out var buttons);
        buttons.Children.Add(MakeButton("Annuler", "GhostButton", win.Close));
        buttons.Children.Add(MakeButton(ok, danger ? "DangerButton" : "PrimaryButton", () => { result = true; win.Close(); }));
        win.ShowDialog();
        return result;
    }

    /// <summary>Plusieurs choix (le dernier est le bouton principal). Retourne l'index choisi, ou -1 si fermé / annulé.</summary>
    public static int Choose(string title, string message, params string[] options)
    {
        int result = -1;
        var win = Shell(title, Message(message), 480, out var buttons);
        buttons.Children.Add(MakeButton("Annuler", "GhostButton", win.Close));
        for (int i = 0; i < options.Length; i++)
        {
            int index = i;
            buttons.Children.Add(MakeButton(options[i], i == options.Length - 1 ? "PrimaryButton" : "GhostButton", () => { result = index; win.Close(); }));
        }
        win.ShowDialog();
        return result;
    }

    public static void Info(string title, string message)
    {
        var win = Shell(title, new ScrollViewer { Content = Message(message), MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 520, out var buttons);
        buttons.Children.Add(MakeButton("Fermer", "PrimaryButton", win.Close));
        win.ShowDialog();
    }

    /// <summary>Saisie de texte (une ligne ou éditeur multi-lignes). Retourne null si annulé.</summary>
    public static string? EditText(string title, string hint, string initial, bool multiline = false)
    {
        string? result = null;
        var box = new TextBox { Text = initial };
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.Height = 340;
            box.VerticalContentAlignment = VerticalAlignment.Top;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            box.TextWrapping = TextWrapping.NoWrap;
            box.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        var panel = new StackPanel();
        if (hint.Length > 0)
        {
            var h = Message(hint);
            h.Margin = new Thickness(0, 0, 0, 12);
            panel.Children.Add(h);
        }
        panel.Children.Add(box);
        var win = Shell(title, panel, multiline ? 580 : 460, out var buttons);
        buttons.Children.Add(MakeButton("Annuler", "GhostButton", win.Close));
        buttons.Children.Add(MakeButton("Enregistrer", "PrimaryButton", () => { result = box.Text; win.Close(); }));
        if (!multiline) box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { result = box.Text; win.Close(); } };
        win.Loaded += (_, _) => { box.Focus(); if (!multiline) box.SelectAll(); };
        win.ShowDialog();
        return result;
    }

    /// <summary>Choix d'un élément dans une liste. Retourne default si annulé.</summary>
    public static T? Pick<T>(string title, string hint, IEnumerable<T> items) where T : class
    {
        T? result = null;
        var list = new ListBox { MaxHeight = 380, ItemsSource = items.ToList() };
        ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
        var panel = new StackPanel();
        var h = Message(hint);
        h.Margin = new Thickness(0, 0, 0, 12);
        panel.Children.Add(h);
        panel.Children.Add(list);
        var win = Shell(title, panel, 600, out var buttons);
        buttons.Children.Add(MakeButton("Annuler", "GhostButton", win.Close));
        buttons.Children.Add(MakeButton("Choisir", "PrimaryButton", () => { result = list.SelectedItem as T; win.Close(); }));
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItem is T t) { result = t; win.Close(); } };
        win.ShowDialog();
        return result;
    }
}
