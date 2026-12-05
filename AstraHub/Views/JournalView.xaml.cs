using System.Windows;
using System.Windows.Controls;
using AstraHub.Controls;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

public partial class JournalView : UserControl
{
    public record TopRow(string Name, string WhereText, string CoverPath, Thickness CoverMargin, string TimeText, double Percent, string Tip);
    public record SessionRow(PlaySession Session, string Name, string When, string TimeText, string EnergyText, string PerfText, Visibility PerfVisible);

    public JournalView()
    {
        InitializeComponent();
        EnabledToggle.IsChecked = App.Settings.Journal;
        this.Bind<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(Refresh));
        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); };
        Refresh();
    }

    private void Enabled_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Journal = EnabledToggle.IsChecked == true;
        App.SaveSettings();
        Refresh();
    }

    private void Range_Click(object sender, RoutedEventArgs e) => Refresh();

    private static string CoverOf(string key)
    {
        if (key.StartsWith("pc:")) return App.Library.Games.FirstOrDefault(g => g.Id == key[3..])?.CoverPath ?? "";
        return key.StartsWith("emu:") ? RomCovers.Cached(key[4..]) ?? "" : "";
    }
    private static bool IsIcon(string key) => key.StartsWith("pc:") && App.Library.Games.FirstOrDefault(g => g.Id == key[3..])?.CoverIsIcon == true;

    /// <summary>Temps par jour ; une partie qui passe minuit est partagée entre les deux jours.</summary>
    public static Dictionary<DateTime, double> PerDay(IEnumerable<PlaySession> sessions)
    {
        var days = new Dictionary<DateTime, double>();
        foreach (var s in sessions)
        {
            var at = s.Start;
            double left = s.Minutes;
            while (left > 0.01)
            {
                double part = Math.Min(left, (at.Date.AddDays(1) - at).TotalMinutes);
                days[at.Date] = days.GetValueOrDefault(at.Date) + part;
                left -= part;
                at = at.Date.AddDays(1);
            }
        }
        return days;
    }

    public void Refresh()
    {
        if (!IsInitialized) return;
        var sessions = App.Play.Sessions;
        var today = DateTime.Today;
        string current = App.Play.Current;
        SubText.Text = !App.Settings.Journal ? "Le journal est en pause : les nouvelles parties ne sont pas notées."
            : current.Length > 0 ? $"En cours : {current}." : "Votre temps de jeu, gardé sur ce PC et nulle part ailleurs.";

        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var perDay = PerDay(sessions);
        double Sum(DateTime from, DateTime to) => perDay.Where(d => d.Key >= from && d.Key < to).Sum(d => d.Value);
        double week = Sum(monday, today.AddDays(1)), before = Sum(monday.AddDays(-7), today.AddDays(-6));
        WeekText.Text = PlayTracker.Duration(week);
        WeekSub.Text = before < 1 && week < 1 ? "pas encore de partie" : before < 1 ? "rien la semaine dernière" : $"{(week >= before ? "+" : "−")}{PlayTracker.Duration(Math.Abs(week - before))} par rapport à la semaine dernière";
        WeekSub.ToolTip = WeekSub.Text + " (au même jour)";
        var month = new DateTime(today.Year, today.Month, 1);
        var monthSessions = sessions.Where(s => s.Start >= month).ToList();
        MonthText.Text = PlayTracker.Duration(Sum(month, today.AddDays(1)));
        MonthSub.Text = monthSessions.Count == 0 ? "aucune partie" : $"{monthSessions.Count} partie{(monthSessions.Count > 1 ? "s" : "")}, {monthSessions.Select(s => s.Key).Distinct().Count()} jeu{(monthSessions.Select(s => s.Key).Distinct().Count() > 1 ? "x" : "")}";
        var top = monthSessions.GroupBy(s => s.Key).OrderByDescending(g => g.Sum(s => s.Minutes)).FirstOrDefault();
        TopText.Text = top?.Last().Name ?? "—";
        TopText.ToolTip = top?.Last().Name;
        TopSub.Text = top == null ? "" : PlayTracker.Duration(top.Sum(s => s.Minutes));
        double wh = monthSessions.Sum(s => s.Wh);
        if (wh > 0)
        {
            double kwh = PowerMonitor.Wall(wh, new PowerOptions { Rating = App.Settings.Power.Rating }) / 1000;
            EnergyText.Text = kwh < 0.1 ? $"≈ {kwh * 1000:0} Wh" : $"≈ {kwh:0.0} kWh";
            EnergySub.Text = $"≈ {kwh * App.Settings.Power.PricePerKwh:0.00} € à la prise (estimé)";
        }
        else { EnergyText.Text = "—"; EnergySub.Text = "mesurée pendant les parties"; }

        Days.Show(Enumerable.Range(0, 14).Select(i => today.AddDays(i - 13)).Select(d => (d, perDay.GetValueOrDefault(d))).ToList());
        Calendar.Show(perDay);
        ShowTop(sessions);

        SessionList.ItemsSource = sessions.OrderByDescending(s => s.Start).Take(14)
            .Select(s => new SessionRow(s, s.Name, $"{DayName(s.Start)} à {s.Start:HH:mm} · {s.Where}", PlayTracker.Duration(s.Minutes),
                s.Wh >= 1 ? $"≈ {s.Wh / Math.Max(1, s.Minutes) * 60:0} W" : "",
                s.Perf is { } p ? PerfReportCard.Summary(p) + (p.Boost ? " · Super Boost" : "") + (p.Latency ? " · Latency" : "") : "",
                s.Perf != null ? Visibility.Visible : Visibility.Collapsed)).ToList();
        SessionEmpty.Visibility = sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string DayName(DateTime d) => d.Date == DateTime.Today ? "Aujourd'hui" : d.Date == DateTime.Today.AddDays(-1) ? "Hier" : d.ToString(d.Year == DateTime.Today.Year ? "ddd d MMM" : "d MMM yyyy");

    private void ShowTop(List<PlaySession> sessions)
    {
        List<(string Key, string Name, string Where, double Minutes)> rows;
        if (RangeAll.IsChecked == true)
        {
            var known = sessions.GroupBy(s => s.Key).ToDictionary(g => g.Key, g => (g.Last().Name, g.Last().Where));
            foreach (var g in App.Library.Games.Where(g => !g.Hidden)) known["pc:" + g.Id] = (g.Name, g.Source == GameSource.Steam ? "Steam" : "PC");
            foreach (var g in EmuLibrary.Last) known["emu:" + g.Key] = (g.Title, g.Console.Name);
            rows = known.Select(k => (k.Key, k.Value.Name, k.Value.Where, App.Play.TotalMinutes(k.Key))).ToList();
        }
        else
        {
            var from = DateTime.Today.AddDays(Range30.IsChecked == true ? -29 : -364);
            rows = sessions.Where(s => s.Start >= from).GroupBy(s => s.Key).Select(g => (g.Key, g.Last().Name, g.Last().Where, g.Sum(s => s.Minutes))).ToList();
        }
        rows = rows.Where(r => r.Minutes >= 1).OrderByDescending(r => r.Minutes).Take(8).ToList();
        double max = rows.Count == 0 ? 1 : rows[0].Minutes;
        TopList.ItemsSource = rows.Select(r => new TopRow(r.Name, "   " + r.Where, CoverOf(r.Key), new Thickness(IsIcon(r.Key) ? 6 : 0), PlayTracker.Duration(r.Minutes), 100 * r.Minutes / max,
            App.Play.LastPlayed(r.Key) is DateTime d ? "Dernière partie : " + DayName(d).ToLower() : r.Name)).ToList();
        TopEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SessionRow row && Dialogs.Confirm("Retirer cette partie ?", $"{row.Name}, {row.When} ({row.TimeText}). Seul le journal change, pas le jeu ni ses sauvegardes.", "Retirer"))
            App.Play.Remove(row.Session);
    }
}
