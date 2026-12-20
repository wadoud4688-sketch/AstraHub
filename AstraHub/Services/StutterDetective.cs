using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>Épisode de saccades : même cause, saccades à moins de 20 s d'écart.</summary>
public class StutterIncident
{
    public DateTime At { get; set; }
    public int Count { get; set; }
    /// <summary>Pire image de l'épisode (ms).</summary>
    public double WorstMs { get; set; }
    /// <summary>Code de cause (<see cref="StutterProbe.Cause"/>).</summary>
    public string Cause { get; set; } = "";
    /// <summary>Ce qui a été relevé à ce moment-là : « 85 Mo/s », « cœur 0 : 9 % »…</summary>
    public string? Detail { get; set; }
}

/// <summary>
/// Enquêteur de saccades : relie chaque saccade à ce que faisait la machine à la même seconde (<see cref="StutterProbe"/>),
/// regroupe les saccades en épisodes, repère les saccades qui reviennent à intervalle fixe, et lit dans les journaux de
/// Windows ce qui s'est passé pendant la partie (mises à jour, analyses de l'antivirus, erreurs de disque, bridage).
/// Tout vient de relevés réels ; ce qui ne peut pas être expliqué est dit tel quel.
/// </summary>
public static class StutterDetective
{
    /// <summary>Saccades d'une seconde de jeu.</summary>
    public readonly record struct Mark(DateTime At, int Count, double WorstMs, string Cause, string? Detail);

    /// <summary>Ce qui a été relevé pour cette cause, en peu de mots (null : rien de plus à dire).</summary>
    public static string? Detail(SystemSecond s, string cause)
    {
        if (cause.Contains('|'))
        {
            string details = string.Join(" · ", cause.Split('|').Select(c => Detail(s, c)).Where(d => d != null));
            return details.Length == 0 ? null : details;
        }
        string kind = cause.Split(':')[0];
        return kind switch
        {
            "vram" => $"{s.VramPercent:0} % utilisée",
            "ram" => $"{s.RamAvailPercent:0.#} % disponibles · {s.GameHardFaults:0} défauts de page matériels/s",
            "shader" => s.ShaderWrites == 1 ? "1 fichier de cache écrit" : $"{s.ShaderWrites} fichiers de cache écrits",
            "driver" => s.DriverCore >= 0 ? $"cœur {s.DriverCore} : {s.DriverPercent:0.#} % de la seconde dans les pilotes" : $"{s.DriverPercent:0.#} % de la seconde dans les pilotes",
            "disk" => $"{s.TopDiskMBps:0} Mo/s",
            "cpu" when s.TopCpuName != null && cause.Contains(':') => $"{s.TopCpuPercent:0} % du processeur",
            "cpu" => $"{s.CpuTotal:0} % du processeur",
            "slowdisk" => $"{s.DiskLatencyMs:0} ms par accès",
            "save" => $"{s.GameWriteMBps:0} Mo/s écrits",
            "load" => $"{s.GameReadMBps:0} Mo/s lus",
            "purge" => s.GameReadMBps >= 30 ? $"{s.GameReadMBps:0} Mo/s relus juste après le vidage" : $"{s.GameHardFaults:0} pages relues/s juste après le vidage",
            "cpulimit" => $"limite Windows à {s.PerfLimitPercent:0} %",
            "heat" or "temperature" => string.Join(", ", new[]
            {
                s.CpuTemp is double c && c >= 90 ? $"processeur {c:0} °C" : null,
                s.GpuHotspot is double h && h >= 100 ? $"point chaud de la carte {h:0} °C" : s.GpuTemp is double g && g >= 85 ? $"carte graphique {g:0} °C" : null,
                s.CpuLimited ? $"processeur limité à {s.PerfLimitPercent:0} % de sa performance" : null,
            }.Where(x => x != null)),
            "gpu" => $"{s.GpuUsage:0} %",
            _ => null,
        } is { Length: > 0 } d ? d : null;
    }

    /// <summary>
    /// Épisodes : saccades de même cause à moins de 20 s d'écart. Garde les <paramref name="keep"/> plus marquants
    /// (nombre × pire image), rangés dans l'ordre de la partie.
    /// </summary>
    public static List<StutterIncident> Group(IReadOnlyList<Mark> marks, int keep = 12)
    {
        var all = new List<StutterIncident>();
        var open = new Dictionary<string, StutterIncident>();
        var last = new Dictionary<string, DateTime>();
        foreach (var m in marks.OrderBy(m => m.At))
        {
            bool adjacent = last.TryGetValue(m.Cause, out var previous) && (m.At - previous).TotalSeconds <= 20;
            last[m.Cause] = m.At;
            if (adjacent && open.TryGetValue(m.Cause, out var cur))
            {
                cur.Count += m.Count;
                if (m.WorstMs > cur.WorstMs)
                {
                    cur.WorstMs = m.WorstMs;
                    cur.Detail = m.Detail;
                }
                continue;
            }
            cur = new StutterIncident { At = m.At, Count = m.Count, WorstMs = m.WorstMs, Cause = m.Cause, Detail = m.Detail };
            open[m.Cause] = cur;
            all.Add(cur);
        }
        foreach (var i in all) i.WorstMs = Math.Round(i.WorstMs, 1);
        return all.OrderByDescending(i => i.Count * Math.Max(1, i.WorstMs)).Take(keep).OrderBy(i => i.At).ToList();
    }

    /// <summary>
    /// Saccades qui reviennent à intervalle fixe : au moins 7, et au moins 65 % des écarts à ±2 s (ou ±15 %) d'un même
    /// écart d'au moins 4 s. Période en secondes, sinon null. Typique d'un programme qui interroge le matériel en boucle.
    /// Les relevés sont à la seconde près : d'où la tolérance de ±2 s.
    /// </summary>
    public static double? Period(IReadOnlyList<Mark> marks)
    {
        var times = marks.Select(m => m.At).OrderBy(t => t).ToList();
        // Une seconde par saccade : deux relevés de la même seconde comptent une fois.
        var seconds = new List<DateTime>();
        foreach (var t in times) if (seconds.Count == 0 || (t - seconds[^1]).TotalSeconds >= 1.5) seconds.Add(t);
        if (seconds.Count < 7) return null;
        var gaps = seconds.Zip(seconds.Skip(1), (a, b) => (b - a).TotalSeconds).ToList();
        List<double>? best = null;
        foreach (double c in gaps)
        {
            if (c < 4) continue;
            double tol = Math.Max(2, c * 0.15);
            var close = gaps.Where(g => Math.Abs(g - c) <= tol).ToList();
            if (best == null || close.Count > best.Count) best = close;
        }
        if (best == null || best.Count < 6 || best.Count < gaps.Count * 0.65) return null;
        return Math.Round(best.Average(), 1);
    }

    /// <summary>Conseil pour des saccades qui reviennent à intervalle fixe.</summary>
    public static string PeriodText(double period) =>
        $"Des saccades reviennent toutes les {period:0.#} s environ. Ce rythme ne permet pas d’identifier le responsable. "
        + "Rejouez la même scène en fermant un seul utilitaire de surveillance à la fois.";

    /// <summary>Une ligne d'épisode : « 21:07 · 3 saccades (84 ms) — l'antivirus Microsoft Defender utilisait le disque (85 Mo/s) ».</summary>
    public static string Line(StutterIncident i) =>
        $"{i.At:HH:mm} · {(i.Count == 1 ? "1 saccade" : $"{i.Count} saccades")} ({i.WorstMs:0} ms) — {StutterProbe.Describe(i.Cause)}" + (i.Detail != null ? $" ({i.Detail})" : "");

    internal static string Assessment(ResourcePressure pressure)
    {
        var matches = pressure.Associations().ToArray();
        if (matches.Length == 0)
            return "Aucune piste ne se détache dans les relevés disponibles. Les événements ci-dessous sont des coïncidences temporelles.";
        string title = matches.Length > 1 ? "Plusieurs pistes à tester séparément" : "Une piste à vérifier";
        var lines = matches.Select(m =>
        {
            var s = m.Series;
            string label = m.Code switch
            {
                "cpu" => "CPU ≥ 90 %", "gpu" => "GPU ≥ 97 %", "vram" => "VRAM ≥ 95 %",
                "ram" => "RAM libre < 6 %", _ => "Accès disque lents"
            };
            return $"{label} · {s.HighHitches}/{s.High} contre {s.Hitches - s.HighHitches}/{s.Samples - s.High} hors pression";
        });
        return $"{title} · secondes avec saccade / secondes mesurées\n" + string.Join("\n", lines);
    }

    // ───────────── Journaux de Windows ─────────────
    /// <summary>
    /// Ce que Windows a noté pendant la partie et qui peut causer des saccades : mises à jour installées, analyses de
    /// l'antivirus, erreurs de disque, erreurs matérielles corrigées, pilote graphique redémarré, mémoire épuisée,
    /// processeur bridé par le firmware. Lignes « 21:07 · … », au plus 8. Lecture seule.
    /// </summary>
    public static List<string> WindowsEvents(DateTime from, DateTime to)
    {
        var list = new List<SysEvent>();
        string t0 = from.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ"), t1 = to.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        string time = $"TimeCreated[@SystemTime>='{t0}' and @SystemTime<='{t1}']";
        CrashDiag.Query(list, "System", $"*[System[Provider[@Name='disk' or @Name='Ntfs' or @Name='stornvme' or @Name='storahci' or @Name='Microsoft-Windows-WHEA-Logger' "
            + "or @Name='Display' or @Name='Microsoft-Windows-Resource-Exhaustion-Detector' or @Name='Microsoft-Windows-Kernel-Processor-Power' "
            + $"or @Name='Microsoft-Windows-WindowsUpdateClient'] and {time}]]");
        CrashDiag.Query(list, "Microsoft-Windows-Windows Defender/Operational", $"*[System[(EventID=1000 or EventID=2000) and {time}]]");
        return Describe(list);
    }

    /// <summary>Lignes lisibles, une par sorte d'événement (la première, avec le nombre si elle se répète).</summary>
    public static List<string> Describe(IEnumerable<SysEvent> events)
    {
        var lines = new List<(DateTime Time, string Key, string Text)>();
        var counts = new Dictionary<string, int>();
        foreach (var e in events.OrderBy(e => e.Time))
        {
            if (Text(e) is not { } text) continue;
            string key = e.Provider + "|" + e.Id;
            counts[key] = counts.GetValueOrDefault(key) + 1;
            if (counts[key] == 1) lines.Add((e.Time, key, text));
        }
        return lines.Take(8).Select(l => $"{l.Time:HH:mm} · {l.Text}" + (counts[l.Key] > 1 ? $" ({counts[l.Key]} fois)" : "")).ToList();
    }

    private static string? Text(SysEvent e)
    {
        string p = e.Provider.ToLowerInvariant();
        string Arg(int i) => i < e.Props.Length ? e.Props[i] : "";
        string Short(string s) => s.Length > 70 ? s[..70].TrimEnd() + "…" : s;
        return p switch
        {
            "microsoft-windows-windowsupdateclient" => e.Id switch
            {
                43 => "Windows Update installait une mise à jour" + (Arg(0).Length > 0 ? $" ({Short(Arg(0))})" : ""),
                _ => null,
            },
            "microsoft-windows-windows defender" or "microsoft-antimalware-scan-interface" or "microsoft-windows-windows defender/operational" => e.Id switch
            {
                1000 => "l'antivirus Microsoft Defender a lancé une analyse",
                2000 => "l'antivirus Microsoft Defender a mis à jour ses signatures",
                _ => null,
            },
            "disk" or "stornvme" or "storahci" => e.Id switch
            {
                153 => "disque : une opération a dû être réessayée",
                129 => "disque : le contrôleur a été réinitialisé (disque bloqué un instant)",
                7 or 51 => "disque : erreur de lecture",
                _ => null,
            },
            "ntfs" => e.Id is 55 or 98 or 140 ? "disque : Windows a signalé un problème de système de fichiers" : null,
            "microsoft-windows-whea-logger" => "erreur matérielle corrigée signalée par le processeur ou le PCIe (WHEA)",
            "display" => e.Id == 4101 ? "le pilote graphique a cessé de répondre et a redémarré" : null,
            "microsoft-windows-resource-exhaustion-detector" => "Windows manquait de mémoire",
            "microsoft-windows-kernel-processor-power" => e.Id == 37 ? "le processeur était bridé par le firmware (chauffe ou limite d'alimentation)" : null,
            _ => null,
        };
    }
}
