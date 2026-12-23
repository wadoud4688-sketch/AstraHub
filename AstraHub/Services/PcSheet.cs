using System.Globalization;
using System.Text;
using AstraHub.Core;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>Écran branché, tel que Windows l'utilise en ce moment.</summary>
public sealed record SheetScreen(string Name, int Width, int Height, int Hz, int MaxHz, bool HdrSupported, bool Hdr, int Bits);

/// <summary>
/// Fiche des composants du PC : ce que le BIOS (SMBIOS), Windows et les pilotes déclarent. Lecture seule. Un champ inconnu reste
/// vide. Ni numéro de série, ni nom du PC : la fiche peut être copiée et envoyée à quelqu'un sans rien révéler.
/// </summary>
public sealed record PcSheet(string Cpu, string Socket, int BaseMhz, string Machine, string Board, string Bios, DateTime? BiosDate, IReadOnlyList<MemModule> Memory, int MemorySlots,
    IReadOnlyList<GpuAdapter> Gpus, string GpuDriver, DateTime? GpuDriverDate, string Pcie, IReadOnlyList<SheetScreen> Screens, string Windows, DateTime? Installed)
{
    private static Task<PcSheet>? _loading;
    private static readonly object Gate = new();

    /// <summary>Lue une seule fois, hors du fil de l'interface. Les écrans, eux, se relisent (<see cref="ReadScreens"/>).</summary>
    public static Task<PcSheet> LoadAsync() { lock (Gate) return _loading ??= Task.Run(Load); }

    internal static PcSheet Load()
    {
        T Safe<T>(Func<T> read, T other) { try { return read(); } catch (Exception e) { Log.Error("Fiche du PC", e); return other; } }
        byte[]? smbios = Safe(Checkup.ReadSmbios, null);
        string machine = "", model = "", board = "", bios = "", socket = "";
        DateTime? biosDate = null;
        int slots = 0;
        foreach (var (type, d, s) in smbios == null ? [] : Safe(() => Checkup.Structures(smbios).ToList(), []))
        {
            string Str(int o) => o < d.Length && d[o] > 0 && d[o] <= s.Length ? Clean(s[d[o] - 1]) : "";
            switch (type)
            {
                case 0 when bios.Length == 0:
                    bios = Str(0x05);   // la version ; l'éditeur (AMI, Phoenix…) n'aide personne
                    if (DateTime.TryParseExact(Str(0x08), "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) biosDate = date;
                    break;
                case 1 when machine.Length == 0: machine = Join(Str(0x04), model = Str(0x05)); break;
                case 2 when board.Length == 0: board = Join(Str(0x04), Str(0x05)); break;
                case 4 when socket.Length == 0: socket = Str(0x04); break;
                case 17: slots++; break;
            }
        }
        var gpus = Safe(() => Checkup.Adapters().Where(g => g.Real).OrderBy(Checkup.IsIntegrated).ThenByDescending(g => g.Vram).ToList(), new());
        // « AMD Radeon RX 7900 XT · Adrenalin 26.1.1 » : seule la version est gardée, la carte a déjà sa ligne.
        string driver = Safe(PcEnv.GpuDriver, null) is string text && text.Contains(" · ") ? text[(text.IndexOf(" · ", StringComparison.Ordinal) + 3)..] : "";
        var (windows, installed) = Safe(ReadWindows, ("Windows", null));
        return new PcSheet(App.Sys.CpuName, socket, Safe(BaseClock, 0), board.Contains(machine, StringComparison.OrdinalIgnoreCase) || model.Length > 0 && board.Contains(model, StringComparison.OrdinalIgnoreCase) ? "" : machine, board, bios, biosDate,
            smbios == null ? [] : Safe(() => Checkup.ParseMemory(smbios).Select(m => m with { Maker = Clean(m.Maker), Part = Clean(m.Part) }).ToList(), new()), slots, gpus, driver, Safe(() => DriverDate(gpus.FirstOrDefault()?.Name), null),
            Safe(() => ReadPcie(gpus.FirstOrDefault(g => !Checkup.IsIntegrated(g))), ""), Safe(ReadScreens, []), windows, installed);
    }

    // Champs laissés tels quels par certains fabricants : ils ne disent rien du PC.
    private static readonly string[] Blank = ["To Be Filled By O.E.M.", "Default string", "System manufacturer", "System Product Name", "Not Specified", "Not Applicable", "N/A", "None", "Unknown"];
    private static string Clean(string s) => Blank.Any(b => b.Equals(s.Trim(), StringComparison.OrdinalIgnoreCase)) ? "" : s.Trim();

    /// <summary>Fabricant et modèle, sans répéter la marque ni garder « Co., Ltd. ».</summary>
    internal static string Join(string maker, string model)
    {
        string m = maker;
        foreach (string end in new[] { "Technology Co., Ltd.", "International Co., Ltd.", "INTERNATIONAL CO.,LTD", "Co., Ltd.", "Co., Ltd", "Co.,Ltd.", "COMPUTER INC.", "Inc.", "Corporation", "Corp." })
            if (m.EndsWith(end, StringComparison.OrdinalIgnoreCase)) { m = m[..^end.Length].TrimEnd(' ', ','); break; }
        m = m.Replace("Micro-Star", "MSI", StringComparison.OrdinalIgnoreCase);
        return model.StartsWith(m, StringComparison.OrdinalIgnoreCase) ? model : $"{m} {model}".Trim();
    }

    private static int BaseClock()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return k?.GetValue("~MHz") as int? ?? 0;
    }

    private static DateTime? DriverDate(string? gpu)
    {
        if (string.IsNullOrEmpty(gpu)) return null;
        using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        foreach (string sub in root?.GetSubKeyNames() ?? [])
        {
            if (sub.Length != 4 || !int.TryParse(sub, out _)) continue;
            using var k = root!.OpenSubKey(sub);
            if (k?.GetValue("DriverDesc") is string name && name.Trim().Equals(gpu.Trim(), StringComparison.OrdinalIgnoreCase)
                && DateTime.TryParseExact(k.GetValue("DriverDate") as string, ["M-d-yyyy", "MM-dd-yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date;
        }
        return null;
    }

    private static string ReadPcie(GpuAdapter? card)
    {
        if (card == null || Checkup.ReadLink(card) is not { } link) return "";
        int width = link.Width, gen = link.MaxGen > 0 ? link.MaxGen : link.Gen;
        if (link.BehindSwitch)
        {
            // Radeon récentes : Windows ne voit que le commutateur interne de la carte ; le pilote connaît la vraie liaison.
            var amd = card.Vendor == 0x1002 ? Amd.ReadPcie() : new();
            var hit = amd.FirstOrDefault(a => a.Pnp.Contains($"DEV_{card.Device:X4}", StringComparison.OrdinalIgnoreCase));
            if (hit.Lanes == 0) return "";
            (width, gen) = (hit.Lanes, hit.Gen);
        }
        return gen > 0 ? $"PCIe {gen}.0 x{width}" : $"PCIe x{width}";
    }

    public static List<SheetScreen> ReadScreens() => HdrDisplays.List().Select(s =>
        Core.Screens.GetMode(s.Device) is { } m ? new SheetScreen(s.Name, m.Width, m.Height, m.Hz, m.MaxHz, s.Supported, s.Active, s.Bits) : null).OfType<SheetScreen>().ToList();

    private static (string Name, DateTime? Installed) ReadWindows()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        if (k == null) return ("Windows", null);
        int.TryParse(k.GetValue("CurrentBuildNumber") as string, out int build);
        // Windows 11 se nomme encore « Windows 10 » dans ce champ : c'est le numéro de version qui fait foi.
        string name = (k.GetValue("ProductName") as string ?? "Windows").Trim();
        if (build >= 22000) name = name.Replace("Windows 10", "Windows 11");
        string version = k.GetValue("DisplayVersion") as string ?? "";
        DateTime? installed = k.GetValue("InstallDate") is int seconds && seconds > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime : null;
        return ($"{name} {version}".Trim() + $" (build {build}.{k.GetValue("UBR") ?? 0})", installed);
    }

    // ───────────── Mise en mots ─────────────
    public string MemoryKind => Memory.Count == 0 ? "" : Checkup.MemoryKind(Memory[0].Type);
    public long MemoryBytes => Memory.Sum(m => m.SizeMB) << 20;

    /// <summary>« 2 × 16 Go DDR5 à 6000 MT/s ».</summary>
    public string MemoryText
    {
        get
        {
            if (Memory.Count == 0) return "";
            string sizes = string.Join(" + ", Memory.GroupBy(m => m.SizeMB).Select(g => $"{g.Count()} × {g.Key / 1024.0:0.#} Go"));
            int speed = Memory[0].Configured > 0 ? Memory[0].Configured : Memory[0].Speed;
            return $"{sizes} {MemoryKind}" + (speed > 0 ? $" à {speed} MT/s" : "");
        }
    }

    public static string CoresText()
    {
        var cores = CpuTopology.Cores;
        string threads = $"{Environment.ProcessorCount} threads";
        if (!CpuTopology.Hybrid) return $"{cores.Count} cœurs, {threads}";
        int best = cores.Max(c => c.Efficiency), fast = cores.Count(c => c.Efficiency == best);
        return $"{cores.Count} cœurs ({fast} performants, {cores.Count - fast} économes), {threads}";
    }

    public static string CachesText() => string.Join("  ·  ", CpuTopology.Caches.Select(c => $"L{c.Level} {Fmt.Bytes(c.Size)}"));

    public static string DiskText(DiskInfo d) => $"{d.Model}  ·  {(d.IsSsd ? "SSD" : "disque dur")} {d.Bus} de {Fmt.Bytes(d.Size)}";

    public static string ScreenText(SheetScreen s) => $"{(s.Name.Length > 0 ? s.Name : "Écran")}  ·  {s.Width} × {s.Height} à {s.Hz} Hz" + (s.Hdr ? "  ·  HDR actif" : s.HdrSupported ? "  ·  HDR possible" : "");

    /// <summary>Texte de la fiche, pour l'envoyer à quelqu'un.</summary>
    public string ToText(IReadOnlyList<DiskInfo> disks, IReadOnlyList<SheetScreen> screens)
    {
        var t = new StringBuilder("Fiche du PC (AstraHub)\r\n");
        void Line(string label, string value) { if (value.Trim().Length > 0) t.Append(label).Append(" : ").Append(value).Append("\r\n"); }
        Line("Processeur", $"{Cpu} ({CoresText()})");
        foreach (var g in Gpus) Line(Checkup.IsIntegrated(g) ? "Circuit graphique intégré" : "Carte graphique", g.Name.Trim() + (Checkup.IsIntegrated(g) ? "" : $", {Fmt.Bytes(g.Vram)}"));
        Line("Pilote graphique", GpuDriver);
        Line("Mémoire", MemoryText);
        Line("PC", Machine);
        Line("Carte mère", Board);
        Line("BIOS", Bios + (BiosDate is { } b ? $" du {b:dd/MM/yyyy}" : ""));
        foreach (var d in disks) Line("Disque", DiskText(d).Replace("  ·  ", ", "));
        foreach (var s in screens) Line("Écran", ScreenText(s).Replace("  ·  ", ", "));
        Line("Windows", Windows);
        return t.ToString();
    }
}
