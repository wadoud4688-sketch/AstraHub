using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Models;
using AstraHub.Services;
using AstraHub.Views;

internal static class PopupChecks
{
    static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static void Open(Window win)
    {
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = win.Top = -30000;
        win.ShowActivated = win.ShowInTaskbar = false;
        win.Show();
        win.UpdateLayout();
    }

    internal static void Verify(string? images = null)
    {
        var before = (ThemeService.Mode, ThemeService.Current);
        var dialog = Dialogs.Shell("Essai du Labo", new TextBlock { Text = "Aucun réglage appliqué." }, 440, out var buttons);
        buttons.Children.Add(Dialogs.MakeButton("Fermer", "GhostButton", dialog.Close));
        var settings = new GameSettingsWindow(new Game { Name = "Jeu de test" });
        try
        {
            Open(dialog);
            Open(settings);
            settings.ExeBox.Text = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".exe");
            settings.SaveSettings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(300);
            Check(settings.SettingsNotice.IsVisible && !settings.SettingsNotice.IsHitTestVisible &&
                ((FrameworkElement)dialog.Content).Opacity == 1, "Message masqué ou dialogue invisible");
            settings.SettingsNotice.Expire();
            settings.SettingsNotice.Show("Nouveau message", false);
            Pump(300);
            Check(settings.SettingsNotice.IsVisible && settings.SettingsNotice.Opacity == 1,
                "Le message précédent a effacé son remplaçant");
            settings.SettingsNotice.Expire();
            Pump(300);
            Check(settings.SettingsNotice.Visibility == Visibility.Collapsed, "Notification retenue après fermeture");

            var report = PerfReportCard.Build(new PlaySession { Name = "Jeu de test",
                Perf = new() { Minutes = 12, Fps = 120, Low1 = 90 } }, []);
            var reportHost = new Window { Content = report, SizeToContent = SizeToContent.WidthAndHeight };
            PopupMotion.Attach(reportHost);
            Open(reportHost);
            Pump(300);
            Check(report.IsVisible && report.Opacity == 1, "Rapport invisible");
            PopupMotion.Exit(report, reportHost.Close);
            Pump(300);
            Check(!reportHost.IsVisible, "Rapport encore actif");

            foreach (var mode in new[] { "sombre", "clair", "oled" })
            {
                ThemeService.Apply(mode, ThemeService.DefaultId);
                var panel = new StackPanel { Width = 440 };
                panel.SetResourceReference(Panel.BackgroundProperty, "Bg0");
                foreach (bool error in new[] { false, true })
                {
                    var notice = new ToastNotice { Margin = new Thickness(14) };
                    panel.Children.Add(notice);
                    notice.Show(error ? "Le fichier est verrouillé. Fermez le jeu puis réessayez la restauration." :
                        "Réglages de jeu enregistrés.", error);
                    PopupMotion.Enter(notice, false);
                    Check(!notice.HasAnimatedProperties && notice.Opacity == 1, "Transition active en mode statique");
                }
                panel.Measure(new Size(440, double.PositiveInfinity));
                panel.Arrange(new Rect(panel.DesiredSize));
                panel.UpdateLayout();
                var warning = (ToastNotice)panel.Children[1];
                Check(warning.ActualHeight > 55 && warning.ActualWidth <= 412, "Message long tronqué");
                var bmp = new RenderTargetBitmap(440, (int)Math.Ceiling(panel.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                bmp.Render(panel);
                if (images != null)
                {
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(bmp));
                    using var file = File.Create(Path.Combine(images, "Toast-" + mode + ".png"));
                    png.Save(file);
                }
                foreach (ToastNotice item in panel.Children) item.Expire();
            }
            Console.WriteLine("Fenêtres et notifications : remplacement, fermeture, mode statique et trois rendus validés.");
        }
        finally
        {
            dialog.Close();
            settings.Close();
            ThemeService.Apply(before.Mode, before.Current);
        }
    }
}
