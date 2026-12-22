using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Sons d'origine des menus PlayStation 2 et 3, joués à partir du BIOS et du firmware de l'utilisateur (<see cref="ConsoleFiles"/>).
/// Sans eux, AstraHub garde ses propres sons (<see cref="ConsoleVoices"/>). La Switch chiffre son firmware et la PS Vita n'en
/// laisse pas ici : elles gardent toujours ceux d'AstraHub, ou ceux de l'utilisateur.
/// </summary>
internal static class ConsoleSounds
{
    /// <summary>Un seul rapport par console : ses sons gardent entre eux les niveaux d'origine. (Le moteur PlayStation 2 rend la musique 1 / 0,32 fois trop fort.)</summary>
    internal const float Ps2Level = 0.32f * Ps3Level, Ps3Level = 1.6f;
    /// <summary>La console s'allume plus fort que son menu ne joue (relevé sur elle).</summary>
    private const float Ps2BootLevel = 1.44f;
    /// <summary>Le son de la plongée part 4 s après le premier (relevé sur elle).</summary>
    private const int Ps2DiveFrame = 4 * Ps2Synth.Rate;
    /// <summary>Sur la console, la musique du menu entre 6,5 s après le début de l'allumage.</summary>
    internal const int Ps2MusicAfterBoot = 6500;

    private static readonly object Gate = new();
    private static (Ps2Bios Bios, Ps2Synth.Bank? Bank)? _ps2;
    private static (string Folder, Dictionary<string, short[]> Sounds)? _ps3;

    /// <summary>Banque de sons du BIOS PlayStation 2, ou null s'il n'y en a pas (ou s'il est d'un modèle différent).</summary>
    internal static Ps2Synth.Bank? Ps2()
    {
        lock (Gate)
        {
            if (ConsoleFiles.Ps2() is not { } bios) return null;
            if (_ps2?.Bios != bios)
            {
                Ps2Synth.Bank? bank = null;
                try { bank = new Ps2Synth.Bank(bios); if (!bank.Works) bank = null; }
                catch (Exception ex) { Log.Error("Sons du BIOS PlayStation 2", ex); }
                _ps2 = (bios, bank);
            }
            return _ps2?.Bank;
        }
    }

    private static Dictionary<string, short[]>? Ps3(out string folder)
    {
        lock (Gate)
        {
            folder = ConsoleFiles.Ps3() ?? "";
            if (folder.Length == 0) return null;
            if (_ps3?.Folder != folder) _ps3 = (folder, Ps3Firmware.Sounds(folder));
            return _ps3?.Sounds;
        }
    }

    /// <summary>Rend la mémoire : à la fermeture du mode canapé.</summary>
    public static void Forget()
    {
        lock (Gate) (_ps2, _ps3) = (null, null);
        Ps2Opening.Forget();
        Ps3Opening.Forget();
        ConsoleFiles.Forget();
    }

    /// <summary>Change quand un BIOS ou un firmware apparaît, change ou disparaît.</summary>
    public static string Stamp(string console) => console switch
    {
        "ps2" => Ps2() == null ? "" : "bios",
        "ps3" => ConsoleFiles.Ps3() ?? "",
        _ => "",
    };

    /// <summary>Le son d'origine pour ce geste, ou null.</summary>
    public static Clip? Make(string console, UiSounds.Kind kind)
    {
        try { return console switch { "ps2" => MakePs2(kind), "ps3" => MakePs3(kind), _ => null }; }
        catch (Exception ex) { Log.Error($"Son d'origine ({console}, {kind})", ex); return null; }
    }

    private static Clip? MakePs2(UiSounds.Kind kind)
    {
        // Repérés sur la console : curseur du menu principal, ✕, ○, entrée dans un menu, logo au lancement d'un disque, allumage.
        (int effect, string score, double seconds) = kind switch
        {
            UiSounds.Kind.Move => (6, "", 1.3),
            UiSounds.Kind.Select => (4, "", 2.4),
            UiSounds.Kind.Back => (10, "", 2.0),
            UiSounds.Kind.Shelf => (-1, "SNDTNNLS", 6.5),
            UiSounds.Kind.Launch => (-1, "SNDLOGOS", 5.0),
            UiSounds.Kind.Boot => (-1, "SNDBOOTS", 14.0),
            _ => (-1, "", 0),
        };
        if (seconds == 0 || Ps2() is not { } bank) return null;
        var synth = new Ps2Synth(bank);
        if (effect >= 0) synth.Effect(effect); else synth.Play(bank.Score(score));
        float level = Ps2Level * (kind == UiSounds.Kind.Boot ? Ps2BootLevel : 1);
        // Pendant l'allumage, le son de la plongée se mêle à la musique, qui continue.
        var dive = kind == UiSounds.Kind.Boot ? new Ps2Synth(bank) : null;
        dive?.Play(bank.Score("SNDTNNLS"));
        var clip = new Clip((int)(seconds * Ps2Synth.Rate), 2, Ps2Synth.Rate, true);
        var block = new float[4800];
        var more = new float[dive == null ? 0 : block.Length];
        for (int at = 0; at < clip.Samples.Length; at += block.Length)
        {
            synth.Render(block);
            if (dive != null && at >= Ps2DiveFrame * 2)
            {
                dive.Render(more);
                for (int i = 0; i < block.Length; i++) block[i] += more[i];
            }
            var to = clip.Samples[at..Math.Min(at + block.Length, clip.Samples.Length)];
            for (int i = 0; i < to.Length; i++)
            {
                float end = Math.Min(1, (clip.Samples.Length - at - i) / 24000f);   // l'écho finit en douceur
                to[i] = Pcm(block[i] * level * end);
            }
        }
        return clip;
    }

    private static Clip? MakePs3(UiSounds.Kind kind)
    {
        string name = kind switch
        {
            UiSounds.Kind.Move => "snd_cursor",
            UiSounds.Kind.Select or UiSounds.Kind.Launch => "snd_decide",
            UiSounds.Kind.Back => "snd_cancel",
            UiSounds.Kind.Shelf => "snd_category_decide",
            UiSounds.Kind.Boot => "",
            _ => "-",
        };
        if (name == "-" || Ps3(out string folder) is not { } sounds) return null;
        var sound = name.Length == 0 ? Ps3Firmware.Boot(folder) : sounds.GetValueOrDefault(name);
        return Ps3Clip(sound);
    }

    /// <summary>Son d'un trophée débloqué, lu seul dans le firmware : il doit partir avec la notification, sans attendre les autres.</summary>
    public static Clip? Trophy()
    {
        try { return ConsoleFiles.Ps3() is { } folder ? Ps3Clip(Ps3Firmware.Sounds(folder, "snd_trophy").GetValueOrDefault("snd_trophy")) : null; }
        catch (Exception ex) { Log.Error("Son de trophée", ex); return null; }
    }

    private static Clip? Ps3Clip(short[]? sound)
    {
        if (sound is not { Length: > 1 }) return null;
        var clip = new Clip(sound.Length / 2, 2, 48000, true);
        for (int i = 0; i < clip.Samples.Length; i++) clip.Samples[i] = Pcm(sound[i] / 32768f * Ps3Level);
        return clip;
    }

    internal static short Pcm(float value) => (short)MathF.Round(Math.Clamp(value, -1, 1) * 32767);
}

/// <summary>Son prêt à jouer : un fichier WAV (PCM 16 bits) en mémoire fixe, hors du ramasse-miettes. Windows le lit pendant qu'il joue.</summary>
internal sealed unsafe class Clip : IDisposable
{
    private const int Head = 44;
    public IntPtr Wav { get; private set; }
    public int Frames { get; }
    public int Channels { get; }
    public int Rate { get; }
    /// <summary>Son d'origine d'une console : il finit sa résonance pendant que le suivant joue. Les autres coupent le précédent.</summary>
    public bool Overlaps { get; }
    public IntPtr Data => Wav + Head;
    public int Bytes => Frames * Channels * 2;
    public Span<short> Samples => new((void*)Data, Frames * Channels);
    public double Seconds => (double)Frames / Rate;

    public Clip(int frames, int channels, int rate, bool overlaps)
    {
        (Frames, Channels, Rate, Overlaps) = (frames, channels, rate, overlaps);
        Wav = Marshal.AllocHGlobal(Head + Bytes);
        using var w = new BinaryWriter(new UnmanagedMemoryStream((byte*)Wav, Head, Head, FileAccess.Write), System.Text.Encoding.ASCII);
        w.Write("RIFF"u8); w.Write(36 + Bytes); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(rate); w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16);
        w.Write("data"u8); w.Write(Bytes);
    }

    public Clip(short[] pcm, int channels, int rate) : this(pcm.Length / channels, channels, rate, false) => pcm.AsSpan(0, Frames * channels).CopyTo(Samples);

    public void Dispose() { Marshal.FreeHGlobal(Wav); Wav = IntPtr.Zero; }
}
