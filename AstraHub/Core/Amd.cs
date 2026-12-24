using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>Réglage du pilote AMD accessible par ADLX. Les valeurs sont des entiers (0/1 pour les interrupteurs).</summary>
public enum AmdSetting
{
    // Par écran
    FreeSync, Vsr, Saturation, Hue,
    // Par carte graphique
    AntiLag, Chill, EnhancedSync, VSyncMode,
    ImageSharpening, Sharpness, AnisotropicOn, AnisotropicLevel, TessellationMode, TessellationLevel,
    /// <summary>Radeon Chill : FPS minimum et maximum (égaux, ils font une limite d'images).</summary>
    ChillMin, ChillMax,
    /// <summary>Radeon Boost : image moins fine pendant les mouvements rapides, pour plus d'images par seconde. Exclusif avec Chill.</summary>
    RadeonBoost,
    /// <summary>Radeon Super Resolution : réglage global, lecture seule (exclusif avec Radeon Boost sur certaines cartes).</summary>
    SuperResolution,
    /// <summary>AMD Fluid Motion Frames (génération d'images du pilote) : réglage global, cible « global ».</summary>
    FluidMotion
}

/// <summary>Limite de puissance d'une carte dédiée (en % d'écart à la valeur d'usine) et plage autorisée par AMD.</summary>
public record AmdPower(string Key, string Target, int Value, int Min, int Max);

/// <summary>
/// Relevé complet d'une carte graphique par son pilote. Toute valeur que la carte ne donne pas est null. Fréquences en MHz,
/// températures en °C, puissance en watts, ventilateur en tours/min ou en %, mémoire en octets, tension en millivolts.
/// </summary>
public sealed record GpuReading(string Name, bool Integrated, double? Usage, double? Temp, double? Hotspot, int? Clock, int? MemoryClock, double? Watts, bool WholeCard,
    int? FanRpm, int? FanPercent, long? MemoryUsed, long MemoryTotal, string MemoryType, int? Millivolts);

/// <summary>Valeur lue sur une cible (écran ou carte graphique) qui prend en charge le réglage.</summary>
public record AmdValue(string Key, string Target, int Value, int Min, int Max);

/// <summary>
/// Accès au pilote AMD Radeon par ADLX (amdadlx64.dll, installée avec le pilote Adrenalin).
/// ADLX expose des interfaces C++ : on appelle leurs méthodes virtuelles par leur position dans la table,
/// telle que publiée dans les en-têtes du SDK (ISystem.h, IDisplays.h, IDisplaySettings.h, I3DSettings.h).
/// Sans carte ou pilote AMD, <see cref="Available"/> vaut false et rien n'est appelé.
/// </summary>
public static unsafe class Amd
{
    [DllImport("amdadlx64.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int ADLXQueryFullVersion(out ulong fullVersion);
    [DllImport("amdadlx64.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int ADLXInitialize(ulong version, out IntPtr system);
    [DllImport("amdadlx64.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int ADLXTerminate();

    private static readonly object Gate = new();
    private static IntPtr _system;
    private static bool _tried;

    public static string Status { get; private set; } = "non initialisé";

    public static bool Available
    {
        get { lock (Gate) { Init(); return _system != IntPtr.Zero; } }
    }

    private static void Init()
    {
        if (_tried) return;
        _tried = true;
        try
        {
            // Version 1.0 du contrat : toutes les interfaces utilisées ici existent depuis la première version d'ADLX.
            ulong wanted = 1UL << 48;
            int r = ADLXInitialize(wanted, out _system);
            if (r != 0 && ADLXQueryFullVersion(out ulong dllVersion) == 0)
                r = ADLXInitialize(dllVersion, out _system);
            if (r != 0 || _system == IntPtr.Zero) { _system = IntPtr.Zero; Status = $"ADLX a refusé l'initialisation (code {r})"; return; }
            Status = "pilote AMD détecté";
        }
        catch (DllNotFoundException) { Status = "pilote AMD Adrenalin absent"; }
        catch (EntryPointNotFoundException) { Status = "pilote AMD trop ancien (ADLX incomplet)"; }
        catch (BadImageFormatException) { Status = "bibliothèque ADLX incompatible"; }
        catch (Exception e) { Status = "ADLX indisponible : " + e.Message; }
    }

    public static void Shutdown()
    {
        lock (Gate)
        {
            if (_system == IntPtr.Zero) return;
            try { ADLXTerminate(); } catch { }
            _system = IntPtr.Zero;
        }
    }

    // ───────────── Appels par position dans la table virtuelle ─────────────
    private static void* Slot(IntPtr obj, int index) => (*(void***)obj)[index];
    private static void Release(IntPtr obj) { if (obj != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(obj, 1))(obj); }
    private static int GetObj(IntPtr obj, int slot, out IntPtr result)
    {
        IntPtr p = IntPtr.Zero;
        int r = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(obj, slot))(obj, &p);
        result = p; return r;
    }
    private static int GetObj(IntPtr obj, int slot, IntPtr arg, out IntPtr result)
    {
        IntPtr p = IntPtr.Zero;
        int r = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Slot(obj, slot))(obj, arg, &p);
        result = p; return r;
    }
    private static bool GetBool(IntPtr obj, int slot, out bool value)
    {
        byte b = 0;
        int r = ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Slot(obj, slot))(obj, &b);
        value = b != 0; return r == 0;
    }
    private static int SetBool(IntPtr obj, int slot, bool value) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)Slot(obj, slot))(obj, value ? (byte)1 : (byte)0);
    private static bool GetInt(IntPtr obj, int slot, out int value)
    {
        int v = 0;
        int r = ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(obj, slot))(obj, &v);
        value = v; return r == 0;
    }
    private static int SetInt(IntPtr obj, int slot, int value) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Slot(obj, slot))(obj, value);
    private static bool GetRange(IntPtr obj, int slot, out int min, out int max)
    {
        int* range = stackalloc int[3];   // ADLX_IntRange { minValue, maxValue, step }
        int r = ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(obj, slot))(obj, range);
        min = range[0]; max = range[1]; return r == 0;
    }
    private static string GetString(IntPtr obj, int slot)
    {
        IntPtr s = IntPtr.Zero;
        int r = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(obj, slot))(obj, &s);
        return r == 0 && s != IntPtr.Zero ? Marshal.PtrToStringAnsi(s) ?? "" : "";
    }

    // Positions (en-têtes du SDK ADLX)
    private const int SysGetGpus = 1, SysGetDisplayServices = 3, SysGet3DServices = 7;
    private const int ListSize = 3, ListAt = 11;   // 11 = At typé (At_DisplayList / At_GPUList) ; l'At générique (7) répond « interface inconnue »
    private const int DisplayName = 6, DisplayUniqueId = 13, GpuName = 7, GpuUniqueId = 18;
    private const int DsGetDisplays = 4, DsGetFreeSync = 9, DsGetVsr = 10, DsGetCustomColor = 16;
    private const int S3GetAntiLag = 3, S3GetChill = 4, S3GetBoost = 5, S3GetImageSharpening = 6, S3GetEnhancedSync = 7, S3GetVSync = 8,
        S3GetAnisotropic = 12, S3GetTessellation = 13, S3GetSuperResolution = 14;

    private static bool IsDisplaySetting(AmdSetting s) => s is AmdSetting.FreeSync or AmdSetting.Vsr or AmdSetting.Saturation or AmdSetting.Hue;

    private delegate void Visitor(string key, string name, IntPtr feature);

    /// <summary>Parcourt les écrans ou les cartes et fournit l'objet ADLX du réglage demandé pour chacun.</summary>
    private static void ForEach(AmdSetting setting, Visitor visit)
    {
        lock (Gate)
        {
            Init();
            if (_system == IntPtr.Zero) return;
            if (setting == AmdSetting.FluidMotion) { ForGlobalFluidMotion(visit); return; }
            if (setting == AmdSetting.SuperResolution) { ForGlobalSuperResolution(visit); return; }
            bool display = IsDisplaySetting(setting);
            IntPtr services = IntPtr.Zero, list = IntPtr.Zero, displayServices = IntPtr.Zero;
            try
            {
                if (display)
                {
                    if (GetObj(_system, SysGetDisplayServices, out displayServices) != 0 || displayServices == IntPtr.Zero) return;
                    if (GetObj(displayServices, DsGetDisplays, out list) != 0 || list == IntPtr.Zero) return;
                    services = displayServices;
                }
                else
                {
                    if (GetObj(_system, SysGet3DServices, out services) != 0 || services == IntPtr.Zero) return;
                    if (GetObj(_system, SysGetGpus, out list) != 0 || list == IntPtr.Zero) return;
                }

                uint count = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(list, ListSize))(list);
                for (uint i = 0; i < count && i < 16; i++)
                {
                    IntPtr item = IntPtr.Zero, feature = IntPtr.Zero;
                    try
                    {
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(list, ListAt))(list, i, &item) != 0 || item == IntPtr.Zero) continue;
                        string name, key;
                        if (display)
                        {
                            name = GetString(item, DisplayName);
                            nuint id = 0;
                            ((delegate* unmanaged[Stdcall]<IntPtr, nuint*, int>)Slot(item, DisplayUniqueId))(item, &id);
                            key = "ecran:" + id;
                        }
                        else
                        {
                            name = GetString(item, GpuName);
                            GetInt(item, GpuUniqueId, out int id);
                            key = "gpu:" + id;
                        }
                        int getter = setting switch
                        {
                            AmdSetting.FreeSync => DsGetFreeSync,
                            AmdSetting.Vsr => DsGetVsr,
                            AmdSetting.Saturation or AmdSetting.Hue => DsGetCustomColor,
                            AmdSetting.AntiLag => S3GetAntiLag,
                            AmdSetting.Chill or AmdSetting.ChillMin or AmdSetting.ChillMax => S3GetChill,
                            AmdSetting.RadeonBoost => S3GetBoost,
                            AmdSetting.EnhancedSync => S3GetEnhancedSync,
                            AmdSetting.ImageSharpening or AmdSetting.Sharpness => S3GetImageSharpening,
                            AmdSetting.AnisotropicOn or AmdSetting.AnisotropicLevel => S3GetAnisotropic,
                            AmdSetting.TessellationMode or AmdSetting.TessellationLevel => S3GetTessellation,
                            _ => S3GetVSync
                        };
                        if (GetObj(services, getter, item, out feature) != 0 || feature == IntPtr.Zero) continue;
                        visit(key, name, feature);
                    }
                    finally { Release(feature); Release(item); }
                }
            }
            catch (Exception e) { Log.Error("ADLX / " + setting, e); }
            finally
            {
                Release(list);
                if (display) Release(displayServices); else Release(services);
            }
        }
    }

    /// <summary>AFMF : réglage global du pilote, par IADLX3DSettingsServices1 (IsSupported 3, IsEnabled 4, SetEnabled 5).</summary>
    private static void ForGlobalFluidMotion(Visitor visit)
    {
        IntPtr s3 = IntPtr.Zero, s31 = IntPtr.Zero, fmf = IntPtr.Zero;
        try
        {
            if (GetObj(_system, SysGet3DServices, out s3) != 0 || s3 == IntPtr.Zero) return;
            fixed (char* iid = "IADLX3DSettingsServices1")
            {
                IntPtr p = IntPtr.Zero;
                if (((delegate* unmanaged[Stdcall]<IntPtr, char*, IntPtr*, int>)Slot(s3, 2))(s3, iid, &p) != 0 || p == IntPtr.Zero) return;
                s31 = p;
            }
            if (GetObj(s31, S31GetFluidMotion, out fmf) != 0 || fmf == IntPtr.Zero) return;
            visit("global", "AMD Fluid Motion Frames", fmf);
        }
        catch (Exception e) { Log.Error("ADLX / AFMF", e); }
        finally { Release(fmf); Release(s31); Release(s3); }
    }

    /// <summary>Radeon Super Resolution : réglage global du pilote (IsSupported 3, IsEnabled 4).</summary>
    private static void ForGlobalSuperResolution(Visitor visit)
    {
        IntPtr s3 = IntPtr.Zero, rsr = IntPtr.Zero;
        try
        {
            if (GetObj(_system, SysGet3DServices, out s3) != 0 || s3 == IntPtr.Zero) return;
            if (GetObj(s3, S3GetSuperResolution, out rsr) != 0 || rsr == IntPtr.Zero) return;
            visit("global", "Radeon Super Resolution", rsr);
        }
        catch (Exception e) { Log.Error("ADLX / RSR", e); }
        finally { Release(rsr); Release(s3); }
    }

    // Mesures (IPerformanceMonitoring.h) : services de suivi, puis relevé d'une carte.
    private const int SysGetPerformance = 9, PmCurrentGpu = 18, GpuType = 5, MetricPower = 9, MetricBoardPower = 10;

    private static double? GetDouble(IntPtr obj, int slot)
    {
        double v = 0;
        return ((delegate* unmanaged[Stdcall]<IntPtr, double*, int>)Slot(obj, slot))(obj, &v) == 0 && v > 0 && v < 2000 ? v : null;
    }

    /// <summary>
    /// Puissance des cartes dédiées AMD (W). Board : carte entière (« Total Board Power »), sinon la puce seule. Le circuit
    /// graphique intégré est ignoré : le compteur du processeur le comprend déjà.
    /// </summary>
    public static (double? Watts, bool Board, int Cards) ReadPower()
    {
        lock (Gate)
        {
            Init();
            if (_system == IntPtr.Zero) return (null, false, 0);
            IntPtr services = IntPtr.Zero, list = IntPtr.Zero;
            double? watts = null;
            bool board = true;
            int cards = 0;
            try
            {
                if (GetObj(_system, SysGetPerformance, out services) != 0 || services == IntPtr.Zero) return (null, false, 0);
                if (GetObj(_system, SysGetGpus, out list) != 0 || list == IntPtr.Zero) return (null, false, 0);
                uint count = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(list, ListSize))(list);
                for (uint i = 0; i < count && i < 16; i++)
                {
                    IntPtr gpu = IntPtr.Zero, metrics = IntPtr.Zero;
                    try
                    {
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(list, ListAt))(list, i, &gpu) != 0 || gpu == IntPtr.Zero) continue;
                        if (!GetInt(gpu, GpuType, out int type) || type == 1 /*GPUTYPE_INTEGRATED*/) continue;
                        cards++;
                        if (GetObj(services, PmCurrentGpu, gpu, out metrics) != 0 || metrics == IntPtr.Zero) continue;
                        double? total = GetDouble(metrics, MetricBoardPower);
                        if (total == null) { total = GetDouble(metrics, MetricPower); if (total != null) board = false; }
                        if (total != null) watts = (watts ?? 0) + total;
                    }
                    finally { Release(metrics); Release(gpu); }
                }
            }
            catch (Exception e) { Log.Error("ADLX / puissance", e); }
            finally { Release(list); Release(services); }
            return (watts, board, cards);
        }
    }

    // IADLXGPUMetrics : GPUUsage (4), GPUClockSpeed (5, MHz), GPUTemperature (7), GPUHotspotTemperature (8).
    private const int MetricUsage = 4, MetricClock = 5, MetricTemp = 7, MetricHotspot = 8;

    /// <summary>Charge (%) et fréquence (MHz, null si inconnue) de la carte dédiée AMD la plus chargée ; null si aucune n'est lisible.</summary>
    public static (double Usage, int? Clock)? ReadGpuLoad()
    {
        lock (Gate)
        {
            Init();
            if (_system == IntPtr.Zero) return null;
            IntPtr services = IntPtr.Zero, list = IntPtr.Zero;
            (double Usage, int? Clock)? best = null;
            try
            {
                if (GetObj(_system, SysGetPerformance, out services) != 0 || services == IntPtr.Zero) return null;
                if (GetObj(_system, SysGetGpus, out list) != 0 || list == IntPtr.Zero) return null;
                uint count = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(list, ListSize))(list);
                for (uint i = 0; i < count && i < 16; i++)
                {
                    IntPtr gpu = IntPtr.Zero, metrics = IntPtr.Zero;
                    try
                    {
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(list, ListAt))(list, i, &gpu) != 0 || gpu == IntPtr.Zero) continue;
                        if (!GetInt(gpu, GpuType, out int type) || type == 1 /*GPUTYPE_INTEGRATED*/) continue;
                        if (GetObj(services, PmCurrentGpu, gpu, out metrics) != 0 || metrics == IntPtr.Zero) continue;
                        // Lecture directe : une carte au repos est à 0 %, valeur valable ici.
                        double usage = 0;
                        if (((delegate* unmanaged[Stdcall]<IntPtr, double*, int>)Slot(metrics, MetricUsage))(metrics, &usage) != 0 || double.IsNaN(usage)) continue;
                        usage = Math.Clamp(usage, 0, 100);
                        int? clock = GetInt(metrics, MetricClock, out int mhz) && mhz > 0 ? mhz : null;
                        if (best == null || usage > best.Value.Usage) best = (usage, clock);
                    }
                    finally { Release(metrics); Release(gpu); }
                }
            }
            catch (Exception e) { Log.Error("ADLX / charge", e); }
            finally { Release(list); Release(services); }
            return best;
        }
    }

    /// <summary>Charge (%) et température (°C) de la carte dédiée AMD la plus chargée ; null si aucune n'est lisible.</summary>
    public static (double? Usage, double? Temp, double? Hotspot, int? Clock, double? BoardWatts, int? Id)? ReadGpuSensors()
    {
        lock (Gate)
        {
            Init();
            if (_system == IntPtr.Zero) return null;
            IntPtr services = IntPtr.Zero, list = IntPtr.Zero;
            (double? Usage, double? Temp, double? Hotspot, int? Clock, double? BoardWatts, int? Id)? best = null;
            try
            {
                if (GetObj(_system, SysGetPerformance, out services) != 0 || services == IntPtr.Zero) return null;
                if (GetObj(_system, SysGetGpus, out list) != 0 || list == IntPtr.Zero) return null;
                uint count = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(list, ListSize))(list);
                for (uint i = 0; i < count && i < 16; i++)
                {
                    IntPtr gpu = IntPtr.Zero, metrics = IntPtr.Zero;
                    try
                    {
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(list, ListAt))(list, i, &gpu) != 0 || gpu == IntPtr.Zero) continue;
                        if (!GetInt(gpu, GpuType, out int type) || type == 1 /*GPUTYPE_INTEGRATED*/) continue;
                        if (GetObj(services, PmCurrentGpu, gpu, out metrics) != 0 || metrics == IntPtr.Zero) continue;
                        double? temp = GetDouble(metrics, MetricTemp);
                        double raw = 0;
                        double? usage = ((delegate* unmanaged[Stdcall]<IntPtr, double*, int>)Slot(metrics, MetricUsage))(metrics, &raw) == 0
                            && raw is >= 0 and <= 100 ? raw : null;
                        var hotspot = GetDouble(metrics, MetricHotspot);
                        if (temp == null && usage == null && hotspot == null) continue;
                        if (best == null || (usage ?? -1) > (best.Value.Usage ?? -1))
                            best = (usage, temp, hotspot, GetInt(metrics, MetricClock, out int mhz) && mhz > 0 ? mhz : null,
                                GetDouble(metrics, MetricBoardPower), GetInt(gpu, GpuUniqueId, out int id) ? id : null);
                    }
                    finally { Release(metrics); Release(gpu); }
                }
            }
            catch (Exception e) { Log.Error("ADLX / capteurs", e); }
            finally { Release(list); Release(services); }
            return best;
        }
    }

    // Suite de IADLXGPUMetrics, vérifiée carte en main : fréquence mémoire (6), ventilateur (11, tr/min), mémoire (12, Mo), tension (13, mV).
    // IADLXGPU : taille de la mémoire (11, Mo) et son type (12, « GDDR6 »).
    private const int MetricMemoryClock = 6, MetricFan = 11, MetricMemory = 12, MetricVoltage = 13, GpuMemorySize = 11, GpuMemoryType = 12;

    /// <summary>Tous les capteurs de chaque carte AMD, circuit intégré au processeur compris. Lecture seule ; vide sans pilote AMD.</summary>
    public static List<GpuReading> ReadCards()
    {
        var cards = new List<GpuReading>();
        lock (Gate)
        {
            Init();
            if (_system == IntPtr.Zero) return cards;
            IntPtr services = IntPtr.Zero, list = IntPtr.Zero;
            try
            {
                if (GetObj(_system, SysGetPerformance, out services) != 0 || services == IntPtr.Zero) return cards;
                if (GetObj(_system, SysGetGpus, out list) != 0 || list == IntPtr.Zero) return cards;
                uint count = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(list, ListSize))(list);
                for (uint i = 0; i < count && i < 16; i++)
                {
                    IntPtr gpu = IntPtr.Zero, m = IntPtr.Zero;
                    try
                    {
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(list, ListAt))(list, i, &gpu) != 0 || gpu == IntPtr.Zero) continue;
                        bool integrated = GetInt(gpu, GpuType, out int type) && type == 1;
                        if (GetObj(services, PmCurrentGpu, gpu, out m) != 0 || m == IntPtr.Zero) continue;
                        int? Whole(int slot, int max) => GetInt(m, slot, out int v) && v > 0 && v <= max ? v : null;
                        double raw = 0;
                        double? usage = ((delegate* unmanaged[Stdcall]<IntPtr, double*, int>)Slot(m, MetricUsage))(m, &raw) == 0 && raw is >= 0 and <= 100 ? raw : null;
                        double? board = GetDouble(m, MetricBoardPower);
                        GetInt(gpu, GpuMemorySize, out int total);
                        cards.Add(new GpuReading(GetString(gpu, GpuName), integrated, usage, GetDouble(m, MetricTemp), GetDouble(m, MetricHotspot),
                            Whole(MetricClock, 10000), Whole(MetricMemoryClock, 20000), board ?? (integrated ? null : GetDouble(m, MetricPower)), board != null,
                            // Zéro est une vraie valeur : les ventilateurs s'arrêtent au repos.
                            !integrated && GetInt(m, MetricFan, out int rpm) && rpm is >= 0 and < 10000 ? rpm : null, null,
                            Whole(MetricMemory, 1 << 20) is int mb ? (long)mb << 20 : null, (long)Math.Max(0, total) << 20, GetString(gpu, GpuMemoryType), Whole(MetricVoltage, 3000)));
                    }
                    finally { Release(m); Release(gpu); }
                }
            }
            catch (Exception e) { Log.Error("ADLX / relevé complet", e); }
            finally { Release(list); Release(services); }
        }
        return cards;
    }

    // IADLXGPU1 (ADLX 1.2) : PCIBusType (19), PCIBusLaneWidth (20). IADLXGPU : PNPString (9).
    private const int GpuPnp = 9, Gpu1BusType = 19, Gpu1LaneWidth = 20;

    /// <summary>
    /// Liaison PCIe des cartes dédiées AMD selon le pilote : nombre de lignes et génération (3 = PCIe 3.0…), avec l'identifiant
    /// Plug-and-Play de la carte. Lecture seule. Vide si le pilote ne le donne pas (ADLX antérieur à 1.2).
    /// </summary>
    public static List<(string Pnp, int Lanes, int Gen)> ReadPcie()
    {
        var found = new List<(string, int, int)>();
        lock (Gate)
        {
            Init();
            if (_system == IntPtr.Zero) return found;
            IntPtr list = IntPtr.Zero;
            try
            {
                if (GetObj(_system, SysGetGpus, out list) != 0 || list == IntPtr.Zero) return found;
                uint count = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(list, ListSize))(list);
                for (uint i = 0; i < count && i < 16; i++)
                {
                    IntPtr gpu = IntPtr.Zero, gpu1 = IntPtr.Zero;
                    try
                    {
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(list, ListAt))(list, i, &gpu) != 0 || gpu == IntPtr.Zero) continue;
                        if (!GetInt(gpu, GpuType, out int type) || type == 1 /*GPUTYPE_INTEGRATED*/) continue;
                        fixed (char* iid = "IADLXGPU1")
                        {
                            IntPtr p = IntPtr.Zero;
                            if (((delegate* unmanaged[Stdcall]<IntPtr, char*, IntPtr*, int>)Slot(gpu, 2))(gpu, iid, &p) != 0 || p == IntPtr.Zero) continue;
                            gpu1 = p;
                        }
                        if (!GetInt(gpu1, Gpu1LaneWidth, out int lanes) || lanes is <= 0 or > 32) continue;
                        GetInt(gpu1, Gpu1BusType, out int bus);
                        // ADLX_PCI_BUS_TYPE : 3 PCIe, 4 PCIe 2.0, 5 PCIe 3.0, 6 PCIe 4.0, 7 PCIe 5.0
                        int gen = bus switch { 3 => 1, >= 4 and <= 8 => bus - 2, _ => 0 };
                        found.Add((GetString(gpu, GpuPnp), lanes, gen));
                    }
                    finally { Release(gpu1); Release(gpu); }
                }
            }
            catch (Exception e) { Log.Error("ADLX / PCIe", e); }
            finally { Release(list); }
        }
        return found;
    }

    // IADLX3DSettingsServices1 (I3DSettings1.h) : GetAMDFluidMotionFrames (17), après les 14 méthodes de IADLX3DSettingsServices.
    // IADLX3DAMDFluidMotionFrames : IsSupported (3), IsEnabled (4).
    private const int S31GetFluidMotion = 17, FluidSupported = 3, FluidEnabled = 4;

    /// <summary>
    /// Génération d'images du pilote (AMD Fluid Motion Frames) activée dans le réglage global d'Adrenalin. Lecture seule.
    /// Null si le pilote ne la propose pas ou ne répond pas. Un profil de jeu propre à un jeu n'est pas visible ici.
    /// </summary>
    public static bool? FluidMotionFrames()
    {
        lock (Gate)
        {
            Init();
            if (_system == IntPtr.Zero) return null;
            IntPtr s3 = IntPtr.Zero, s31 = IntPtr.Zero, fmf = IntPtr.Zero;
            try
            {
                if (GetObj(_system, SysGet3DServices, out s3) != 0 || s3 == IntPtr.Zero) return null;
                fixed (char* iid = "IADLX3DSettingsServices1")
                {
                    IntPtr p = IntPtr.Zero;
                    if (((delegate* unmanaged[Stdcall]<IntPtr, char*, IntPtr*, int>)Slot(s3, 2))(s3, iid, &p) != 0 || p == IntPtr.Zero) return null;
                    s31 = p;
                }
                if (GetObj(s31, S31GetFluidMotion, out fmf) != 0 || fmf == IntPtr.Zero) return null;
                if (!GetBool(fmf, FluidSupported, out bool supported) || !supported) return null;
                return GetBool(fmf, FluidEnabled, out bool on) ? on : null;
            }
            catch (Exception e) { Log.Error("ADLX / AFMF", e); return null; }
            finally { Release(fmf); Release(s31); Release(s3); }
        }
    }

    /// <summary>
    /// Clés (« gpu:… ») des cartes dédiées AMD ; s'il n'y en a aucune (processeur graphique seul), toutes les cartes.
    /// C'est sur elles que tournent les jeux.
    /// </summary>
    public static HashSet<string> GameGpuKeys()
    {
        var discrete = new HashSet<string>();
        var all = new HashSet<string>();
        lock (Gate)
        {
            Init();
            if (_system == IntPtr.Zero) return all;
            IntPtr list = IntPtr.Zero;
            try
            {
                if (GetObj(_system, SysGetGpus, out list) != 0 || list == IntPtr.Zero) return all;
                uint count = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(list, ListSize))(list);
                for (uint i = 0; i < count && i < 16; i++)
                {
                    IntPtr gpu = IntPtr.Zero;
                    try
                    {
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(list, ListAt))(list, i, &gpu) != 0 || gpu == IntPtr.Zero) continue;
                        GetInt(gpu, GpuUniqueId, out int id);
                        all.Add("gpu:" + id);
                        if (GetInt(gpu, GpuType, out int type) && type != 1 /*GPUTYPE_INTEGRATED*/) discrete.Add("gpu:" + id);
                    }
                    finally { Release(gpu); }
                }
            }
            catch (Exception e) { Log.Error("ADLX / cartes", e); }
            finally { Release(list); }
        }
        return discrete.Count > 0 ? discrete : all;
    }

    // Réglage de la carte (IGPUTuning.h, IGPUManualPowerTuning.h) : services (ISystem 8), IsSupportedManualPowerTuning (11),
    // GetManualPowerTuning (17) ; IADLXManualPowerTuning : GetPowerLimitRange (3), GetPowerLimit (4), SetPowerLimit (5).
    private const int SysGetTuning = 8, TuneSupportsPower = 11, TuneGetPower = 17, PowerRange = 3, PowerGet = 4, PowerSet = 5;

    /// <summary>Visite la limite de puissance de chaque carte dédiée qui en permet le réglage (objet vérifié par son identifiant).</summary>
    private static void ForEachPower(Action<string, string, IntPtr> visit)
    {
        lock (Gate)
        {
            Init();
            if (_system == IntPtr.Zero) return;
            IntPtr tuning = IntPtr.Zero, list = IntPtr.Zero;
            try
            {
                if (GetObj(_system, SysGetTuning, out tuning) != 0 || tuning == IntPtr.Zero) return;
                if (GetObj(_system, SysGetGpus, out list) != 0 || list == IntPtr.Zero) return;
                uint count = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(list, ListSize))(list);
                for (uint i = 0; i < count && i < 16; i++)
                {
                    IntPtr gpu = IntPtr.Zero, raw = IntPtr.Zero, power = IntPtr.Zero;
                    try
                    {
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(list, ListAt))(list, i, &gpu) != 0 || gpu == IntPtr.Zero) continue;
                        if (!GetInt(gpu, GpuType, out int type) || type == 1 /*GPUTYPE_INTEGRATED*/) continue;
                        byte ok = 0;
                        if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, byte*, int>)Slot(tuning, TuneSupportsPower))(tuning, gpu, &ok) != 0 || ok == 0) continue;
                        if (GetObj(tuning, TuneGetPower, gpu, out raw) != 0 || raw == IntPtr.Zero) continue;
                        fixed (char* iid = "IADLXManualPowerTuning")
                        {
                            IntPtr p = IntPtr.Zero;
                            if (((delegate* unmanaged[Stdcall]<IntPtr, char*, IntPtr*, int>)Slot(raw, 2))(raw, iid, &p) != 0 || p == IntPtr.Zero) continue;
                            power = p;
                        }
                        // Un échec de lecture ne doit pas faire passer une autre carte pour GPU 0.
                        if (!GetInt(gpu, GpuUniqueId, out int id)) continue;
                        visit("gpu:" + id, GetString(gpu, GpuName), power);
                    }
                    finally { Release(power); Release(raw); Release(gpu); }
                }
            }
            catch (Exception e) { Log.Error("ADLX / puissance de la carte", e); }
            finally { Release(list); Release(tuning); }
        }
    }

    /// <summary>Limite de puissance de chaque carte dédiée AMD réglable (lecture seule).</summary>
    public static List<AmdPower> ReadPowerLimits()
    {
        var result = new List<AmdPower>();
        ForEachPower((key, name, power) =>
        {
            if (!GetRange(power, PowerRange, out int min, out int max) || max <= min) return;
            if (!GetInt(power, PowerGet, out int value)) return;
            result.Add(new AmdPower(key, name, value, min, max));
        });
        return result;
    }

    /// <summary>Écrit la limite de puissance d'une carte (dans la plage autorisée par AMD). Retourne true si le pilote l'a acceptée.</summary>
    public static bool WritePowerLimit(string key, int value)
    {
        bool done = false;
        ForEachPower((k, name, power) =>
        {
            if (k != key || !GetRange(power, PowerRange, out int min, out int max) || value < min || value > max) return;
            int r = SetInt(power, PowerSet, value);
            if (r == 0) done = true; else Log.Info($"ADLX : limite de puissance {value} % refusée sur {name} (code {r})");
        });
        return done;
    }

    /// <summary>Diagnostic : écrans et cartes vus par ADLX, avec les codes de retour bruts.</summary>
    public static List<string> Diagnose()
    {
        var lines = new List<string>();
        lock (Gate)
        {
            Init();
            lines.Add("ADLX : " + Status);
            if (_system == IntPtr.Zero) return lines;
            try
            {
                int r = GetObj(_system, SysGetDisplayServices, out IntPtr ds);
                lines.Add($"services écrans : code {r}");
                if (r == 0 && ds != IntPtr.Zero)
                {
                    r = GetObj(ds, DsGetDisplays, out IntPtr list);
                    uint n = r == 0 && list != IntPtr.Zero ? ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(list, ListSize))(list) : 0;
                    lines.Add($"liste des écrans : code {r}, {n} écran(s)");
                    for (uint i = 0; i < n; i++)
                    {
                        IntPtr item = IntPtr.Zero;
                        int ra = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(list, ListAt))(list, i, &item);
                        if (ra != 0 || item == IntPtr.Zero) { lines.Add($"  écran {i} : code {ra}"); continue; }
                        int rf = GetObj(ds, DsGetFreeSync, item, out IntPtr fs);
                        byte sup = 0, en = 0; int rs = -1, re = -1;
                        if (rf == 0 && fs != IntPtr.Zero)
                        {
                            rs = ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Slot(fs, 3))(fs, &sup);
                            re = ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Slot(fs, 4))(fs, &en);
                        }
                        lines.Add($"  écran {i} : « {GetString(item, DisplayName)} » ; FreeSync objet code {rf}, IsSupported code {rs} = {sup}, IsEnabled code {re} = {en}");
                        Release(fs); Release(item);
                    }
                    Release(list); Release(ds);
                }
                r = GetObj(_system, SysGetGpus, out IntPtr gpus);
                uint g = r == 0 && gpus != IntPtr.Zero ? ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(gpus, ListSize))(gpus) : 0;
                lines.Add($"liste des cartes : code {r}, {g} carte(s)");
                int r3 = GetObj(_system, SysGet3DServices, out IntPtr s3);
                lines.Add($"services 3D : code {r3}");
                for (uint i = 0; i < g; i++)
                {
                    IntPtr item = IntPtr.Zero;
                    int ra = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(gpus, ListAt))(gpus, i, &item);
                    if (ra != 0 || item == IntPtr.Zero) { lines.Add($"  carte {i} : code {ra}"); continue; }
                    string line = $"  carte {i} : « {GetString(item, GpuName)} »";
                    if (r3 == 0 && s3 != IntPtr.Zero)
                    {
                        int rf = GetObj(s3, S3GetAntiLag, item, out IntPtr al);
                        byte sup = 0; int rs = -1;
                        if (rf == 0 && al != IntPtr.Zero) rs = ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Slot(al, 3))(al, &sup);
                        line += $" ; Anti-Lag objet code {rf}, IsSupported code {rs} = {sup}";
                        Release(al);
                    }
                    lines.Add(line);
                    Release(item);
                }
                Release(s3); Release(gpus);
            }
            catch (Exception e) { lines.Add("exception : " + e.Message); }
        }
        return lines;
    }

    // Positions dans chaque interface de réglage : (IsSupported, lecture, écriture, plage)
    private static (int supported, int get, int set, int range) Slots(AmdSetting s) => s switch
    {
        AmdSetting.Chill => (3, 4, 8, -1),
        // IADLX3DChill : GetFPSRange (5), GetMinFPS (6), GetMaxFPS (7), SetMinFPS (9), SetMaxFPS (10)
        AmdSetting.ChillMin => (3, 6, 9, 5),
        AmdSetting.ChillMax => (3, 7, 10, 5),
        // IADLX3DBoost : GetResolutionRange (5), GetResolution (6), SetEnabled (7), SetResolution (8, jamais écrit : la finesse choisie dans Adrenalin est gardée)
        AmdSetting.RadeonBoost => (3, 4, 7, -1),
        AmdSetting.SuperResolution => (3, 4, -1, -1),   // jamais écrit
        AmdSetting.VSyncMode => (3, 5, 6, -1),
        AmdSetting.Hue => (3, 5, 6, 4),
        AmdSetting.Saturation => (7, 9, 10, 8),
        AmdSetting.ImageSharpening => (3, 4, 7, -1),
        AmdSetting.Sharpness => (3, 6, 8, 5),
        AmdSetting.AnisotropicOn => (3, 4, 6, -1),
        AmdSetting.AnisotropicLevel => (3, 5, 7, -1),
        AmdSetting.TessellationMode => (3, 4, 6, -1),
        AmdSetting.TessellationLevel => (3, 5, 7, -1),
        _ => (3, 4, 5, -1)   // FreeSync, VSR, Anti-Lag, Enhanced Sync : IsSupported, IsEnabled, SetEnabled
    };

    private static bool IsIntSetting(AmdSetting s) => s is AmdSetting.VSyncMode or AmdSetting.Hue or AmdSetting.Saturation
        or AmdSetting.Sharpness or AmdSetting.AnisotropicLevel or AmdSetting.TessellationMode or AmdSetting.TessellationLevel
        or AmdSetting.ChillMin or AmdSetting.ChillMax;

    /// <summary>Valeur actuelle du réglage sur chaque écran / carte qui le prend en charge.</summary>
    public static List<AmdValue> Read(AmdSetting setting)
    {
        var result = new List<AmdValue>();
        var (supported, get, _, range) = Slots(setting);
        ForEach(setting, (key, name, feature) =>
        {
            if (!GetBool(feature, supported, out bool ok) || !ok) return;
            int value, min = 0, max = 1;
            if (IsIntSetting(setting))
            {
                if (!GetInt(feature, get, out value)) return;
                if (range >= 0) { if (!GetRange(feature, range, out min, out max)) return; }
                else max = setting is AmdSetting.AnisotropicLevel ? 16 : setting is AmdSetting.TessellationLevel ? 64 : 3;
            }
            else
            {
                if (!GetBool(feature, get, out bool on)) return;
                value = on ? 1 : 0;
            }
            result.Add(new AmdValue(key, name, value, min, max));
        });
        return result;
    }

    /// <summary>Écrit le réglage sur une cible précise (<paramref name="key"/>) ou sur toutes (null). Retourne le nombre de cibles modifiées.</summary>
    public static int Write(AmdSetting setting, int value, string? key = null)
    {
        int done = 0;
        var (supported, _, set, _) = Slots(setting);
        if (set < 0) return 0;   // réglage en lecture seule
        ForEach(setting, (k, name, feature) =>
        {
            if (key != null && k != key) return;
            if (!GetBool(feature, supported, out bool ok) || !ok) return;
            int r = IsIntSetting(setting) ? SetInt(feature, set, value) : SetBool(feature, set, value != 0);
            if (r == 0 || r == 1 /*ADLX_ALREADY_ENABLED*/) done++;
            else Log.Info($"ADLX : {setting} = {value} refusé sur {name} (code {r})");
        });
        return done;
    }
}
