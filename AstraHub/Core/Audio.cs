using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>Sortie audio (casque, enceintes, écran…).</summary>
public record AudioDevice(string Id, string Name, bool IsDefault) { public override string ToString() => Name; }

/// <summary>Format de son spatial proposé par Windows pour une sortie.</summary>
public record SpatialFormat(string Id, string Name) { public override string ToString() => Name; }

/// <summary>
/// Accès au son de Windows : sorties audio, sortie par défaut, volume et muet (Core Audio, par COM),
/// et son spatial — Windows Sonic, Dolby Atmos, DTS — par l'API Windows.Media.Audio.
/// </summary>
public static partial class Audio
{
    // ───────────── Core Audio (COM) ─────────────
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumerator { }
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] private class PolicyConfigClient { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [StructLayout(LayoutKind.Sequential)] private struct PROPERTYKEY { public Guid fmtid; public int pid; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr pointer; }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float decibels, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float decibels);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float decibels, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float decibels);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    /// <summary>Interface de Windows qui change la sortie par défaut (celle qu'utilisent les Paramètres de Windows).</summary>
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(); [PreserveSig] int GetDeviceFormat(); [PreserveSig] int ResetDeviceFormat(); [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod(); [PreserveSig] int SetProcessingPeriod(); [PreserveSig] int GetShareMode(); [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue(); [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
    }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT value);

    private static readonly Guid Context = Guid.Empty;
    private static PROPERTYKEY FriendlyName = new() { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };

    private static string NameOf(IMMDevice device)
    {
        if (device.OpenPropertyStore(0 /*lecture*/, out var store) != 0) return "Sortie audio";
        try
        {
            if (store.GetValue(ref FriendlyName, out var value) != 0) return "Sortie audio";
            try { return value.vt == 31 /*VT_LPWSTR*/ ? Marshal.PtrToStringUni(value.pointer) ?? "Sortie audio" : "Sortie audio"; }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    /// <summary>Sorties audio actives, la sortie par défaut en premier.</summary>
    public static List<AudioDevice> Outputs()
    {
        var list = new List<AudioDevice>();
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            string defaultId = "";
            if (enumerator.GetDefaultAudioEndpoint(0 /*sortie*/, 1 /*multimédia*/, out var def) == 0) { def.GetId(out defaultId); Marshal.ReleaseComObject(def); }
            if (enumerator.EnumAudioEndpoints(0, 1 /*actives*/, out var devices) != 0) return list;
            devices.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (devices.Item(i, out var device) != 0) continue;
                device.GetId(out string id);
                list.Add(new AudioDevice(id, NameOf(device), id == defaultId));
                Marshal.ReleaseComObject(device);
            }
            Marshal.ReleaseComObject(devices);
            Marshal.ReleaseComObject(enumerator);
        }
        catch (Exception e) { Log.Error("Sorties audio", e); }
        return list.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name).ToList();
    }

    /// <summary>Identifiant de la sortie par défaut (multimédia), ou null s'il n'y en a aucune.</summary>
    public static string? DefaultOutput()
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return null;
                try { return device.GetId(out string id) == 0 ? id : null; }
                finally { Marshal.ReleaseComObject(device); }
            }
            finally { Marshal.ReleaseComObject(enumerator); }
        }
        catch (Exception e) { Log.Error("Sortie par défaut", e); return null; }
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float peak); }

    /// <summary>Niveau réel de ce qui sort (0 à 1), lu dans Windows en continu. À créer, lire et fermer hors du fil d'interface.</summary>
    public sealed class Meter : IDisposable
    {
        private readonly object? _meter;
        public string? DeviceId { get; }

        public Meter()
        {
            DeviceId = DefaultOutput();
            if (DeviceId == null) return;
            try
            {
                var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                if (enumerator.GetDevice(DeviceId, out var device) == 0)
                {
                    Guid iid = typeof(IAudioMeterInformation).GUID;
                    if (device.Activate(ref iid, 23, IntPtr.Zero, out object instance) == 0) _meter = instance;
                    Marshal.ReleaseComObject(device);
                }
                Marshal.ReleaseComObject(enumerator);
            }
            catch (Exception e) { Log.Error("Niveau sonore", e); }
        }

        /// <summary>Négatif : la sortie ne répond plus.</summary>
        public float Peak() => _meter is IAudioMeterInformation m && m.GetPeakValue(out float peak) == 0 ? peak : -1;
        public void Dispose() { if (_meter != null) Marshal.ReleaseComObject(_meter); }
    }

    /// <summary>Définit la sortie par défaut pour tous les usages (son, multimédia, communications).</summary>
    public static bool SetDefault(string deviceId)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            bool ok = true;
            for (int role = 0; role < 3; role++) ok &= policy.SetDefaultEndpoint(deviceId, role) == 0;
            Marshal.ReleaseComObject(policy);
            return ok;
        }
        catch (Exception e) { Log.Error("Sortie par défaut", e); return false; }
    }

    private static T? WithVolume<T>(string? deviceId, Func<IAudioEndpointVolume, T> action)
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice device;
            int hr = deviceId == null ? enumerator.GetDefaultAudioEndpoint(0, 1, out device) : enumerator.GetDevice(deviceId, out device);
            if (hr != 0) return default;
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            if (device.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out object instance) != 0) return default;
            try { return action((IAudioEndpointVolume)instance); }
            finally { Marshal.ReleaseComObject(instance); Marshal.ReleaseComObject(device); Marshal.ReleaseComObject(enumerator); }
        }
        catch (Exception e) { Log.Error("Volume", e); return default; }
    }

    /// <summary>Volume (0 à 100) et muet de la sortie indiquée, ou de la sortie par défaut.</summary>
    public static (int Volume, bool Muted)? GetVolume(string? deviceId = null) =>
        WithVolume<(int, bool)?>(deviceId, v => v.GetMasterVolumeLevelScalar(out float level) == 0 && v.GetMute(out bool muted) == 0 ? ((int)Math.Round(level * 100), muted) : null);

    public static bool SetVolume(int percent, string? deviceId = null)
    {
        Guid ctx = Context;
        return WithVolume(deviceId, v => v.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, ref ctx) == 0);
    }

    public static bool SetMute(bool muted, string? deviceId = null)
    {
        Guid ctx = Context;
        return WithVolume(deviceId, v => v.SetMute(muted, ref ctx) >= 0);
    }

    // ───────────── Son spatial (Windows.Media.Audio) ─────────────
    private static readonly (string Name, Func<string> Id)[] KnownFormats =
    {
        ("Dolby Atmos pour casque", () => Windows.Media.Audio.SpatialAudioFormatSubtype.DolbyAtmosForHeadphones),
        ("Dolby Atmos pour home cinéma", () => Windows.Media.Audio.SpatialAudioFormatSubtype.DolbyAtmosForHomeTheater),
        ("Dolby Atmos pour haut-parleurs", () => Windows.Media.Audio.SpatialAudioFormatSubtype.DolbyAtmosForSpeakers),
        ("DTS Headphone:X", () => Windows.Media.Audio.SpatialAudioFormatSubtype.DTSHeadphoneX),
        ("DTS:X Ultra", () => Windows.Media.Audio.SpatialAudioFormatSubtype.DTSXUltra),
        ("Windows Sonic pour casque", () => Windows.Media.Audio.SpatialAudioFormatSubtype.WindowsSonic),
    };

    private static Windows.Media.Audio.SpatialAudioDeviceConfiguration? SpatialConfig()
    {
        if (!Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.Media.Audio.SpatialAudioDeviceConfiguration")) return null;   // avant Windows 10 2004
        string id = Windows.Media.Devices.MediaDevice.GetDefaultAudioRenderId(Windows.Media.Devices.AudioDeviceRole.Default);
        return string.IsNullOrEmpty(id) ? null : Windows.Media.Audio.SpatialAudioDeviceConfiguration.GetForDeviceId(id);
    }

    /// <summary>
    /// Son spatial de la sortie par défaut : formats que cette sortie accepte (licence comprise) et format actif
    /// (« "" » = désactivé). Supported = false si la sortie ne gère pas le son spatial.
    /// </summary>
    public static (bool Supported, List<SpatialFormat> Formats, string Active) GetSpatial()
    {
        var formats = new List<SpatialFormat>();
        try
        {
            var config = SpatialConfig();
            if (config == null || !config.IsSpatialAudioSupported) return (false, formats, "");
            foreach (var (name, getId) in KnownFormats)
            {
                string id = getId();
                if (config.IsSpatialAudioFormatSupported(id)) formats.Add(new SpatialFormat(id, name));
            }
            return (true, formats, config.ActiveSpatialAudioFormat ?? "");
        }
        catch (Exception e) { Log.Error("Son spatial", e); return (false, formats, ""); }
    }

    /// <summary>Active un format de son spatial sur la sortie par défaut (« "" » pour le désactiver). Retourne "" si réussi, sinon la raison.</summary>
    public static string SetSpatial(string formatId)
    {
        try
        {
            var config = SpatialConfig();
            if (config == null || !config.IsSpatialAudioSupported) return "Cette sortie ne gère pas le son spatial.";
            var result = config.SetDefaultSpatialAudioFormatAsync(formatId).AsTask().GetAwaiter().GetResult();
            return result.Status switch
            {
                Windows.Media.Audio.SetDefaultSpatialAudioFormatStatus.Succeeded => "",
                Windows.Media.Audio.SetDefaultSpatialAudioFormatStatus.AccessDenied => "Windows a refusé le changement.",
                Windows.Media.Audio.SetDefaultSpatialAudioFormatStatus.LicenseExpired => "La licence de ce format a expiré.",
                Windows.Media.Audio.SetDefaultSpatialAudioFormatStatus.LicenseNotValidForAudioEndpoint => "La licence de ce format ne couvre pas cette sortie.",
                Windows.Media.Audio.SetDefaultSpatialAudioFormatStatus.NotSupportedOnAudioEndpoint => "Format non pris en charge par cette sortie.",
                _ => "Erreur inconnue de Windows."
            };
        }
        catch (Exception e) { Log.Error("Changement de son spatial", e); return e.Message; }
    }
}
