using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>
/// Ce qui entoure une partie et peut changer les performances sans que le jeu change : version du pilote graphique, de
/// Windows et du jeu, fréquence de l'écran, PC sur batterie. Sert au Labo à ne comparer que des parties jouées dans les
/// mêmes conditions, et à repérer une baisse après une mise à jour. Lecture seule (registre, fichiers du jeu).
/// </summary>
public static class PcEnv
{
    private const string DisplayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    /// <summary>
    /// Pilote de la carte graphique dédiée : « AMD Radeon RX 9070 XT · Adrenalin 25.10.2 » ou « NVIDIA GeForce RTX 4070 ·
    /// 581.57 », null si introuvable.
    /// </summary>
    public static string? GpuDriver()
    {
        try
        {
            var names = Checkup.Adapters().Where(g => g.Real && !Checkup.IsIntegrated(g)).Select(g => g.Name.Trim()).ToList();
            using var root = Registry.LocalMachine.OpenSubKey(DisplayClass);
            if (root == null) return null;
            string? best = null;
            foreach (string sub in root.GetSubKeyNames())
            {
                if (!Regex.IsMatch(sub, @"^\d{4}$")) continue;
                using var k = root.OpenSubKey(sub);
                if (k?.GetValue("DriverDesc") is not string desc || k.GetValue("DriverVersion") is not string version) continue;
                string device = (k.GetValue("MatchingDeviceId") as string ?? "").ToLowerInvariant();
                bool known = names.Any(n => n.Equals(desc.Trim(), StringComparison.OrdinalIgnoreCase));
                bool discrete = device.Contains("ven_1002") || device.Contains("ven_10de") || device.Contains("ven_8086");
                if (!known && (names.Count > 0 || !discrete)) continue;
                string text = desc.Trim() + " · " + Friendly(version, k.GetValue("RadeonSoftwareVersion") as string, device);
                if (known) return text;
                best ??= text;
            }
            return best;
        }
        catch (Exception e) { Log.Error("Version du pilote graphique", e); return null; }
    }

    /// <summary>Version parlante : Adrenalin pour AMD, numéro public pour NVIDIA (32.0.15.8157 → 581.57), sinon la version du pilote.</summary>
    public static string Friendly(string version, string? radeon, string device)
    {
        if (!string.IsNullOrWhiteSpace(radeon)) return "Adrenalin " + radeon.Trim();
        if (device.Contains("ven_10de"))
        {
            string digits = string.Concat(version.Split('.').TakeLast(2));
            if (digits.Length >= 5) { string d = digits[^5..]; return $"{d[..3]}.{d[3..]}"; }
        }
        return version;
    }

    /// <summary>Version de Windows : « 26300.7171 » (build et révision), null si illisible.</summary>
    public static string? OsBuild()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (k?.GetValue("CurrentBuildNumber") is not string build) return null;
            return k.GetValue("UBR") is int ubr ? $"{build}.{ubr}" : build;
        }
        catch { return null; }
    }

    /// <summary>
    /// Version du jeu : numéro de build Steam (appmanifest), sinon version et date de l'exécutable. Null si inconnue.
    /// </summary>
    public static string? GameBuild(Game g)
    {
        try
        {
            if (g.SteamAppId.Length > 0 && g.InstallDir.Length > 0)
            {
                // <bibliothèque>\steamapps\common\<jeu> → <bibliothèque>\steamapps\appmanifest_<id>.acf
                string? apps = Path.GetDirectoryName(Path.GetDirectoryName(g.InstallDir.TrimEnd('\\')));
                string manifest = apps == null ? "" : Path.Combine(apps, $"appmanifest_{g.SteamAppId}.acf");
                if (File.Exists(manifest) && Regex.Match(File.ReadAllText(manifest), "\"buildid\"\\s+\"(\\d+)\"") is { Success: true } m)
                    return "Steam " + m.Groups[1].Value;
            }
            if (File.Exists(g.ExePath))
            {
                var info = FileVersionInfo.GetVersionInfo(g.ExePath);
                string v = (info.ProductVersion ?? info.FileVersion ?? "").Trim();
                if (v.Length > 24) v = v[..24];
                return (v.Length > 0 ? v + " · " : "") + File.GetLastWriteTime(g.ExePath).ToString("yyyy-MM-dd HH:mm");
            }
        }
        catch (Exception e) { Log.Error("Version de " + g.Name, e); }
        return null;
    }

    /// <summary>Fréquence de l'écran principal (Hz), 0 si inconnue.</summary>
    public static int RefreshHz()
    {
        try { return System.Windows.Forms.Screen.PrimaryScreen is { } s ? Screens.CurrentHz(s.DeviceName) : 0; }
        catch { return 0; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus { public byte AcLine, BatteryFlag, BatteryPercent, Reserved; public int LifeTime, FullLifeTime; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);

    /// <summary>PC portable sur batterie (performances souvent réduites).</summary>
    public static bool OnBattery() => GetSystemPowerStatus(out var s) && s.AcLine == 0 && s.BatteryFlag != 128 && s.BatteryFlag != 255;
}
