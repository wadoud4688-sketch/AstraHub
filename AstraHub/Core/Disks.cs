using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AstraHub.Core;

/// <summary>Santé d'un disque, lue dans son journal SMART. Level : 0 bon, 1 à surveiller, 2 critique, -1 inconnu.</summary>
public record DiskHealth(int Level, string Status, string Detail, int? LifePercent = null, int? TemperatureC = null, int? SparePercent = null,
    long? PowerOnHours = null, double? WrittenTB = null, long? MediaErrors = null, long? UnsafeShutdowns = null, string Source = "");

public record VolumeUse(string Letter, long Total, long Free)
{
    public long Used => Total - Free;
    public double UsedPercent => Total <= 0 ? 0 : Used * 100.0 / Total;
}

public record DiskInfo(int Index, string Model, string Bus, bool IsSsd, long Size, List<VolumeUse> Volumes, DiskHealth Health)
{
    /// <summary>Version du micrologiciel annoncée par le disque (« 5B2QGXA7 »), ou vide.</summary>
    public string Firmware { get; init; } = "";
}

/// <summary>
/// Disques physiques par les API Windows (DeviceIoControl) : modèle, type de bus, SSD ou non, taille,
/// volumes hébergés, et santé — journal SMART NVMe, ou attributs SMART pour les disques SATA.
/// </summary>
public static class Disks
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);

    private const uint IoctlStorageQueryProperty = 0x002D1400, IoctlStoragePredictFailure = 0x002D1100;
    private const uint IoctlVolumeDiskExtents = 0x00560000, IoctlDiskGeometryEx = 0x000700A0;

    private static SafeFileHandle Open(string path, uint access = 0) => CreateFileW(path, access, 3 /*lecture + écriture partagées*/, IntPtr.Zero, 3 /*OPEN_EXISTING*/, 0, IntPtr.Zero);

    private static byte[]? Query(SafeFileHandle device, int propertyId, int outputSize)
    {
        byte[] input = new byte[12];
        BitConverter.GetBytes(propertyId).CopyTo(input, 0);   // PropertyId ; QueryType = 0 (standard)
        byte[] output = new byte[outputSize];
        return DeviceIoControl(device, IoctlStorageQueryProperty, input, input.Length, output, output.Length, out int n, IntPtr.Zero) && n >= 8 ? output : null;
    }

    private static string AsciiAt(byte[] buffer, int offset)
    {
        if (offset <= 0 || offset >= buffer.Length) return "";
        int end = Array.IndexOf(buffer, (byte)0, offset);
        return Encoding.ASCII.GetString(buffer, offset, (end < 0 ? buffer.Length : end) - offset).Trim();
    }

    private static string BusName(int bus) => bus switch
    {
        17 => "NVMe", 11 => "SATA", 3 => "ATA", 7 => "USB", 8 => "RAID", 10 => "SAS", 1 => "SCSI", 12 => "SD", 13 => "MMC", 14 => "virtuel", 15 => "virtuel", 18 => "SCM", 19 => "UFS", _ => "autre"
    };

    /// <summary>
    /// Compteurs d'activité que Windows tient pour un disque (« PhysicalDrive0 ») ou un volume (« C: ») depuis son démarrage :
    /// octets, temps passé à lire et écrire, temps de repos, accès. Temps en 100 ns.
    /// </summary>
    internal readonly record struct DiskTimes(long Read, long Written, long Busy, long Idle, uint Accesses, long At)
    {
        /// <summary>Durée moyenne d'un accès depuis <paramref name="before"/>, en ms ; 0 sans accès.</summary>
        public double AccessMs(DiskTimes before)
        {
            uint accesses = unchecked(Accesses - before.Accesses);   // compteur sur 32 bits : il repart de zéro
            return accesses == 0 ? 0 : Math.Max(0, Busy - before.Busy) / 10000.0 / accesses;
        }

        /// <summary>Part du temps occupée et octets par seconde depuis <paramref name="before"/> ; null sans temps écoulé.</summary>
        public (double Active, double Read, double Written)? Since(DiskTimes before)
        {
            double span = At - before.At;
            if (span <= 0) return null;
            return (Math.Clamp(100 - 100 * (Idle - before.Idle) / span, 0, 100), Math.Max(0, Read - before.Read) * 1e7 / span, Math.Max(0, Written - before.Written) * 1e7 / span);
        }
    }

    /// <summary>
    /// Lecture directe de ces compteurs (IOCTL_DISK_PERFORMANCE), sans droit particulier. Passer par les catégories de
    /// compteurs de Windows chargeait dans AstraHub plus de soixante modules étrangers (téléphonie, impression, recherche…).
    /// </summary>
    internal static DiskTimes? Times(string name)
    {
        using var device = Open(@"\\.\" + name);
        if (device.IsInvalid) return null;
        byte[] b = new byte[88];   // DISK_PERFORMANCE
        if (!DeviceIoControl(device, 0x00070020, null, 0, b, b.Length, out int n, IntPtr.Zero) || n < 64) return null;
        long At(int i) => BitConverter.ToInt64(b, i);
        return new(At(0), At(8), At(16) + At(24), At(32), unchecked(BitConverter.ToUInt32(b, 40) + BitConverter.ToUInt32(b, 44)), At(56));
    }

    /// <summary>Lettre de lecteur → numéros des disques physiques qui portent ce volume.</summary>
    private static List<int> DiskNumbersOf(string letter)
    {
        var list = new List<int>();
        using var volume = Open(@"\\.\" + letter.TrimEnd('\\'));
        if (volume.IsInvalid) return list;
        byte[] output = new byte[8 + 24 * 16];
        if (!DeviceIoControl(volume, IoctlVolumeDiskExtents, null, 0, output, output.Length, out _, IntPtr.Zero)) return list;
        int count = BitConverter.ToInt32(output, 0);
        for (int i = 0; i < count && 8 + i * 24 + 4 <= output.Length; i++) list.Add(BitConverter.ToInt32(output, 8 + i * 24));
        return list;
    }

    /// <summary>Disques physiques fixes présents, avec leurs volumes et leur santé.</summary>
    public static List<DiskInfo> Read()
    {
        var volumes = new Dictionary<int, List<VolumeUse>>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                var use = new VolumeUse(drive.Name.TrimEnd('\\'), drive.TotalSize, drive.TotalFreeSpace);
                foreach (int disk in DiskNumbersOf(use.Letter))
                {
                    if (!volumes.TryGetValue(disk, out var list)) volumes[disk] = list = new List<VolumeUse>();
                    list.Add(use);
                }
            }
            catch (Exception e) { Log.Error("Volume " + drive.Name, e); }
        }

        var disks = new List<DiskInfo>();
        for (int index = 0; index < 32; index++)
        {
            try
            {
                using var device = Open($@"\\.\PhysicalDrive{index}");
                if (device.IsInvalid) continue;
                byte[]? descriptor = Query(device, 0 /*StorageDeviceProperty*/, 1024);
                if (descriptor == null) continue;
                if (descriptor[10] != 0) continue;   // support amovible (clé USB, lecteur de cartes)
                string vendor = AsciiAt(descriptor, BitConverter.ToInt32(descriptor, 12)), product = AsciiAt(descriptor, BitConverter.ToInt32(descriptor, 16));
                int bus = BitConverter.ToInt32(descriptor, 28);
                string model = (vendor.Length > 0 && !product.StartsWith(vendor, StringComparison.OrdinalIgnoreCase) ? vendor + " " + product : product).Trim();
                if (model.Length == 0) model = "Disque " + index;

                // SSD = pas de pénalité de positionnement (pas de tête de lecture à déplacer)
                byte[]? seek = Query(device, 7 /*StorageDeviceSeekPenaltyProperty*/, 12);
                bool ssd = bus == 17 || (seek != null && seek[8] == 0);

                long size = 0;
                byte[] geometry = new byte[64];
                if (DeviceIoControl(device, IoctlDiskGeometryEx, null, 0, geometry, geometry.Length, out _, IntPtr.Zero)) size = BitConverter.ToInt64(geometry, 24);

                var health = bus == 17 ? NvmeHealth(device) : AtaHealth(index);
                disks.Add(new DiskInfo(index, model, BusName(bus), ssd, size, volumes.GetValueOrDefault(index) ?? new List<VolumeUse>(), health)
                    { Firmware = AsciiAt(descriptor, BitConverter.ToInt32(descriptor, 20)).Trim() });
            }
            catch (Exception e) { Log.Error("Disque " + index, e); }
        }
        return disks;
    }

    private static long Low64(byte[] b, int offset) => (long)Math.Min(BitConverter.ToUInt64(b, offset), long.MaxValue);

    /// <summary>Journal « SMART / Health Information » (page 02h) d'un disque NVMe.</summary>
    private static DiskHealth NvmeHealth(SafeFileHandle device)
    {
        const int dataOffset = 40, logSize = 512;
        byte[] buffer = new byte[8 + dataOffset + logSize];
        BitConverter.GetBytes(50).CopyTo(buffer, 0);           // StorageDeviceProtocolSpecificProperty
        BitConverter.GetBytes(3).CopyTo(buffer, 8);            // ProtocolTypeNvme
        BitConverter.GetBytes(2).CopyTo(buffer, 12);           // NVMeDataTypeLogPage
        BitConverter.GetBytes(2).CopyTo(buffer, 16);           // page 02h : santé
        BitConverter.GetBytes(dataOffset).CopyTo(buffer, 24);  // ProtocolDataOffset
        BitConverter.GetBytes(logSize).CopyTo(buffer, 28);     // ProtocolDataLength
        if (!DeviceIoControl(device, IoctlStorageQueryProperty, buffer, buffer.Length, buffer, buffer.Length, out int n, IntPtr.Zero) || n < 8 + dataOffset + 180)
        {
            int error = Marshal.GetLastWin32Error();
            return new DiskHealth(-1, "Inconnu", error == 5 ? "Droits administrateur requis pour lire le journal SMART." : $"Le disque n'a pas fourni son journal SMART (code {error}).");
        }
        int at = 8 + BitConverter.ToInt32(buffer, 8 + 16);     // début réel des données, annoncé par le pilote
        if (at < 8 + dataOffset || at + 180 > buffer.Length) at = 8 + dataOffset;

        int warning = buffer[at], kelvin = BitConverter.ToUInt16(buffer, at + 1);
        int spare = buffer[at + 3], spareThreshold = buffer[at + 4], used = buffer[at + 5];
        long unitsWritten = Low64(buffer, at + 48), hours = Low64(buffer, at + 128), unsafeShutdowns = Low64(buffer, at + 144), mediaErrors = Low64(buffer, at + 160);
        int? temperature = kelvin is > 200 and < 500 ? kelvin - 273 : null;
        int life = Math.Clamp(100 - used, 0, 100);
        double writtenTB = unitsWritten * 512000.0 / 1e12;     // une unité = 1000 blocs de 512 octets

        var problems = new List<string>();
        int level = 0;
        if ((warning & 0x01) != 0 || spare < spareThreshold) { level = 2; problems.Add("réserve de blocs sous le seuil du fabricant"); }
        if ((warning & 0x04) != 0) { level = 2; problems.Add("fiabilité dégradée signalée par le disque"); }
        if ((warning & 0x08) != 0) { level = 2; problems.Add("disque passé en lecture seule"); }
        if (used >= 100) { level = 2; problems.Add("durée de vie annoncée par le fabricant atteinte"); }
        if (level < 2)
        {
            if ((warning & 0x02) != 0) { level = 1; problems.Add("température hors des limites du disque"); }
            if (used >= 90) { level = 1; problems.Add("durée de vie presque atteinte"); }
            if (mediaErrors > 0) { level = 1; problems.Add(Fmt.Agree(mediaErrors, $"{mediaErrors} erreur(s) de données enregistrée(s)")); }
        }
        string status = level == 0 ? "Bon" : level == 1 ? "À surveiller" : "Critique";
        string detail = problems.Count > 0 ? char.ToUpper(problems[0][0]) + string.Join(" ; ", problems)[1..] + "." : "Aucune alerte dans le journal du disque.";
        return new DiskHealth(level, status, detail, life, temperature, spare, hours, writtenTB, mediaErrors, unsafeShutdowns, "journal SMART NVMe");
    }

    /// <summary>Attributs SMART d'un disque SATA (demande un accès en lecture au disque, donc les droits administrateur).</summary>
    private static DiskHealth AtaHealth(int index)
    {
        using var device = Open($@"\\.\PhysicalDrive{index}", 0xC0000000 /*lecture + écriture*/);
        if (device.IsInvalid)
            return new DiskHealth(-1, "Inconnu", Marshal.GetLastWin32Error() == 5 ? "Droits administrateur requis pour lire les attributs SMART." : "Attributs SMART inaccessibles sur ce disque.");
        byte[] output = new byte[4 + 512];
        if (!DeviceIoControl(device, IoctlStoragePredictFailure, null, 0, output, output.Length, out int n, IntPtr.Zero) || n < 4 + 362)
            return new DiskHealth(-1, "Inconnu", "Ce disque n'expose pas ses attributs SMART à Windows.");

        bool failing = BitConverter.ToInt32(output, 0) != 0;
        int? temperature = null, life = null; long? hours = null, reallocated = null;
        for (int i = 0; i < 30; i++)
        {
            int at = 4 + 2 + i * 12;                 // table : identifiant, drapeaux (2), valeur, pire, brut (6), réservé
            int id = output[at], value = output[at + 3];
            long raw = BitConverter.ToUInt32(output, at + 5) | ((long)BitConverter.ToUInt16(output, at + 9) << 32);
            switch (id)
            {
                case 194 or 190 when temperature == null && (raw & 0xFF) is > 0 and < 120: temperature = (int)(raw & 0xFF); break;
                case 9: hours = raw & 0xFFFFFFFF; break;
                case 5: reallocated = raw & 0xFFFFFFFF; break;
                case 231 or 233 or 202 or 177 or 169 when life == null && value is > 0 and <= 100: life = value; break;   // usure, selon le fabricant
            }
        }
        int level = failing ? 2 : reallocated > 0 || life <= 10 ? 1 : 0;
        string detail = failing ? "Le disque annonce une panne imminente (SMART)."
            : reallocated is > 0 and long moved ? Fmt.Agree(moved, $"{moved} secteur(s) réalloué(s).") : "Aucune alerte SMART.";
        return new DiskHealth(level, level == 0 ? "Bon" : level == 1 ? "À surveiller" : "Critique", detail, life, temperature, null, hours, null, null, null, "attributs SMART");
    }
}
