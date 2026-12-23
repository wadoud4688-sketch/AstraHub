using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;
using AstraHub;
using AstraHub.Models;
using AstraHub.Services;

/// <summary>
/// Recherche des jeux de console sur tout le PC et suivi des jeux déplacés, avec de faux jeux (quelques kilo-octets, fabriqués
/// ici) dans un dossier temporaire. Aucun fichier, réglage ou émulateur de l'utilisateur n'est modifié.
/// </summary>
internal static class GameSearchChecks
{
    private static void Must(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

    internal static void Verify()
    {
        var temp = Directory.CreateTempSubdirectory("astra-jeux-");
        string root = temp.FullName;
        var (emulators, emu, plays, covers, folders) = (App.Settings.Emulators, App.Settings.Emu, App.Settings.RomPlays, App.Settings.DownloadCovers, App.Settings.GameFolders);
        try
        {
            App.Settings.DownloadCovers = false;
            App.Settings.GameFolders = [P("Vrac")];
            VerifyFormats();
            VerifyCoverMatch();
            VerifyWatchPoints();
            VerifyFollow();
            Console.WriteLine("Recherche des jeux sur tout le PC, jeux déplacés et jeux introuvables vérifiés");
        }
        finally
        {
            (App.Settings.Emulators, App.Settings.Emu, App.Settings.RomPlays, App.Settings.DownloadCovers, App.Settings.GameFolders) = (emulators, emu, plays, covers, folders);
            temp.Delete(true);
        }

        string P(string path) => Path.Combine(root, path);
        string Put(string path, byte[] content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(P(path))!);
            File.WriteAllBytes(P(path), content);
            return P(path);
        }
        Emulator Emulator(string kind, string exe) => EmulatorService.Create(Put(exe, []), EmulatorService.Known.First(k => k.Name == kind));

        // La recherche rapide de jaquettes doit choisir exactement le même jeu que la comparaison complète, titre par titre.
        void VerifyCoverMatch()
        {
            string[] heads = ["Super Mario", "The Legend of Zelda", "Gran Turismo", "Final Fantasy", "God of War", "Metal Gear Solid", "Pokémon", "Kirby"];
            string[] tails = ["", "2", "3", "III", "Galaxy", "Galaxy 2", "Galaxy + Galaxy 2", "Tears of the Kingdom", "Odyssey", "Remastered", "Ghost of Sparta", "Sword & Shield", "World Deluxe Edition"];
            var index = (from h in heads from t in tails let title = (h + " " + t).Trim() select new IndexEntry { T = title, N = RomCovers.Norm(title), I = title, R = "PAL" }).ToList();
            int found = 0;
            foreach (string title in index.Select(e => e.T).Concat(["Zelda Tears of the Kingdom", "God of War : Ghost of Sparta", "Mario Galaxy 2", "Rien de connu", "Super Mario Galaxy Galaxy 2", ""]))
            {
                string n = RomCovers.Norm(title);
                IndexEntry? expected = null;
                double best = 0;
                foreach (var e in index) if (n.Length > 0 && RomCovers.Similarity(n, e.N) is >= 0.8 and var s && s > best) { best = s; expected = e; }
                Must(ReferenceEquals(expected, RomCovers.Match(index, title, "eu")), $"La recherche rapide de jaquettes ne choisit pas le bon jeu pour « {title} ».");
                if (expected != null) found++;
            }
            Must(found >= index.Count, "Jaquettes de titres connus introuvables.");
        }

        // Le contenu décide, pas l'extension.
        void VerifyFormats()
        {
            string? Of(string name, byte[] content) { string f = Put(Path.Combine("formats", name), content); return RomFinder.Console(f, content.Length); }
            Must(Of("a.iso", Ps3("BCES00001", "Un")) == "ps3" && Of("b.iso", Ps2("SLES_500.01")) == "ps2", "Image PS3 ou PS2 non reconnue.");
            Must(Of("c.iso", Iso(("SYSTEM.CNF", "BOOT = cdrom:\\SLES_000.01;1"u8.ToArray()))) == "ps1", "Image PS1 prise pour une autre console.");
            Must(Of("d.iso", Iso(("SETUP.EXE", new byte[64]))) == null && Of("e.iso", new byte[4096]) == null && Of("vide.iso", []) == null, "Une image .iso ordinaire est prise pour un jeu.");
            Must(Of("f.nsp", Nsp("0123.nca")) == "switch" && Of("exefs.nsp", Nsp("main.npdm")) == null && Of("g.nsp", new byte[4096]) == null, "Paquet Switch mal reconnu.");
            byte[] At(int size, int offset, params byte[] bytes) { var b = new byte[size]; bytes.CopyTo(b, offset); return b; }
            Must(Of("h.wbfs", [.. "WBFS"u8, .. At(0x400, 0x1FC, [.. "RMGP01"u8, .. new byte[18], 0x5D, 0x1C, 0x9E, 0xA3])]) == "wii", "Image Wii non reconnue.");
            Must(Of("i.nes", [.. "NES\u001A"u8, .. new byte[0x4000]]) == "nes" && Of("j.gb", At(0x8000, 0x104, 0xCE, 0xED, 0x66, 0x66)) == "gb", "Cartouche NES ou Game Boy non reconnue.");
            Must(Of("k.sfc", At(0x20000, 0x7FDC, 0x34, 0x12, 0xCB, 0xED)) == "snes" && Of("l.sfc", new byte[0x20000]) == null, "Cartouche Super Nintendo mal reconnue.");
            Must(Of("m.3ds", At(0x400, 0x100, 0x4E, 0x43, 0x53, 0x44)) == "3ds" && Of("scene.3ds", At(0x400, 0, 0x4D, 0x4D)) == null, "Un fichier de modèle 3D est pris pour un jeu 3DS.");
            Directory.Delete(P("formats"), true);
        }

        static void VerifyWatchPoints()
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            Must(RomFinder.WatchPoint(@"Q:\Jeux\PS2\Rom") == @"Q:\Jeux" && RomFinder.WatchPoint(@"Q:\Rom") == @"Q:\Rom" && RomFinder.WatchPoint(@"Q:\") == null, "Point de surveillance incorrect.");
            Must(desktop.Length == 0 || RomFinder.WatchPoint(Path.Combine(desktop, "A", "B")) == Path.Combine(desktop, "A") && RomFinder.WatchPoint(desktop) == desktop, "Point de surveillance du Bureau incorrect.");
            Must(RomFinder.WatchPoint(Path.Combine(programs, "PCSX2", "roms")) == Path.Combine(programs, "PCSX2"), "Point de surveillance des programmes incorrect.");
        }

        void VerifyFollow()
        {
            Emulator ps3 = Emulator("RPCS3", @"Emulateurs\PS3\rpcs3.exe"), ps2 = Emulator("PCSX2", @"Emulateurs\PS2\pcsx2.exe"), nes = Emulator("FCEUX", @"Emulateurs\NES\fceux.exe"), nsw = Emulator("Ryujinx", @"Emulateurs\Switch\ryujinx.exe");
            Put(@"Games\ROM\Le dieu.iso", Ps3("BCES00002", "Le dieu"));
            Put(@"Vieux\PS2\Course (Europe).chd", new byte[5000]);
            ps3.RomFolders = [P(@"Games\ROM")];
            ps2.RomFolders = [P(@"Vieux\PS2")];
            // Les dossiers déclarés dans un vrai PCSX2 de ce PC ne font pas partie de l'essai.
            ps2.IgnoredFolders = EmuImport.Folders(ps2);
            App.Settings.Emulators = [ps3, ps2, nes, nsw];
            App.Settings.Emu = new EmuOptions();
            App.Settings.RomPlays = new() { ["ps3:BCES00002"] = new RomPlay { EmulatorId = ps3.Id, RomPath = P(@"Games\ROM\Le dieu.iso") } };
            int saves = 0;
            using var watcher = new EmuWatcher { Save = () => saves++, Roots = _ => [root] };
            void Check() => Wait(watcher.CheckAsync(full: false));
            string Ask() { var asked = watcher.SearchNowAsync(); Wait(asked); return asked.Result; }
            bool Has(Emulator e, string path) => EmulatorService.ScanRoms(e).Any(r => r.Path.Equals(P(path), StringComparison.OrdinalIgnoreCase));

            Check();
            Must(watcher.Searches == 0 && App.Settings.Emu.Places.Count == 2 && saves == 1, "L'emplacement des jeux n'est pas noté : " + string.Join(" | ", App.Settings.Emu.Places.Select(p => p.Key + " " + p.Value.Path)));
            Check();
            Must(saves == 1, "Les réglages sont réécrits sans raison.");

            // Dossiers déplacés et renommés : suivis seuls, même un format qui ne dit pas sa console (.chd).
            Directory.CreateDirectory(P(@"Emulateurs\mes trucs"));
            Directory.Move(P(@"Games\ROM"), P(@"Emulateurs\mes trucs\ps3 à moi"));
            Directory.Move(P("Vieux"), P("Neuf"));
            Check();
            Must(ps3.RomFolders.SequenceEqual([P(@"Emulateurs\mes trucs\ps3 à moi")]) && Has(ps3, @"Emulateurs\mes trucs\ps3 à moi\Le dieu.iso"), "Le dossier de jeux PS3 déplacé n'est pas suivi : " + string.Join(" | ", ps3.RomFolders));
            Must(ps2.RomFolders.SequenceEqual([P(@"Neuf\PS2")]) && Has(ps2, @"Neuf\PS2\Course (Europe).chd"), "Le dossier de jeux PS2 déplacé n'est pas suivi : " + string.Join(" | ", ps2.RomFolders));
            Must(App.Settings.RomPlays["ps3:BCES00002"].RomPath == P(@"Emulateurs\mes trucs\ps3 à moi\Le dieu.iso") && watcher.LastReport.Contains("2 jeux retrouvés"), "La dernière partie ne suit pas le jeu déplacé : " + watcher.LastReport);
            Must(App.Settings.Emu.Lost.Count == 0, "Un jeu retrouvé est annoncé introuvable.");
            Check();
            Must(watcher.Searches == 1, "La recherche recommence sans raison.");

            // Jeux posés n'importe où. Dossier propre : suivi en entier. Dossier fourre-tout ou mélangé : le jeu seul.
            Put(@"Nimporte\quoi\Rise.iso", Ps2("SLES_500.02"));
            Put(@"Vrac\Plombier.nes", [.. "NES\u001A"u8, .. new byte[0x4000]]);
            Put(@"Vrac\facture.pdf", new byte[10]);
            Put(@"Bureau\Carte SD\switch\appli.nro", new byte[4096]);
            Put(@"Bureau\Carte SD\atmosphere\contents\01\exefs.nsp", Nsp("main.npdm"));
            Put(@"Bureau\Carte SD\Héros.nsp", Nsp("0123.nca"));
            Put(@"Melange\Pilote SSD.iso", Iso(("SETUP.EXE", new byte[64])));
            Put(@"Melange\Tir.iso", Ps2("SLES_500.03"));
            Put(@"Collection\A\a.iso", Ps3("BCES00003", "A"));
            Put(@"Collection\B\PS3_GAME\PARAM.SFO", Sfo("BCES00004", "B"));
            Put(@"Collection\B\PS3_GAME\USRDIR\EBOOT.BIN", new byte[16]);
            Put(@"steamapps\common\Retro\dedans.nes", [.. "NES\u001A"u8, .. new byte[0x4000]]);
            string text = Ask();
            Must(ps2.RomFolders.SequenceEqual([P(@"Neuf\PS2"), P(@"Nimporte\quoi")]) && ps2.RomFiles.SequenceEqual([P(@"Melange\Tir.iso")]), "Jeux PS2 mal rangés : " + string.Join(" | ", ps2.RomFolders.Concat(ps2.RomFiles)));
            Must(nes.RomFolders.Count == 0 && nes.RomFiles.SequenceEqual([P(@"Vrac\Plombier.nes")]) && Has(nes, @"Vrac\Plombier.nes"), "Un dossier fourre-tout est suivi en entier : " + string.Join(" | ", nes.RomFolders.Concat(nes.RomFiles)));
            Must(nsw.RomFolders.Count == 0 && nsw.RomFiles.SequenceEqual([P(@"Bureau\Carte SD\Héros.nsp")]), "Une copie de carte SD envahit la bibliothèque : " + string.Join(" | ", nsw.RomFolders.Concat(nsw.RomFiles)));
            Must(ps3.RomFolders.Contains(P("Collection")) && ps3.RomFolders.Count == 2 && Has(ps3, @"Collection\B") && Has(ps3, @"Collection\A\a.iso"), "Un dossier par jeu mal réuni : " + string.Join(" | ", ps3.RomFolders));
            Must(text.StartsWith("6 nouveaux jeux", StringComparison.Ordinal), "Résultat de la recherche mal annoncé : " + text);
            Must(DiskCleaner.Untouchable().Contains(P(@"Vrac\Plombier.nes")), "Un jeu suivi seul n'est pas protégé du nettoyage.");
            int before = saves;
            Must(Ask() == "Tous les jeux de ce PC sont déjà dans AstraHub." && saves == before, "Une recherche sans nouveauté annonce ou enregistre quelque chose.");

            // Dossier retiré par l'utilisateur : il ne revient pas.
            nes.RomFiles = [];
            nes.IgnoredFolders = [P("Vrac")];
            Ask();
            Must(nes.RomFiles.Count == 0 && nes.RomFolders.Count == 0, "Un jeu retiré par l'utilisateur revient.");

            // Jeu introuvable : signalé une fois, retrouvé quand il revient ailleurs. Jeu jamais lancé et supprimé : rien.
            byte[] god = File.ReadAllBytes(P(@"Emulateurs\mes trucs\ps3 à moi\Le dieu.iso"));
            File.Delete(P(@"Emulateurs\mes trucs\ps3 à moi\Le dieu.iso"));
            File.Delete(P(@"Nimporte\quoi\Rise.iso"));
            Check();
            Must(App.Settings.Emu.Lost.SequenceEqual(["ps3:BCES00002"]) && watcher.LastReport.Contains("Introuvable sur ce PC : Le dieu") && !watcher.LastReport.Contains("Rise"), "Jeu introuvable mal signalé : " + watcher.LastReport);
            int searches = watcher.Searches;
            Check();
            Must(!watcher.LastReport.Contains("Introuvable") && watcher.Searches == searches, "Un jeu introuvable est signalé deux fois.");
            Put(@"Encore ailleurs\Le dieu.iso", god);
            Must(Ask().StartsWith("Jeu retrouvé : Le dieu", StringComparison.Ordinal) && App.Settings.Emu.Lost.Count == 0 && ps3.RomFolders.Contains(P("Encore ailleurs")), "Un jeu remis ailleurs n'est pas retrouvé.");

            // Déplacement vu tout de suite, sans attendre la prochaine vérification ; même le dossier qui contient celui des jeux.
            watcher.Settle = TimeSpan.FromMilliseconds(200);
            watcher.Start();
            Check();
            searches = watcher.Searches;
            Directory.CreateDirectory(P("Encore ailleurs bis"));
            Directory.Move(P("Encore ailleurs"), P(@"Encore ailleurs bis\dedans"));
            var limit = DateTime.Now.AddSeconds(10);
            while (DateTime.Now < limit && ps3.RomFolders.Contains(P("Encore ailleurs"))) Wait(Task.Delay(50));
            Must(ps3.RomFolders.Contains(P(@"Encore ailleurs bis\dedans")) && !ps3.RomFolders.Contains(P("Encore ailleurs")), "Un dossier de jeux déplacé n'est pas vu tout de suite : " + string.Join(" | ", ps3.RomFolders));
            watcher.Stop();

            // Une partie qui commence arrête la recherche.
            for (int i = 0; i < 80; i++) Directory.CreateDirectory(P($@"Beaucoup\{i}"));
            Must(RomFinder.Search(App.Settings.Emulators, [], [root], () => true) == null, "La recherche ne s'arrête pas pour une partie.");
        }
    }

    private static void Wait(Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
        if (!task.IsCompleted) Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    // ───────────── Faux jeux ─────────────
    private static byte[] Ps3(string id, string title) => Iso((@"PS3_GAME\PARAM.SFO", Sfo(id, title)));
    private static byte[] Ps2(string serial) => Iso(("SYSTEM.CNF", Encoding.ASCII.GetBytes($"BOOT2 = cdrom0:\\{serial};1\r\n")));

    /// <summary>Paquet PFS0 avec un seul fichier de ce nom.</summary>
    private static byte[] Nsp(string name)
    {
        var b = new byte[4096];
        "PFS0"u8.CopyTo(b);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), 32);
        Encoding.ASCII.GetBytes(name).CopyTo(b, 40);
        return b;
    }

    /// <summary>PARAM.SFO avec l'identifiant et le titre.</summary>
    private static byte[] Sfo(string id, string title)
    {
        string keys = "TITLE\0TITLE_ID\0";
        var values = new[] { Encoding.UTF8.GetBytes(title + "\0"), Encoding.UTF8.GetBytes(id + "\0") };
        int keyTable = 20 + 32, data = keyTable + 16;
        var b = new byte[data + 128];
        new byte[] { 0, (byte)'P', (byte)'S', (byte)'F', 1, 1, 0, 0 }.CopyTo(b, 0);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), keyTable);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), data);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16), 2);
        Encoding.ASCII.GetBytes(keys).CopyTo(b, keyTable);
        for (int i = 0; i < 2; i++)
        {
            int e = 20 + i * 16;
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(e), (short)(i * 6));
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(e + 2), 0x0204);
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(e + 4), values[i].Length);
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(e + 8), 64);
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(e + 12), i * 64);
            values[i].CopyTo(b, data + i * 64);
        }
        return b;
    }

    /// <summary>Image ISO 9660 minimale : un fichier à la racine, ou dans un dossier.</summary>
    private static byte[] Iso((string Path, byte[] Content) file)
    {
        var parts = file.Path.Split('\\');
        var b = new byte[(19 + (file.Content.Length + 2047) / 2048) * 2048 + 2048];
        b[16 * 2048] = 1;
        "CD001"u8.CopyTo(b.AsSpan(16 * 2048 + 1));
        Entry(16 * 2048 + 156, "\0", 17, 2048, true);
        int at = 17;
        for (int i = 0; i < parts.Length; i++)
        {
            bool last = i == parts.Length - 1;
            int next = last ? 19 : 18;
            int o = at * 2048;
            o += Entry(o, "\0", at, 2048, true);
            o += Entry(o, "\u0001", 17, 2048, true);
            Entry(o, last ? parts[i] + ";1" : parts[i], next, last ? file.Content.Length : 2048, !last);
            at = next;
        }
        file.Content.CopyTo(b, 19 * 2048);
        return b;

        int Entry(int o, string name, int sector, int length, bool folder)
        {
            int size = (33 + name.Length + 1) & ~1;
            b[o] = (byte)size;
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(o + 2), sector);
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(o + 10), length);
            b[o + 25] = (byte)(folder ? 2 : 0);
            b[o + 32] = (byte)name.Length;
            Encoding.ASCII.GetBytes(name).CopyTo(b, o + 33);
            return size;
        }
    }
}
