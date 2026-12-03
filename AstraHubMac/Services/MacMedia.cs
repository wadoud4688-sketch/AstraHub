using System.Runtime.InteropServices;
using System.Text;

namespace AstraHubMac.Services;

/// <summary>Réglages d'image (mêmes échelles que la version Windows) ; neutres = image d'origine.</summary>
public class PictureValues
{
    public int Brightness { get; set; }        // -50..50 : éclaircit ou assombrit tout
    public int Contrast { get; set; } = 100;   // 50..150
    public int Gamma { get; set; } = 100;      // 60..160 : au-dessus de 100, tons moyens plus sombres
    public int Shadows { get; set; }           // 0..100 : éclaircit les zones sombres sans toucher au noir
    public int Temperature { get; set; } = 6500; // 4000..10000 K
    public PictureValues Clone() => (PictureValues)MemberwiseClone();
}

/// <summary>
/// Dolby Vision pour Mac : mêmes profils que sur Windows, appliqués par la table de couleurs de chaque écran (CoreGraphics,
/// API officielle). macOS retire la table quand AstraHub se ferme : AstraHub reste dans la barre des menus pour la garder.
/// Saturation et HDR : pas d'accès sur Mac (le pilote n'est pas ouvert aux applications).
/// </summary>
public static class MacPicture
{
    public record Profile(string Id, string Name, string Description, PictureValues Values);

    public static readonly Profile[] Profiles =
    {
        new("defaut", "Défaut", "Image d'origine de l'écran, sans aucune correction.", new()),
        new("film", "Film", "Tons moyens plus denses, contraste un peu relevé, blanc neutre 6500 K.", new() { Gamma = 108, Contrast = 104 }),
        new("shopping", "Shopping", "Image claire et précise : plus lumineuse, tons moyens éclaircis, contraste relevé.", new() { Brightness = 6, Contrast = 108, Gamma = 92, Shadows = 8 }),
        new("lecture", "Lecture", "Blanc chaud, moins de lumière bleue, contraste adouci.", new() { Temperature = 5200, Contrast = 94, Brightness = -3 }),
        new("fps", "FPS", "Pour les FPS rapides : blanc neutre, zones sombres éclaircies pour repérer les ennemis, silhouettes détachées.", new() { Shadows = 22, Contrast = 106, Gamma = 94 }),
        new("perso", "Personnalisé", "Vos propres réglages.", new()),
    };

    private const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [DllImport(CG)] private static extern int CGGetActiveDisplayList(uint max, uint[] displays, out uint count);
    [DllImport(CG)] private static extern int CGSetDisplayTransferByTable(uint display, uint size, float[] red, float[] green, float[] blue);
    [DllImport(CG)] private static extern void CGDisplayRestoreColorSyncSettings();

    /// <summary>Blanc d'une température de couleur (approximation de Tanner Helland), relatif au 6500 K neutre.</summary>
    public static (double R, double G, double B) White(int kelvin)
    {
        static (double, double, double) Rgb(double k)
        {
            k /= 100;
            double r = k <= 66 ? 255 : 329.698727446 * Math.Pow(k - 60, -0.1332047592);
            double g = k <= 66 ? 99.4708025861 * Math.Log(k) - 161.1195681661 : 288.1221695283 * Math.Pow(k - 60, -0.0755148492);
            double b = k >= 66 ? 255 : k <= 19 ? 0 : 138.5177312231 * Math.Log(k - 10) - 305.0447927307;
            return (Math.Clamp(r, 0, 255) / 255, Math.Clamp(g, 0, 255) / 255, Math.Clamp(b, 0, 255) / 255);
        }
        var (r0, g0, b0) = Rgb(6500);
        var (r, g, b) = Rgb(kelvin);
        double m = Math.Max(r / r0, Math.Max(g / g0, b / b0));
        return (r / r0 / m, g / g0 / m, b / b0 / m);
    }

    /// <summary>Courbe de 256 points : gamma, contraste autour du gris moyen, ombres relevées, luminosité, puis blanc.</summary>
    public static float[][] Table(PictureValues v)
    {
        var (wr, wg, wb) = White(v.Temperature);
        var tables = new[] { new float[256], new float[256], new float[256] };
        for (int i = 0; i < 256; i++)
        {
            double x = i / 255.0;
            double y = Math.Pow(x, v.Gamma / 100.0);
            y = 0.5 + (y - 0.5) * v.Contrast / 100.0;
            y += v.Shadows / 100.0 * 0.35 * (1 - x) * (1 - x) * x * 4;   // relève le bas sans toucher au noir pur
            y += v.Brightness / 100.0 * 0.5;
            y = Math.Clamp(y, 0, 1);
            tables[0][i] = (float)(y * wr); tables[1][i] = (float)(y * wg); tables[2][i] = (float)(y * wb);
        }
        return tables;
    }

    public static bool Apply(PictureValues v)
    {
        if (!Platform.Mac) return false;
        var displays = new uint[16];
        if (CGGetActiveDisplayList(16, displays, out uint count) != 0) return false;
        var t = Table(v);
        bool ok = true;
        for (int i = 0; i < count; i++) ok &= CGSetDisplayTransferByTable(displays[i], 256, t[0], t[1], t[2]) == 0;
        return ok;
    }

    public static void Restore() { if (Platform.Mac) CGDisplayRestoreColorSyncSettings(); }
}

/// <summary>
/// Dolby Atmos pour Mac : sortie audio, qualité (fréquence d'échantillonnage), volume, balance et sourdine, par Core Audio.
/// L'égaliseur système et le son spatial ne sont pas ouverts aux applications sur macOS (il faudrait installer un pilote
/// audio) ; le son spatial des AirPods se règle dans le Centre de contrôle.
/// </summary>
public static class MacAudio
{
    public record Device(uint Id, string Name, string Transport, double Rate, double[] Rates);

    [StructLayout(LayoutKind.Sequential)] private struct Address { public uint Selector, Scope, Element; }
    private const string CA = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio", AT = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [DllImport(CA)] private static extern int AudioObjectGetPropertyDataSize(uint obj, ref Address a, uint qualifierSize, IntPtr qualifier, out uint size);
    [DllImport(CA)] private static extern int AudioObjectGetPropertyData(uint obj, ref Address a, uint qualifierSize, IntPtr qualifier, ref uint size, IntPtr data);
    [DllImport(CA)] private static extern int AudioObjectSetPropertyData(uint obj, ref Address a, uint qualifierSize, IntPtr qualifier, uint size, IntPtr data);
    [DllImport(AT)] private static extern int AudioHardwareServiceGetPropertyData(uint obj, ref Address a, uint qualifierSize, IntPtr qualifier, ref uint size, IntPtr data);
    [DllImport(AT)] private static extern int AudioHardwareServiceSetPropertyData(uint obj, ref Address a, uint qualifierSize, IntPtr qualifier, uint size, IntPtr data);
    [DllImport(CF)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool CFStringGetCString(IntPtr s, byte[] buffer, int size, uint encoding);
    [DllImport(CF)] private static extern void CFRelease(IntPtr p);

    private static uint Code(string s) => (uint)(s[0] << 24 | s[1] << 16 | s[2] << 8 | s[3]);
    private static Address A(string selector, string scope = "glob") => new() { Selector = Code(selector), Scope = Code(scope), Element = 0 };
    private const uint System = 1;

    private static byte[]? Get(uint obj, Address a, bool service = false)
    {
        if (AudioObjectGetPropertyDataSize(obj, ref a, 0, IntPtr.Zero, out uint size) != 0 && !service) return null;
        if (size == 0) size = 8;
        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            int r = service ? AudioHardwareServiceGetPropertyData(obj, ref a, 0, IntPtr.Zero, ref size, buffer) : AudioObjectGetPropertyData(obj, ref a, 0, IntPtr.Zero, ref size, buffer);
            if (r != 0) return null;
            var bytes = new byte[size];
            Marshal.Copy(buffer, bytes, 0, (int)size);
            return bytes;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static bool Set(uint obj, Address a, byte[] value, bool service = false)
    {
        IntPtr buffer = Marshal.AllocHGlobal(value.Length);
        try
        {
            Marshal.Copy(value, 0, buffer, value.Length);
            return (service ? AudioHardwareServiceSetPropertyData(obj, ref a, 0, IntPtr.Zero, (uint)value.Length, buffer) : AudioObjectSetPropertyData(obj, ref a, 0, IntPtr.Zero, (uint)value.Length, buffer)) == 0;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static string Name(uint device)
    {
        var bytes = Get(device, A("lnam"));
        if (bytes == null) return "Sortie audio";
        IntPtr s = (IntPtr)BitConverter.ToInt64(bytes);
        var text = new byte[256];
        string name = CFStringGetCString(s, text, text.Length, 0x08000100) ? Encoding.UTF8.GetString(text).TrimEnd('\0') : "Sortie audio";
        CFRelease(s);
        return name;
    }

    private static string Transport(uint device) => Get(device, A("tran")) is { } b ? (BitConverter.ToUInt32(b) switch
    {
        var t when t == Code("bltn") => "intégrée", var t when t == Code("usb ") => "USB", var t when t == Code("blue") || t == Code("blea") => "Bluetooth",
        var t when t == Code("hdmi") => "HDMI", var t when t == Code("dprt") => "DisplayPort", var t when t == Code("airp") => "AirPlay", var t when t == Code("thun") => "Thunderbolt",
        var t when t == Code("virt") => "virtuelle", _ => "",
    }) : "";

    public static List<Device> Outputs()
    {
        var list = new List<Device>();
        if (!Platform.Mac || Get(System, A("dev#")) is not { } ids) return list;
        for (int i = 0; i + 4 <= ids.Length; i += 4)
        {
            uint id = BitConverter.ToUInt32(ids, i);
            var streams = A("stm#", "outp");
            if (AudioObjectGetPropertyDataSize(id, ref streams, 0, IntPtr.Zero, out uint size) != 0 || size == 0) continue;
            double rate = Get(id, A("nsrt")) is { } r ? BitConverter.ToDouble(r) : 0;
            var rates = new List<double>();
            if (Get(id, A("nsr#")) is { } ranges)
                for (int j = 0; j + 16 <= ranges.Length; j += 16)
                {
                    double min = BitConverter.ToDouble(ranges, j), max = BitConverter.ToDouble(ranges, j + 8);
                    foreach (double common in new[] { 44100.0, 48000, 88200, 96000, 176400, 192000 }) if (common >= min && common <= max) rates.Add(common);
                }
            list.Add(new Device(id, Name(id), Transport(id), rate, rates.Distinct().OrderBy(x => x).ToArray()));
        }
        return list;
    }

    public static uint DefaultOutput() => Get(System, A("dOut")) is { } b ? BitConverter.ToUInt32(b) : 0;
    public static bool SetDefaultOutput(uint id) => Set(System, A("dOut"), BitConverter.GetBytes(id));
    public static bool SetRate(uint id, double rate) => Set(id, A("nsrt"), BitConverter.GetBytes(rate));

    public static float? Volume(uint id) => Get(id, A("vmvc", "outp"), true) is { } b ? BitConverter.ToSingle(b) : null;
    public static bool SetVolume(uint id, float v) => Set(id, A("vmvc", "outp"), BitConverter.GetBytes(Math.Clamp(v, 0f, 1f)), true);
    public static float? Balance(uint id) => Get(id, A("vmbl", "outp"), true) is { } b ? BitConverter.ToSingle(b) : null;
    public static bool SetBalance(uint id, float v) => Set(id, A("vmbl", "outp"), BitConverter.GetBytes(Math.Clamp(v, 0f, 1f)), true);
    public static bool? Muted(uint id) => Get(id, A("mute", "outp")) is { } b ? BitConverter.ToUInt32(b) != 0 : null;
    public static bool SetMuted(uint id, bool on) => Set(id, A("mute", "outp"), BitConverter.GetBytes(on ? 1u : 0u));
}
