using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Sons que l'utilisateur met lui-même à la place de ceux d'AstraHub, console par console : un fichier nommé d'après le geste
/// (« deplacement.wav », « musique.mp3 »…) dans le dossier de la console. Décodés par Media Foundation, livré avec Windows :
/// WAV, MP3, M4A, WMA, FLAC. AstraHub n'en fournit et n'en télécharge aucun.
/// </summary>
internal static unsafe class OwnSounds
{
    public const int Rate = 44100;
    /// <summary>Durée lue au plus : un son de menu, une musique (elle est gardée en mémoire tant qu'elle joue).</summary>
    private const int SoundSeconds = 8, MusicSeconds = 240;

    /// <summary>Dossier changé par les bancs de test.</summary>
    internal static string? FolderOverride;
    public static string Folder => FolderOverride ?? Path.Combine(AppPaths.Root, "Sons des consoles");

    private static readonly Dictionary<string, string> Consoles = new() { ["ps2"] = "PS2", ["ps3"] = "PS3", ["switch"] = "Switch", ["vita"] = "PS Vita" };
    private static readonly Dictionary<UiSounds.Kind, string> Names = new()
    {
        [UiSounds.Kind.Move] = "deplacement", [UiSounds.Kind.Select] = "valider", [UiSounds.Kind.Back] = "retour",
        [UiSounds.Kind.Shelf] = "arrivee", [UiSounds.Kind.Launch] = "lancement", [UiSounds.Kind.Limit] = "limite",
    };
    private const string Music = "musique";
    private static readonly string[] Types = { ".wav", ".mp3", ".m4a", ".wma", ".flac" };

    /// <summary>Crée les dossiers et leur mode d'emploi (rien n'est écrasé), et rend leur emplacement.</summary>
    public static string Prepare()
    {
        foreach (string name in Consoles.Values) Directory.CreateDirectory(Path.Combine(Folder, name));
        string help = Path.Combine(Folder, "LISEZ-MOI.txt");
        if (!File.Exists(help))
            File.WriteAllText(help, "Vos propres sons dans les menus de console du mode canapé\r\n\r\n"
                + "Mettez vos fichiers dans le dossier de la console, avec un de ces noms :\r\n\r\n"
                + "  deplacement   changer de jeu\r\n  valider       ouvrir un menu\r\n  retour        fermer un menu\r\n  arrivee       entrer dans le menu de la console\r\n"
                + "  lancement     lancer un jeu\r\n  limite        bout de la rangée (Switch)\r\n  musique       musique de fond, en boucle (4 minutes au plus)\r\n\r\n"
                + "Formats : WAV, MP3, M4A, WMA, FLAC. Exemple : Switch\\deplacement.wav\r\n"
                + "Un son absent garde celui de la console quand AstraHub peut le lire (BIOS de PCSX2, firmware de RPCS3), sinon celui d'AstraHub. Les changements sont pris en compte à la prochaine ouverture du mode canapé.\r\n", new System.Text.UTF8Encoding(true));
        return Folder;
    }

    private static string? Find(string console, string name)
    {
        if (!Consoles.TryGetValue(console, out var folder)) return null;
        try { return Types.Select(type => Path.Combine(Folder, folder, name + type)).FirstOrDefault(File.Exists); }
        catch { return null; }
    }

    /// <summary>Change dès qu'un fichier de cette console est ajouté, remplacé ou retiré.</summary>
    public static string Stamp(string console) => string.Join("|", Names.Values.Select(n => Find(console, n) is { } f ? f + File.GetLastWriteTimeUtc(f).Ticks : ""));

    /// <summary>L'utilisateur a mis son propre fichier pour ce geste.</summary>
    public static bool Has(string console, UiSounds.Kind kind) => Names.TryGetValue(kind, out var name) && Find(console, name) != null;

    /// <summary>Son de l'utilisateur pour ce geste, ou null.</summary>
    public static Clip? Load(string console, UiSounds.Kind kind)
    {
        if (!Names.TryGetValue(kind, out var name) || Find(console, name) is not { } file) return null;
        try
        {
            using var sound = Decode(file, SoundSeconds);
            if (sound.Frames == 0) return null;
            var clip = new Clip(sound.Frames, 2, Rate, false);
            new Span<short>(sound.Data, 2 * sound.Frames).CopyTo(clip.Samples);
            return clip;
        }
        catch (Exception ex) { Log.Error("Son personnel illisible : " + file, ex); return null; }
    }

    /// <summary>Musique de l'utilisateur, ramenée au niveau d'un fond sonore, ou null.</summary>
    public static Sound? LoadMusic(string console)
    {
        if (Find(console, Music) is not { } file) return null;
        try
        {
            var sound = Decode(file, MusicSeconds);
            if (sound.Frames < Rate) { sound.Dispose(); return null; }
            int peak = 1;
            for (long i = 0; i < 2L * sound.Frames; i++) peak = Math.Max(peak, Math.Abs((int)sound.Data[i]));
            double level = Math.Min(1, 0.30 * 32767 / peak);
            for (long i = 0; i < 2L * sound.Frames; i++) sound.Data[i] = (short)(sound.Data[i] * level);
            return sound;
        }
        catch (Exception ex) { Log.Error("Musique personnelle illisible : " + file, ex); return null; }
    }

    /// <summary>Échantillons stéréo entrelacés, hors du ramasse-miettes : une musique y ferait des tableaux de 40 Mo et des à-coups.</summary>
    internal sealed class Sound(int frames) : IDisposable
    {
        public short* Data = (short*)NativeMemory.Alloc((nuint)Math.Max(1, frames), 4);
        public int Frames { get; } = frames;
        public void Dispose() { NativeMemory.Free(Data); Data = null; }
    }

    // ───────────── Media Foundation ─────────────

    /// <summary>Fichier audio décodé en stéréo 16 bits à 44,1 kHz.</summary>
    private static Sound Decode(string file, int seconds)
    {
        const uint Audio = 0xFFFFFFFD;   // premier flux audio
        Guid major = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), sub = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), audio = new("73647561-0000-0010-8000-00aa00389b71"), pcm = new("00000001-0000-0010-8000-00aa00389b71"),
             bits = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"), channelsKey = new("37e48bf5-645e-4c5b-89de-ada9e29b696a"), rateKey = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        Check(MFStartup(0x00020070, 1));
        IntPtr reader = IntPtr.Zero, wanted = IntPtr.Zero, real = IntPtr.Zero;
        short* raw = null;
        try
        {
            Check(MFCreateSourceReaderFromURL(file, IntPtr.Zero, out reader));
            Check(MFCreateMediaType(out wanted));
            Check(((delegate* unmanaged<IntPtr, Guid*, Guid*, int>)Method(wanted, 24))(wanted, &major, &audio));
            Check(((delegate* unmanaged<IntPtr, Guid*, Guid*, int>)Method(wanted, 24))(wanted, &sub, &pcm));
            Check(((delegate* unmanaged<IntPtr, Guid*, uint, int>)Method(wanted, 21))(wanted, &bits, 16));
            Check(((delegate* unmanaged<IntPtr, uint, uint*, IntPtr, int>)Method(reader, 7))(reader, Audio, null, wanted));
            Check(((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Method(reader, 6))(reader, Audio, &real));
            uint channels, rate;
            Check(((delegate* unmanaged<IntPtr, Guid*, uint*, int>)Method(real, 7))(real, &channelsKey, &channels));
            Check(((delegate* unmanaged<IntPtr, Guid*, uint*, int>)Method(real, 7))(real, &rateKey, &rate));
            if (channels == 0 || rate == 0) throw new InvalidDataException("format inattendu");
            long count = 0, room = 0, most = (long)seconds * rate * channels;
            while (count < most)
            {
                uint stream, flags; long time; IntPtr sample = IntPtr.Zero, buffer = IntPtr.Zero;
                Check(((delegate* unmanaged<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)Method(reader, 9))(reader, Audio, 0, &stream, &flags, &time, &sample));
                if (sample != IntPtr.Zero)
                    try
                    {
                        Check(((delegate* unmanaged<IntPtr, IntPtr*, int>)Method(sample, 41))(sample, &buffer));
                        byte* data; uint size;
                        Check(((delegate* unmanaged<IntPtr, byte**, uint*, uint*, int>)Method(buffer, 3))(buffer, &data, null, &size));
                        long more = size / 2;
                        if (count + more > room) raw = (short*)NativeMemory.Realloc(raw, (nuint)(2 * (room = Math.Max(2 * room, count + more + rate * channels))));
                        Buffer.MemoryCopy(data, raw + count, 2 * (room - count), 2 * more);
                        count += more;
                        ((delegate* unmanaged<IntPtr, int>)Method(buffer, 4))(buffer);
                    }
                    finally { Release(ref buffer); Release(ref sample); }
                if ((flags & 0x2) != 0) break;   // fin du fichier
            }
            return Stereo(raw, (int)(Math.Min(count, most) / channels), (int)channels, (int)rate);
        }
        finally { NativeMemory.Free(raw); Release(ref real); Release(ref wanted); Release(ref reader); MFShutdown(); }
    }

    /// <summary>Deux voies, 44,1 kHz (interpolation entre deux échantillons voisins).</summary>
    private static Sound Stereo(short* raw, int frames, int channels, int rate)
    {
        var sound = new Sound((int)((long)frames * Rate / rate));
        int right = channels > 1 ? 1 : 0;
        for (int i = 0; i < sound.Frames; i++)
        {
            double at = (double)i * rate / Rate;
            long a = (long)at, b = Math.Min(a + 1, frames - 1);
            double part = at - a;
            sound.Data[2L * i] = (short)(raw[a * channels] * (1 - part) + raw[b * channels] * part);
            sound.Data[2L * i + 1] = (short)(raw[a * channels + right] * (1 - part) + raw[b * channels + right] * part);
        }
        return sound;
    }

    private static void* Method(IntPtr com, int index) => (*(void***)com)[index];
    private static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    private static void Release(ref IntPtr com)
    {
        if (com != IntPtr.Zero) ((delegate* unmanaged<IntPtr, uint>)Method(com, 2))(com);
        com = IntPtr.Zero;
    }

    [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] private static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IntPtr reader);
}
