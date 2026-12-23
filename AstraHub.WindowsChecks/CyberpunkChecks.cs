using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using AstraHub.Core;
using AstraHub;
using AstraHub.Services;
using System.Diagnostics;
using System.Threading;

// Lecture seule des sorties du benchmark intégré. Aucun raccourci ni session ETW supplémentaire.
internal static class CyberpunkChecks
{
    // Test explicite, un seul réglage de processus autorisé, sans charger le profil personnel.
    internal static void Live()
    {
        using var game = Process.GetProcessesByName("Cyberpunk2077").Single();
        if (ProcessUtil.ForegroundPid() != game.Id || !GameBooster.HasPolicy(game, 0, 0))
        { Console.WriteLine("Jeu hors premier plan ou politique déjà forcée"); return; }
        var path = Path.Combine(Path.GetTempPath(), $"astra-trial-{Guid.NewGuid():N}.json");
        var service = new BoostService(path);
        App.Settings.Boost.Adaptive = true;
        App.Settings.Boost.PowerPlan = App.Settings.Boost.BackgroundEco = false;
        App.Library.LoadGames([new() { Id = "check", Name = "Cyberpunk", ExePath = game.MainModule!.FileName }]);
        App.Perf.IsolatedTrace = true;
        App.Perf.Start();
        try
        {
            service.Apply();
            if (!service.IsActive || !service.Adaptive) throw new InvalidOperationException(service.ResultText);
            for (int i = 0; i < 105; i++)
            {
                Thread.Sleep(1000);
                if (game.HasExited || ProcessUtil.ForegroundPid() != game.Id) break;
                var live = App.Perf.AdaptiveReading?.Value;
                if (i % 6 == 3)
                    Console.WriteLine($"{App.GameBoost.Status} · {live?.Frames?.Fps:F1} FPS · CPU {live?.Cpu:F0} GPU {live?.Gpu:F0} % · {App.Perf.Problem}");
                if (App.GameBoost.MeasuredBoost || App.GameBoost.AdaptiveStatus.Contains("aucun réglage")) break;
            }
        }
        finally
        {
            service.Restore();
            App.Perf.Dispose();
            if (service.NeedsRestore || File.Exists(path) || (!game.HasExited && !GameBooster.HasPolicy(game, 0, 0)))
                throw new InvalidOperationException("Vérifier la restauration du test");
            Console.WriteLine("Politique initiale et fermeture du journal vérifiées.");
        }
    }

    internal static void Verify()
    {
        using var sample = JsonDocument.Parse("""{"FSR3FrameGenEnabled":true,"averageFps":100,"frameNumber":200,"time":2}""");
        var rows = Enumerable.Range(0, 100).Select(i => $"{i}, 20, 10")
            .Prepend("Frame index, Frame time (ms), FSR3 Frame Generation (ms)").ToArray();
        string report = Describe(sample.RootElement, rows);
        if (!report.Contains("rendu 50") || !report.Contains("FSR 100"))
            throw new InvalidOperationException("Génération d’images confondue avec le rendu");
        foreach (var invalid in new[] { rows[..^1], rows.Append(rows[^1]), rows.Take(100).Append("99, NaN, 10") })
        {
            try { Describe(sample.RootElement, invalid); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("Rapport incomplet accepté");
        }
    }

    internal static void Run(string root)
    {
        string? reference = null;
        foreach (var dir in Directory.GetDirectories(root, "benchmark_*").OrderBy(d => d))
        {
            Console.Write(Path.GetFileName(dir) + " · ");
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "summary.json")));
                var data = json.RootElement.GetProperty("Data");
                var settings = string.Join("\n", data.EnumerateObject()
                    .Where(p => p.Name is not ("averageFps" or "minFps" or "maxFps" or "time" or "frameNumber"))
                    .OrderBy(p => p.Name).Select(p => p.ToString()));
                var result = Describe(data, File.ReadLines(Path.Combine(dir, "frames.csv")));
                reference ??= settings;
                Console.WriteLine((settings == reference ? "" : "Configuration différente du premier passage · ") + result);
            }
            catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidDataException or FormatException)
            {
                Console.WriteLine("Écarté · " + ex.Message);
            }
        }
    }

    internal static string Describe(JsonElement data, IEnumerable<string> lines)
    {
        bool fsr = data.GetProperty("FSR3FrameGenEnabled").GetBoolean();
        using var rows = lines.GetEnumerator();
        if (!rows.MoveNext()) throw new InvalidDataException("CSV vide");
        var header = rows.Current.Split(',', StringSplitOptions.TrimEntries);
        int raw = Array.IndexOf(header, "Frame time (ms)");
        int generated = Array.IndexOf(header, "FSR3 Frame Generation (ms)");
        if (raw < 1 || fsr && generated < 1) throw new InvalidDataException("Colonnes inconnues");
        var times = new List<double>();
        var output = new List<double>();
        while (rows.MoveNext())
        {
            var cells = rows.Current.Split(',');
            if (cells.Length <= (fsr ? Math.Max(raw, generated) : raw) || !int.TryParse(cells[0], out int index) || index != times.Count)
                throw new InvalidDataException("Séquence incomplète");
            double Read(int column)
            {
                double ms = double.Parse(cells[column], CultureInfo.InvariantCulture);
                return ms > 0 && double.IsFinite(ms) ? ms : throw new InvalidDataException("Durée invalide");
            }
            times.Add(Read(raw));
            if (fsr) output.Add(Read(generated));
        }
        double seconds = data.GetProperty("time").GetDouble();
        int frames = data.GetProperty("frameNumber").GetInt32();
        double fps = data.GetProperty("averageFps").GetDouble();
        if (times.Count < 100 || times.Count * (fsr ? 2 : 1) != frames ||
            Math.Abs(times.Sum() / 1000 - seconds) > .1 ||
            Math.Abs(1000 / (fsr ? output : times).Average() - fps) > .1)
            throw new InvalidDataException("Résumé incompatible ou génération non prise en charge");
        static string Stats(List<double> v) => $"{1000/v.Average():F2} FPS · 1 % low {FrameTrace.Low1(v):F2}";
        return $"{seconds:F2} s · rendu {Stats(times)}" + (fsr ? $" · estimation FSR {Stats(output)}" : "");
    }
}
