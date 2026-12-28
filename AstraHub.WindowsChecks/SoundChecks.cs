using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AstraHub;
using AstraHub.Models;
using AstraHub.Services;
using Microsoft.Win32;

/// <summary>
/// Moteur de son : branchement et débranchement dans un registre fictif (rien n'est écrit dans le vrai son du PC), puis le vrai
/// module, chargé ici, à qui l'on passe des sons fabriqués.
/// </summary>
internal static class SoundChecks
{
    private const string Fx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}", Modes = "{d3993a3f-99c2-4402-b5ec-a92a0367664b}", Default = "{C18E2F7E-933D-4965-B7D1-1EEF228D2AF3}";
    private const string NoEffects = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5", Dts = "{8B778F49-83A0-4EE9-896A-ED52903EDF1F}", Apo = "{EC1CC9CE-FAED-4822-828A-82A81A6F018F}";
    private const string Render = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\", AudioKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Audio";
    private const string Prefix = "{0.0.0.00000000}.";

    private static void Must(bool ok, string message) { if (!ok) throw new InvalidOperationException("Moteur de son : " + message); }

    internal static void Verify()
    {
        string name = @"Software\AstraHubEssai\son-" + Environment.ProcessId, folder = Path.Combine(Path.GetTempPath(), "astrahub-son-" + Environment.ProcessId);
        Directory.CreateDirectory(folder);
        try
        {
            SoundEngine.TestRoot = () => Registry.CurrentUser.CreateSubKey(name);
            SoundEngine.TestFolder = folder;
            using (var root = Registry.CurrentUser.CreateSubKey(name)) { Wiring(root); }
            Engine(folder);
            using (var root = Registry.CurrentUser.CreateSubKey(name)) Connecting(root, folder);
            Games(folder);
            Published();
            Listening();
            foreach (var (full, shown) in new[] { ("Haut-parleurs (HyperX Cloud II Wireless)", "HyperX Cloud II Wireless"), ("2 - XG27AQWMG (2- AMD High Definition Audio Device)", "XG27AQWMG"),
                ("Haut-parleurs (2- High Definition Audio Device)", "Haut-parleurs (2- High Definition Audio Device)"), ("Headphones (AirPods Pro)", "AirPods Pro"), ("Salon", "Salon") })
                Must(AstraHub.Views.AudioView.ShortName(full) == shown, $"« {full} » s'affiche « {AstraHub.Views.AudioView.ShortName(full)} »");
        }
        finally
        {
            SoundEngine.TestRoot = null;
            SoundEngine.TestFolder = null;
            Registry.CurrentUser.DeleteSubKeyTree(name, false);
            using (var parent = Registry.CurrentUser.OpenSubKey(@"Software\AstraHubEssai")) if (parent is { SubKeyCount: 0 }) Registry.CurrentUser.DeleteSubKey(@"Software\AstraHubEssai", false);
            try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        Console.WriteLine("Moteur de son vérifié");
    }

    /// <summary>Tout le contenu d'une clé, pour comparer avant et après.</summary>
    private static string Dump(RegistryKey root, string path)
    {
        var text = new StringBuilder();
        void Walk(string at)
        {
            using var k = root.OpenSubKey(at);
            if (k == null) return;
            text.Append('[').Append(at).Append("]\n");
            foreach (string v in k.GetValueNames().Order()) text.Append(v).Append(" : ").Append(k.GetValueKind(v)).Append(" = ")
                .Append(k.GetValue(v) switch { string[] l => string.Join("|", l), byte[] b => Convert.ToHexString(b), var o => o?.ToString() }).Append('\n');
            foreach (string s in k.GetSubKeyNames().Order()) Walk(at + "\\" + s);
        }
        Walk(path);
        return text.ToString();
    }

    private static string Output(RegistryKey root, int n, Action<RegistryKey>? fill)
    {
        string key = $"{{{n:x8}-1111-2222-3333-444444444444}}";
        using (var d = root.CreateSubKey(Render + key)) d.SetValue("DeviceState", 1);
        if (fill != null) using (var fx = root.CreateSubKey(Render + key + @"\FxProperties")) fill(fx);
        return key;
    }

    private static void Wiring(RegistryKey root)
    {
        // Sorties copiées sur celles rencontrées en vrai : pilote Microsoft, pilote DTS en chaîne, Equalizer APO en fin de chaîne, effets coupés, aucun effet.
        string plain = Output(root, 1, k => { k.SetValue(Fx + ",5", "{C9453E73-8C5C-4463-9984-AF8BAB2F5447}"); k.SetValue(Fx + ",6", "{13AB3EBD-137E-4903-9D89-60BE8277FD17}"); k.SetValue(Modes + ",5", new[] { Default }); });
        string chained = Output(root, 2, k => { k.SetValue(Fx + ",13", new[] { Dts }); k.SetValue(Modes + ",5", new[] { Default, "{4780004E-7133-41D8-8C74-660DADD2C0EE}" }); k.SetValue("{9c119480-ddc2-4954-a150-5bd240d454ad},7", new byte[] { 11, 0, 0, 0 }, RegistryValueKind.Binary); });
        string taken = Output(root, 3, k => { k.SetValue(Fx + ",5", Dts); k.SetValue(Fx + ",7", Apo); k.SetValue(Modes + ",7", new[] { "{4780004E-7133-41D8-8C74-660DADD2C0EE}" }); });
        string muted = Output(root, 4, k => k.SetValue(NoEffects, 1));
        string bare = Output(root, 5, null);
        string all = Dump(root, Render.TrimEnd('\\'));
        object? Value(string key, string value) { using var k = root.OpenSubKey(Render + key + @"\FxProperties"); return k?.GetValue(value); }

        foreach (string key in new[] { plain, chained, taken, muted, bare }) Must(SoundEngine.LinkOf(Prefix + key) == SoundEngine.Link.None, "sortie vue comme branchée avant le branchement");
        Must(SoundEngine.HasEqualizerApo(Prefix + taken) && !SoundEngine.HasEqualizerApo(Prefix + plain), "Equalizer APO mal repéré");
        Must(SoundEngine.NeedsUnsigned, "règle des modules non signés mal lue");
        foreach (var place in new[] { SoundEngine.Place.End, SoundEngine.Place.Mode, SoundEngine.Place.Stream })
        {
            bool end = place == SoundEngine.Place.End;
            int slot = 5 + (int)place;
            foreach (string key in new[] { plain, chained, taken, muted, bare })
            {
                var (ok, message) = SoundEngine.Plug(Prefix + key, place);
                Must(ok, "branchement refusé : " + message);
                Must(SoundEngine.LinkOf(Prefix + key, out string why) == SoundEngine.Link.Ours, "sortie non branchée : " + why);
                (ok, message) = SoundEngine.Plug(Prefix + key, place);   // deux fois de suite : une seule place prise
                Must(ok, "second branchement refusé : " + message);
            }
            Must(SoundEngine.Plugged().Order().SequenceEqual(new[] { plain, chained, taken, muted, bare }.Order()), "liste des sorties branchées fausse");
            Must(Value(plain, Fx + ",5") is string s && s.StartsWith("{C9453E73"), "effet de Microsoft perdu");
            if (end) Must(Value(plain, Fx + ",7") as string == SoundEngine.ModuleId && Value(plain, Modes + ",7") is string[] m && m.SequenceEqual(new[] { Default }), "place simple mal posée");
            else
            {
                string own = slot == 6 ? "{13AB3EBD-137E-4903-9D89-60BE8277FD17}" : "{C9453E73-8C5C-4463-9984-AF8BAB2F5447}";
                Must(Value(plain, $"{Fx},{slot + 8}") is string[] c && c.SequenceEqual(new[] { own, SoundEngine.ModuleId }) && Value(plain, $"{Fx},{(slot == 6 ? 13 : 14)}") is string[] { Length: 1 }, "effet déjà en place perdu");
            }
            // Le casque de l'utilisateur : une chaîne DTS sur chaque son, rien d'autre. DTS garde sa place, la première.
            string[] first = slot == 5 ? new[] { Dts, SoundEngine.ModuleId } : new[] { Dts };
            Must(Value(chained, Fx + ",13") is string[] d && d.SequenceEqual(first) && (slot == 5 || Value(chained, $"{Fx},{slot + 8}") is string[] e && e.SequenceEqual(new[] { SoundEngine.ModuleId })), "chaîne DTS touchée");
            Must(SoundEngine.HasEqualizerApo(Prefix + taken), "Equalizer APO débranché par AstraHub");
            if (end) Must(Value(taken, Modes + ",7") is string[] { Length: 2 }, "modes du pilote perdus");
            Must(Value(muted, NoEffects) is 0, "effets restés coupés");
            Must(!SoundEngine.NeedsUnsigned, "modules non signés toujours refusés");

            // Une seule débranchée : les autres continuent. Toutes débranchées : plus rien ne reste, nulle part.
            Must(SoundEngine.Unplug(Prefix + plain).Ok && SoundEngine.LinkOf(Prefix + plain) == SoundEngine.Link.None && SoundEngine.LinkOf(Prefix + chained) == SoundEngine.Link.Ours, "débranchement d'une seule sortie");
            Must(SoundEngine.UnplugAll(), "rien à débrancher ?");
            using (var fx = root.OpenSubKey(Render + bare + @"\FxProperties")) Must(fx is { ValueCount: 0 }, "sortie sans effet non vidée");
            root.DeleteSubKey(Render + bare + @"\FxProperties", false);   // créée vide par AstraHub, sans effet pour Windows
            Must(Dump(root, Render.TrimEnd('\\')) == all, "valeurs d'origine non remises :\n" + Dump(root, Render.TrimEnd('\\')));
            Must(SoundEngine.NeedsUnsigned && Dump(root, @"SOFTWARE\AstraHub\Son") == "" && Dump(root, @"SOFTWARE\Classes\CLSID\" + SoundEngine.ModuleId) == "", "traces laissées dans Windows");
            Must(!SoundEngine.UnplugAll(), "rien n'était plus branché");
        }

        // Règle déjà changée par un autre (Equalizer APO) : jamais remise par AstraHub.
        using (var audio = root.CreateSubKey(AudioKey)) audio.SetValue("DisableProtectedAudioDG", 1);
        SoundEngine.Plug(Prefix + plain); SoundEngine.UnplugAll();
        Must(!SoundEngine.NeedsUnsigned, "règle d'un autre logiciel défaite");
        // Règle changée par AstraHub, puis Equalizer APO installé : il en a besoin, elle reste.
        root.DeleteSubKeyTree(AudioKey);
        SoundEngine.Plug(Prefix + plain);
        using (root.CreateSubKey(@"SOFTWARE\EqualizerAPO")) { }
        SoundEngine.UnplugAll();
        Must(!SoundEngine.NeedsUnsigned, "règle dont Equalizer APO a besoin défaite");
        root.DeleteSubKeyTree(@"SOFTWARE\EqualizerAPO");
        root.DeleteSubKeyTree(AudioKey);

        // Pilote réinstallé pendant ce temps : ses nouvelles valeurs restent.
        SoundEngine.Plug(Prefix + chained);
        using (var fx = root.OpenSubKey(Render + chained + @"\FxProperties", true)!) fx.SetValue(Fx + ",15", new[] { Dts, SoundEngine.ModuleId });
        SoundEngine.Unplug(Prefix + chained);
        Must(Value(chained, Fx + ",15") is string[] kept && kept.SequenceEqual(new[] { Dts }), "valeur d'un pilote écrasée");
        SoundEngine.Plug(Prefix + plain);
        using (var fx = root.OpenSubKey(Render + plain + @"\FxProperties", true)!) fx.DeleteValue(Fx + ",7");
        Must(SoundEngine.LinkOf(Prefix + plain) == SoundEngine.Link.None && SoundEngine.Plugged().Count == 0, "débranchement par un pilote non vu");
        SoundEngine.UnplugAll();
        Must(SoundEngine.KeyOf("n'importe quoi") == null && !SoundEngine.Plug("..\\..\\{x}").Ok, "identifiant douteux accepté");
        Must(!SoundEngine.Plug(Prefix + "{99999999-1111-2222-3333-444444444444}").Ok, "sortie inconnue branchée");
        SoundEngine.UnplugAll();
        SoundEngine.Plug(Prefix + plain);
        Must(SoundEngine.LinkOf(Prefix + plain) == SoundEngine.Link.Ours, "sortie prête pour la suite");
    }

    [ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IClassFactory { [PreserveSig] int CreateInstance(IntPtr outer, ref Guid iid, out IntPtr made); [PreserveSig] int LockServer(bool keep); }
    private delegate int GetClass(ref Guid clsid, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IClassFactory factory);

    /// <summary>
    /// Le module livré accepte d'être créé comme le fait Windows : emboîté dans un objet à lui. Le premier module ne l'acceptait pas,
    /// et Windows l'ignorait sans un mot (27/12).
    /// </summary>
    private static void Nested(IntPtr module)
    {
        Guid clsid = new(SoundEngine.ModuleId), factoryId = typeof(IClassFactory).GUID, unknown = new("00000000-0000-0000-C000-000000000046"), apo = new("FD7F2B29-24D0-4B5C-B177-592C39F9CA10");
        Must(Marshal.GetDelegateForFunctionPointer<GetClass>(NativeLibrary.GetExport(module, "DllGetClassObject"))(ref clsid, ref factoryId, out var factory) == 0, "fabrique du module");
        IntPtr outer = Marshal.GetIUnknownForObject(new object());
        try
        {
            int code = factory.CreateInstance(outer, ref unknown, out IntPtr made);
            Must(code == 0 && made != IntPtr.Zero, $"Windows ne pourrait pas créer l'effet (code {code:X8})");
            Must(Marshal.QueryInterface(made, in apo, out IntPtr effect) == 0, "effet sans son interface de traitement");
            Marshal.Release(effect);
            Must(Marshal.Release(made) == 0, "effet jamais libéré");
        }
        finally { Marshal.Release(outer); Marshal.ReleaseComObject(factory); }
    }

    /// <summary>
    /// Écoute du vrai Windows, en lecture seule : un son inaudible sur une sortie qui n'est pas celle utilisée, et Windows dit quel
    /// programme tient les effets.
    /// </summary>
    private static void Listening()
    {
        string? used = AstraHub.Core.Audio.DefaultOutput();
        string? other = AstraHub.Core.Audio.Outputs().Where(o => o.Id != used).OrderByDescending(o => o.Name.Contains("Steam")).Select(o => o.Id).FirstOrDefault();
        if (other == null) { Console.WriteLine("  (une seule sortie audio : écoute non contrôlée)"); return; }
        using (var sound = new AstraHub.Core.Audio.Whisper(other))
        {
            Must(sound.Playing, $"son inaudible refusé (code {sound.Code:X8})");
            for (int i = 0; i < 10; i++) { Must(sound.Feed(), "son inaudible interrompu"); System.Threading.Thread.Sleep(40); }
            var pids = AstraHub.Core.FileUse.Pids(Path.Combine(Environment.SystemDirectory, "AudioEng.dll"));
            var hosts = System.Diagnostics.Process.GetProcessesByName("audiodg").Select(p => p.Id).ToArray();
            Must(pids != null && hosts.Length > 0 && hosts.Any(pids.Contains), "moteur audio de Windows non reconnu");
            Console.WriteLine($"  Effets annoncés par Windows sur une autre sortie : {sound.Effects()?.Count.ToString() ?? "inconnus"}");
        }
        using (var none = new AstraHub.Core.Audio.Whisper("{0.0.0.00000000}.{99999999-1111-2222-3333-444444444444}")) Must(!none.Playing && none.Code != 0 && !none.Feed(), "sortie inconnue ouverte");
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Try(byte[] settings, int size, float rate, int channels, float[] sound, int frames, float[]? levels);

    private static void Engine(string folder)
    {
        string dll = Directory.GetFiles(folder, "AstraSon.dll", SearchOption.AllDirectories).Single();
        // Le réglage est bien écrit à côté du module, au format qu'il attend, pour cette sortie et en commun.
        string key = SoundEngine.Plugged().Single();
        uint a = SoundEngine.Write(key, new SoundSettings(6, 0, 0, Array.Empty<EqFilter>())), b = SoundEngine.Write(key, new SoundSettings(6, 0, 0, Array.Empty<EqFilter>()));
        Must(a != 0 && b == a + 1, "réglage non écrit");
        byte[] file = File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(dll)!, key + ".bin"));
        Must(file.Length == SoundEngine.SettingsSize && BitConverter.ToUInt32(file, 12) == b && file.SequenceEqual(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(dll)!, "reglages.bin"))), "fichier de réglage inattendu");
        SoundEngine.Refresh();
        Must(File.Exists(dll) && SoundEngine.Plugged().Count == 1, "mise à jour du module");

        IntPtr h = NativeLibrary.Load(dll);
        try
        {
            Nested(h);
            var run = Marshal.GetDelegateForFunctionPointer<Try>(NativeLibrary.GetExport(h, "AstraSonEssai"));
            const int rate = 48000, n = 32768;
            float[] Tone(double level) { var t = new float[rate * 2]; for (int i = 0; i < rate; i++) t[i * 2] = t[i * 2 + 1] = (float)(level * Math.Sin(2 * Math.PI * 1000 * i / rate)); return t; }
            double Gain(SoundSettings s, double level) { var t = Tone(level); Must(run(SoundEngine.Encode(s, 1), SoundEngine.SettingsSize, rate, 2, t, rate, null) > 0, "réglage refusé par le module"); return 20 * Math.Log10(t.Skip(rate).Max() / level); }

            // 100, 150, 200, 300, 400 % : la hausse annoncée est la hausse obtenue, et un son déjà fort ne sature pas.
            foreach (int percent in new[] { 100, 150, 200, 300, 400 })
            {
                double wanted = 20 * Math.Log10(percent / 100.0), got = Gain(new SoundSettings(wanted, 0, 0, Array.Empty<EqFilter>()), 0.05);
                Must(Math.Abs(got - wanted) < 0.05, $"{percent} % donne {got:0.00} dB au lieu de {wanted:0.00}");
            }
            var loud = Tone(1);
            run(SoundEngine.Encode(new SoundSettings(12, 0, 0, Array.Empty<EqFilter>()), 1), SoundEngine.SettingsSize, rate, 2, loud, rate, null);
            Must(loud.Max() <= 0.9442f && loud.Skip(rate).Max() > 0.93f, $"plafond : {loud.Max()}");

            // Le son d'origine, sans rien : identique au bit près, simplement décalé de 1,5 ms.
            var raw = Tone(0.9); var same = (float[])raw.Clone();
            int delay = run(SoundEngine.Encode(SoundSettings.Off, 1), SoundEngine.SettingsSize, rate, 2, same, rate, null);
            Must(delay is > 60 and < 80 && Enumerable.Range(0, 2 * (rate - delay)).All(i => same[i + 2 * delay] == raw[i]), "son d'origine modifié");

            // Chaque thème : ce qui sort du moteur est la courbe dessinée dans la page, à la compensation près.
            foreach (var theme in AudioService.Themes.Select(t => (t.Name, Filters: AudioService.SignatureOf(t.Id, 100))).Concat(GameSound.Presets.Select(p => (p.Name, p.Filters))))
                foreach (double[] bands in new[] { new double[10], new double[] { 6, 3, -2, 0, 4, -5, 0, 2, 8, -12 } })
                {
                    var filters = theme.Filters;
                    double pre = EqCurve.LoudnessPreamp(bands, filters);
                    var pulse = new float[n];
                    pulse[0] = 0.05f;
                    byte[] settings = SoundEngine.Encode(new SoundSettings(0, pre, 0, filters.Concat(EqCurve.BandFilters(bands)).ToArray()), 1);
                    Must(run(settings, settings.Length, rate, 1, pulse, n, null) > 0, "thème refusé par le module : " + theme.Name);
                    double[] drawn = EqCurve.Response(bands, filters, 60), at = EqCurve.Grid(60);
                    for (int i = 3; i < 60; i += 4)
                    {
                        Complex sum = 0, turn = Complex.FromPolarCoordinates(1, -2 * Math.PI * at[i] / rate), z = 1;
                        foreach (float v in pulse) { sum += v * z; z *= turn; }
                        double heard = 20 * Math.Log10(sum.Magnitude / 0.05);
                        Must(Math.Abs(heard - drawn[i] - pre) < 0.1, $"{theme.Name} à {at[i]:0} Hz : {heard:0.00} dB au lieu de {drawn[i] + pre:0.00}");
                    }
                }
            Audible(run);
            // Les curseurs : la courbe passe par chacun d'eux.
            double[] wish = { 12, -12, 5, 0, -3, 6, 6, -8, 2, 12 };
            var solved = EqCurve.BandFilters(wish);
            for (int i = 0; i < 10; i++)
            {
                double got = solved.Sum(f => EqCurve.FilterDb(f, EqualizerApo.Frequencies[i]));
                Must(Math.Abs(got - wish[i]) < 0.2, $"curseur {EqualizerApo.Frequencies[i]} Hz : {got:0.0} au lieu de {wish[i]}");
            }
        }
        finally { NativeLibrary.Free(h); }
        var options = new AudioOptions();
        options.Output("a").Boost = 250;
        Must(options.Output("a").Boost == 250 && options.Output("b").Boost == 100, "amplificateur partagé entre deux sorties");
    }

    /// <summary>
    /// Chaque thème s'entend, contre le son d'origine et contre les autres : du bruit rose passe par le vrai module, et l'on compare ce
    /// qui sort, par tiers d'octave. Le 28/12, le thème Film ne changeait que 1,8 dB en moyenne : personne ne l'entendait.
    /// </summary>
    private static void Audible(Try run)
    {
        const int rate = 48000, n = rate * 2;
        double[] bands = Enumerable.Range(0, 25).Select(i => 50 * Math.Pow(2, i / 3.0)).ToArray();
        double[] Through(string id)
        {
            var filters = AudioService.SignatureOf(id, 100);
            // Un sinus par tiers d'octave, tous ensemble, assez faibles pour que le limiteur ne s'en mêle pas.
            var sound = new float[n];
            for (int i = 0; i < n; i++) sound[i] = (float)bands.Select((f, k) => 0.004 * Math.Sin(2 * Math.PI * f * i / rate + k * k)).Sum();
            byte[] settings = SoundEngine.Encode(new SoundSettings(0, EqCurve.LoudnessPreamp(new double[10], filters), 0, filters), 1);
            Must(run(settings, settings.Length, rate, 1, sound, n, null) > 0, "thème refusé par le module : " + id);
            return bands.Select(f =>
            {
                Complex sum = 0, turn = Complex.FromPolarCoordinates(1, -2 * Math.PI * f / rate), z = 1;
                double all = 0;
                for (int i = rate / 2; i < n; i++) { double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i - rate / 2) / (n - rate / 2)); sum += sound[i] * w * z; z *= turn; all += w; }
                return 20 * Math.Log10(2 * sum.Magnitude / all / 0.004);
            }).ToArray();
        }
        var heard = new[] { "musique", "jeux", "film" }.Select(id => (Id: id, Out: Through(id))).Append((Id: "defaut", Out: Through("defaut"))).ToArray();
        Must(heard[3].Out.All(v => Math.Abs(v) < 0.05), "thème Défaut : son d'origine modifié");
        for (int i = 0; i < heard.Length; i++)
            for (int j = 0; j < i; j++)
            {
                double gap = heard[i].Out.Zip(heard[j].Out, (x, y) => Math.Abs(x - y)).Average();
                Must(gap >= 3, $"{heard[i].Id} et {heard[j].Id} se ressemblent trop : {gap:0.0} dB d'écart en moyenne");
            }
        // Un curseur à peine bougé ne fait pas sauter le volume.
        double small = EqCurve.LoudnessPreamp(new double[] { 0, 0, 0, 0, 0, 0.5, 0, 0, 0, 0 }, Array.Empty<EqFilter>());
        Must(Math.Abs(small) <= 0.2, $"volume qui saute de {small} dB pour une retouche de 0,5 dB");
        Console.WriteLine("  Écart moyen avec le son d'origine : " + string.Join(", ", heard.Take(3).Select(h => $"{h.Id} {h.Out.Average(Math.Abs):0.0} dB")));
    }

    /// <summary>
    /// Le branchement entier, de la demande à la preuve, avec un faux Windows qui lit le registre puis le réglage comme le vrai.
    /// Le 28/12, la preuve refusait un branchement réussi : le réglage partait deux fois, et elle attendait le premier numéro.
    /// </summary>
    private static void Connecting(RegistryKey root, string folder)
    {
        string map = @"Local\AstraHub.Son.Branchement" + Environment.ProcessId, apo = Path.Combine(folder, "apo"), key = Output(root, 6, k => k.SetValue(Fx + ",13", new[] { Dts })), device = Prefix + key;
        string clean = Dump(root, Render + key);
        Directory.CreateDirectory(apo);
        var settings = App.Settings.Audio;
        SoundEngine.Place? heard = null;   // place que ce Windows-là appelle vraiment
        bool frozen = false, stop = false, on = false;
        int restarts = 0;
        string? file = null;
        using var shared = MemoryMappedFile.CreateNew(map, 16 + 16 * 240);
        using var v = shared.CreateViewAccessor();
        v.Write(0, 0x4E4F5341); v.Write(4, 1); v.Write(8, 16);
        v.Write(16, 1u); v.Write(20, 48000); v.Write(24, 2);
        v.WriteArray(16 + 48, device.PadRight(96, '\0').ToCharArray(), 0, 96);
        bool Has(SoundEngine.Place p) { using var fx = root.OpenSubKey(Render + key + @"\FxProperties"); return fx?.GetValue($"{Fx},{13 + (int)p}") is string[] list && list.Contains(SoundEngine.ModuleId); }
        bool Restart()
        {
            restarts++;
            file = Directory.GetFiles(folder, key + ".bin", SearchOption.AllDirectories).SingleOrDefault();
            Volatile.Write(ref on, frozen || heard is { } p && Has(p));
            return true;
        }
        var engine = new Thread(() =>
        {
            for (; !Volatile.Read(ref stop); Thread.Sleep(10))
            {
                if (!Volatile.Read(ref on) || file == null) continue;
                using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var b = new byte[16];
                f.ReadExactly(b);
                v.Write(16 + 12, frozen ? 5u : BitConverter.ToUInt32(b, 12));
                v.Write(16 + 24, (ulong)Environment.TickCount64);
            }
        }) { IsBackground = true };
        try
        {
            (SoundEngine.TestRestart, SoundEngine.TestMap, SoundEngine.Patience, EqualizerApo.ConfigDirOverride) = (Restart, map, 500, apo);
            App.Settings.Audio = new AudioOptions { Active = "film" };
            var audio = new AudioService();
            engine.Start();
            void Good(SoundEngine.Place place, int times, string what)
            {
                (heard, restarts) = (place, 0);
                var (ok, message) = audio.Connect(device);
                Must(ok && restarts == times && Has(place) && SoundEngine.LinkOf(device) == SoundEngine.Link.Ours, $"{what} : « {message} », {restarts} relance(s)");
                (ok, message) = audio.Disconnect(device);
                Must(ok && Dump(root, Render + key) == clean, $"{what}, puis débranché : « {message} »");
            }
            void Bad(string reason, string what)
            {
                restarts = 0;
                var (ok, message) = audio.Connect(device);
                Must(!ok && restarts == 4 && message.Contains(reason) && !message.Contains("n°") && message.EndsWith("Tout est remis comme avant.") && Dump(root, Render + key) == clean, $"{what} : « {message} », {restarts} relance(s)");
            }
            Good(SoundEngine.Place.End, 1, "branchement du premier coup");
            Good(SoundEngine.Place.Mode, 2, "seconde place");
            // « Son d'origine » : plus aucun traitement ; « Avec AstraHub » : le thème revient, tel qu'il était.
            audio.Connect(device);
            byte[] Sent() => File.ReadAllBytes(Directory.GetFiles(folder, key + ".bin", SearchOption.AllDirectories).Single());
            audio.SendOutput(device);
            byte[] theme = Sent();
            audio.SendOriginal(device);
            byte[] origin = Sent();
            audio.SendOutput(device);
            byte[] back = Sent();
            Must(BitConverter.ToUInt32(theme, 16) == 1 && BitConverter.ToUInt32(theme, 36) == 5 && BitConverter.ToUInt32(origin, 16) == 0 && BitConverter.ToUInt32(origin, 36) == 0 && back.AsSpan(16, 408).SequenceEqual(theme.AsSpan(16, 408)), "comparaison avec le son d'origine");
            audio.Disconnect(device);
            Good(SoundEngine.Place.Stream, 3, "dernière place");
            heard = null;
            Bad("", "aucune place entendue");
            frozen = true;
            Bad("le réglage n'arrive pas", "réglage jamais lu");
            frozen = false;
            // L'amplificateur bouge pendant la vérification : le réglage vu est plus récent que celui attendu, et c'est bon aussi.
            bool moving = true;
            var hand = Task.Run(() => { while (Volatile.Read(ref moving)) { audio.SendOutput(device); Thread.Sleep(3); } });
            try { Good(SoundEngine.Place.End, 1, "curseur déplacé pendant la vérification"); }
            finally { Volatile.Write(ref moving, false); hand.Wait(); }
        }
        finally
        {
            Volatile.Write(ref stop, true);
            if (engine.IsAlive) engine.Join();
            (SoundEngine.TestRestart, SoundEngine.TestMap, SoundEngine.Patience, EqualizerApo.ConfigDirOverride) = (null, null, 8000, null);
            App.Settings.Audio = settings;
        }
        Console.WriteLine("  Branchement complet rejoué : trois places, refus et curseur en mouvement");
    }

    /// <summary>Réglages publiés par jeu : bien formés, reconnus au bon titre, gardés à part du thème Jeux, et le plateau « LS » lu comme Equalizer APO.</summary>
    private static void Games(string folder)
    {
        Must(GameSound.Presets.Select(p => p.Id).Distinct().Count() == GameSound.Presets.Length && GameSound.Presets.SelectMany(p => p.Titles).Distinct().Count() == GameSound.Presets.Sum(p => p.Titles.Length), "réglage de jeu en double");
        foreach (var p in GameSound.Presets)
            Must(p.Filters.Length is > 1 and <= SoundEngine.MaxFilters && p.Filters.All(f => f is { Type: "PK" or "LS", Freq: > 20 and < 20000, Gain: >= -12 and <= 12, Q: >= 0.5 and <= 10 }) &&
                p.Page.StartsWith("https://") && p.Titles.All(t => t == GameSound.Plain(t)) && p.Spatial is "off" or "keep", "réglage de jeu mal formé : " + p.Id);
        foreach (var (title, id) in new[] { ("Counter-Strike 2", "cs2"), ("Counter-Strike: Source", null), ("Counter-Strike", null), ("Escape from Tarkov", "tarkov"), ("Escape from Tarkov: Arena", null),
            ("Tom Clancy's Rainbow Six® Siege X", "siege"), ("Tom Clancy’s Rainbow Six® Siege", "siege"), ("Apex Legends™", "apex"), ("PUBG: BATTLEGROUNDS", "pubg"), ("Call of Duty®: Warzone™", "warzone"),
            ("Call of Duty®: Modern Warfare® 4", "mw4"), ("Call of Duty®: Modern Warfare®", null), ("Battlefield™ 6", "bf6"), ("Battlefield™ 2042", null), ("ARC Raiders", "arc"), ("VALORANT", "valorant"), ("™", null) })
            Must(GameSound.ForTitle(title)?.Id == id, $"« {title} » reconnu comme « {GameSound.ForTitle(title)?.Id} »");

        // « LS 70 Hz -12 dB Q 0,93 » : Equalizer APO place le centre du plateau à 88 Hz. Valeurs calculées à part, d'après son code source.
        var shelf = new EqFilter("LS", 70, -12, 0.93, "");
        Must(Math.Abs(shelf.Centered().Freq - 87.983) < 0.01 && shelf.Centered().Type == "LSC" && new[] { (20, -12.252), (40, -12.504), (70, -9.361), (120, -1.683), (200, 0.518) }.All(x => Math.Abs(EqCurve.FilterDb(shelf, x.Item1) - x.Item2) < 0.002) &&
            shelf.ToApo() == "Filter: ON LS Fc 70 Hz Gain -12.0 dB Q 0.93" && new EqFilter("PK", 222.9, 4.2, 1.25, "").ToApo() == "Filter: ON PK Fc 222.9 Hz Gain 4.2 dB Q 1.25", "plateau grave des réglages publiés");

        var sheets = new Dictionary<uint, SteamAppInfo.Entry> { [1] = new("Tir", "game", new(), false, true), [2] = new("Ferme", "game", new(), false), [3] = new("Banc", "application", new(), false, true) };
        Game G(string name, string steam, int day, bool hidden = false) => new() { Id = name, Name = name, SteamAppId = steam, LastPlayed = new DateTime(2026, 12, day), Hidden = hidden };
        string riot = Path.Combine(folder, "riot");
        var games = new[] { G("Tir", "1", 20), G("Ferme", "2", 21), G("Banc", "3", 22), G("Apex Legends", "", 2), G("Counter-Strike 2", "730", 9), G("Fortnite", "", 23, true) };
        Must(GameSound.Detect(games, sheets, riot).Select(f => f.Name + ">" + f.Preset.Id).SequenceEqual(["Counter-Strike 2>cs2", "Apex Legends>apex", "Tir>fps"]), "jeux compétitifs mal trouvés");
        Directory.CreateDirectory(Path.Combine(riot, "valorant.live"));
        Must(GameSound.Detect(games, sheets, riot).Any(f => f.Preset.Id == "valorant"), "Valorant installé non trouvé");

        var before = App.Settings.Audio;
        try
        {
            App.Settings.Audio = new AudioOptions { Active = "jeux" };
            var audio = new AudioService();
            audio.Keep(new AudioValues { Intensity = 60, Spatial = "auto" });
            Must(audio.IsCustom("jeux") && AudioService.PresetOf("jeux") == null && AudioService.NameOf("jeux") == "Jeux", "thème Jeux d'origine");
            App.Settings.Audio.Game = "tarkov";
            Must(!audio.IsCustom("jeux") && audio.ValuesOf("jeux") is { Intensity: 100, Preamp: 0, Spatial: "off" } v && v.Bands.All(b => b == 0) &&
                AudioService.SignatureOf("jeux", 100).SequenceEqual(GameSound.Find("tarkov")!.Filters) && AudioService.SignatureOf("film", 100).Length == 5 && AudioService.NameOf("jeux") == "Jeux · Escape from Tarkov", "réglage de jeu modifié en route");
            audio.Keep(new AudioValues { Intensity = 80 });
            App.Settings.Audio.Game = "cs2";
            Must(!audio.IsCustom("jeux") && audio.ValuesOf("jeux").Intensity == 100, "retouche d'un jeu passée à un autre");
            App.Settings.Audio.Game = "tarkov";
            Must(audio.ValuesOf("jeux").Intensity == 80, "retouche d'un jeu perdue");
            audio.ResetTheme("jeux");
            App.Settings.Audio.Game = "";
            Must(audio.ValuesOf("jeux").Intensity == 60, "retouche du thème Jeux perdue");
            App.Settings.Audio.Game = "inconnu";
            Must(AudioService.PresetOf("jeux") == null && audio.ValuesOf("jeux").Intensity == 60, "réglage inconnu");
        }
        finally { App.Settings.Audio = before; }
    }

    /// <summary>L'état publié par le module, écrit ici à la main, est lu à la bonne place.</summary>
    private static void Published()
    {
        string name = @"Local\AstraHub.Son.Essai" + Environment.ProcessId, id = Prefix + "{00000001-1111-2222-3333-444444444444}";
        using var none = new SoundEngine.Monitor(name);
        Must(none.Read(id) == null, "état inventé");
        using var map = MemoryMappedFile.CreateNew(name, 16 + 16 * 240);
        using var v = map.CreateViewAccessor();
        v.Write(0, 0x4E4F5341); v.Write(4, 1); v.Write(8, 16);
        void Put(int place, string device, uint number, long age)
        {
            long at = 16 + place * 240;
            v.Write(at, 1u); v.Write(at + 4, 48000); v.Write(at + 8, 8); v.Write(at + 12, number); v.Write(at + 16, 96000ul); v.Write(at + 24, (ulong)(Environment.TickCount64 - age));
            v.Write(at + 32, 0.25f); v.Write(at + 36, 0.5f); v.Write(at + 40, 0.75f); v.Write(at + 44, 1f);
            v.WriteArray(at + 48, device.PadRight(96, '\0').ToCharArray(), 0, 96);
        }
        Put(2, id, 7, 5000); Put(5, id.ToUpperInvariant(), 9, 20); Put(6, Prefix + "{00000002-1111-2222-3333-444444444444}", 12, 0);
        using var monitor = new SoundEngine.Monitor(name);
        var s = monitor.Read(id);
        Must(s is { Number: 9, Rate: 48000, Channels: 8, Frames: 96000, In: 0.25f, Out: 0.5f, Held: 0.75f } && s.AgeMs is >= 0 and < 2000, "état mal lu : " + s);
        Must(monitor.Read(Prefix + "{00000003-1111-2222-3333-444444444444}") == null, "état d'une autre sortie");
    }
}
