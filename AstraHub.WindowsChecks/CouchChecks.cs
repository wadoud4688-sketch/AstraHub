using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraHub.Services;
using AstraHub.Views;

/// <summary>Mode canapé, hors écran et sans jeu réel : les jaquettes de chaque menu de console répondent à la souris.</summary>
internal static class CouchChecks
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    public static void Verify()
    {
        var type = typeof(CouchWindow);
        var cover = BitmapSource.Create(4, 6, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat((byte)255, 96).ToArray(), 16);
        cover.Freeze();
        string[] consoles = ["ps2", "ps3", "switch", "vita", "gc"];
        var games = new List<EmuGame>();
        foreach (string id in consoles)
            foreach (string name in new[] { "A", "B" })
            {
                var console = ConsoleCatalog.All.First(c => c.Id == id);
                var game = new EmuGame { Key = $"{id}:{name}", Console = console, Title = name, Query = new CoverQuery(console, name, null, "", $"{id}:{name}") };
                typeof(EmuGame).GetProperty("Cover")!.SetValue(game, cover);
                games.Add(game);
            }
        var couch = new CouchWindow();
        object? Call(string method, params object?[] args) => type.GetMethod(method, Any)!.Invoke(couch, args);
        type.GetField("_emu", Any)!.SetValue(couch, games);
        Call("BuildShelves");
        var shelves = (IList)type.GetField("_shelves", Any)!.GetValue(couch)!;
        var strip = (Canvas)couch.FindName("Strip");
        ((Panel)VisualTreeHelper.GetParent(strip)).Children.Remove(strip);
        // Hors d'une fenêtre, WPF tient tout pour invisible et aucun clic n'est recherché.
        var host = new Window { ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Left = -30000, Top = -30000, Width = 1900, Height = 340, Content = strip };
        host.Show();
        int seen = 0;
        for (int shelf = 0; shelf < shelves.Count; shelf++)
        {
            if (shelves[shelf]!.GetType().GetProperty("Console")!.GetValue(shelves[shelf]) is not ConsoleDef console) continue;
            Call("GoTo", shelf, 0, true);
            Pump(350);
            host.UpdateLayout();
            var covers = strip.Children.OfType<Grid>().Where(g => g.Tag != null).ToList();
            if (covers.Count != 2) throw new InvalidOperationException($"{console.Id} : {covers.Count} jaquettes au lieu de 2");
            foreach (var item in covers)
            {
                var hit = item.InputHitTest(new Point(item.Width / 2, item.Height / 2)) as DependencyObject;
                if (hit == null) throw new InvalidOperationException($"{console.Id} : la jaquette laisse passer les clics de souris");
            }
            seen++;
        }
        if (seen != consoles.Length) throw new InvalidOperationException($"{seen} rayons de consoles vérifiés au lieu de {consoles.Length}");
        host.Close();
        (type.GetField("_scene", Any)!.GetValue(couch) as IDisposable)?.Dispose();
        Console.WriteLine($"Mode canapé : jaquettes cliquables dans {seen} menus de console.");
    }

    private static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
