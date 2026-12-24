using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using System.IO.Compression;
using System.Diagnostics;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

public sealed class RecoveryTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("astra-tests-").FullName;
    readonly SaveTarget target = new("pc:test", "Test");
    string Journal => Path.Combine(root, "boost.json");
    string Save => Path.Combine(root, "save.dat");
    public sealed class Profile
    {
        public string Name { get; set; } = "initial";
        public string? Optional { get; set; }
    }

    [Fact]
    public void MissingProfileAndLegacyUtf8AreAccepted()
    {
        Assert.Equal("initial", Store.LoadProfile<Profile>(Journal).Name);
        File.WriteAllText(Journal, """{"Name":"Jeux préférés","Optional":null}""", System.Text.Encoding.UTF8);
        Assert.Equal("Jeux préférés", Store.LoadProfile<Profile>(Journal).Name);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("""{"Name":null}""")]
    public void InvalidProfileIsPreserved(string json)
    {
        File.WriteAllText(Journal, json);
        var error = Record.Exception(() => Store.LoadProfile<Profile>(Journal));
        Assert.True(error is InvalidDataException or System.Text.Json.JsonException);
        Assert.Equal(json, File.ReadAllText(Journal));
    }

    [Fact]
    public void LockedProfileDoesNotBecomeAnEmptyProfile()
    {
        File.WriteAllText(Journal, "{}");
        using var locked = File.Open(Journal, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.ThrowsAny<IOException>(() => Store.LoadProfile<Profile>(Journal));
    }

    public RecoveryTests()
    {
        Log.Redirect = Path.Combine(root, "diagnostic.log");
        App.Settings.Folder = Path.Combine(root, "archives");
        SaveFinder.Sources = [new(Save, false, "")];
        Amd.Offline = Amd.DisconnectAfterWrite = false;
        Amd.Value = -5;
    }
    public void Dispose()
    {
        Log.Redirect = TestLog.Default;
        Directory.Delete(root, true);
    }

    [Theory]
    [InlineData("apply", -5)]
    [InlineData("active", 15)]
    [InlineData("restore", -5)]
    public async Task AbruptExitRecoversOnceFromDisk(string phase, int expected)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            ArgumentList = { typeof(CrashWorker).Assembly.Location, "--interrupt", phase },
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        using var child = Process.Start(start)!;
        try
        {
            string? snapshot = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(expected.ToString(), snapshot);
            Assert.False(child.HasExited);
            Amd.Value = int.Parse(snapshot!);
        }
        finally
        {
            if (!child.HasExited) child.Kill();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }

        var saved = Store.ReadJournal<BoostState>(Journal);
        Assert.Equal(phase != "active", saved.RestorePending);
        if (phase == "apply") Assert.Empty(saved.GpuPower); else Assert.Equal(-5, Assert.Single(saved.GpuPower).Value);
        var restarted = new BoostService(Journal);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        restarted.Changed += () => { if (restarted.Status != BoostStatus.Restoring) done.TrySetResult(); };
        // Une opération interrompue doit être annulée même avec « garder actif ».
        Assert.True(phase == "active" ? restarted.RecoverIfNeeded() : restarted.ResumeIfNeeded());
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(BoostStatus.Off, restarted.Status);
        Assert.Equal(-5, Amd.Value);
        Assert.False(File.Exists(Journal));
        Assert.False(new BoostService(Journal).RecoverIfNeeded());
    }

    [Fact]
    public async Task InterruptedJournalReplacementUsesLastCommittedState()
    {
        var boost = new BoostService(Journal);
        boost.Apply();
        Assert.Equal(BoostStatus.Active, boost.Status);
        string orphan = Journal + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(orphan, "{");
        var restarted = new BoostService(Journal);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        restarted.Changed += () => { if (restarted.Status != BoostStatus.Restoring) done.TrySetResult(); };
        Assert.True(restarted.RecoverIfNeeded());
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(BoostStatus.Off, restarted.Status);
        Assert.Equal(-5, Amd.Value);
        Assert.False(File.Exists(Journal));
        Assert.False(new BoostService(Journal).RecoverIfNeeded());
    }

    static async Task<BoostService> Recover(string journal, BoostStatus expected)
    {
        var boost = new BoostService(journal);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        boost.Changed += () => { if (boost.Status == expected) done.TrySetResult(); };
        Assert.True(boost.ResumeIfNeeded() || boost.RecoverIfNeeded());
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        return boost;
    }

    [Fact]
    public async Task DriverDropsDuringRestoreThenRetryGivesTheExactValueBack()
    {
        CrashWorker.OldJournal(Journal);
        var state = Store.ReadJournal<BoostState>(Journal);
        state.RestorePending = true;
        Store.SaveJournal(Journal, state);
        Amd.DisconnectAfterWrite = true;
        var boost = await Recover(Journal, BoostStatus.Incomplete);
        Assert.True(Store.ReadJournal<BoostState>(Journal).RestorePending);
        Assert.Equal(-5, Assert.Single(Store.ReadJournal<BoostState>(Journal).GpuPower).Value);
        boost.Apply();
        Assert.Equal(BoostStatus.Incomplete, boost.Status);
        Amd.Offline = Amd.DisconnectAfterWrite = false;
        // Une restauration en attente passe avant l'option « garder actif ».
        await Recover(Journal, BoostStatus.Off);
        Assert.Equal(-5, Amd.Value);
        Assert.False(File.Exists(Journal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CardPowerRaisedByAnOlderVersionIsGivenBackAtOnce(bool adaptive)
    {
        CrashWorker.OldJournal(Journal, adaptive);
        var boost = await Recover(Journal, BoostStatus.Active);
        Assert.Equal(-5, Amd.Value);
        Assert.Empty(Store.ReadJournal<BoostState>(Journal).GpuPower);
        boost.Restore();
        Assert.Equal(-5, Amd.Value);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public async Task CardPowerNotGivenBackYetStaysInTheJournal()
    {
        CrashWorker.OldJournal(Journal);
        Amd.Offline = true;
        var boost = await Recover(Journal, BoostStatus.Active);
        Assert.Equal(-5, Assert.Single(Store.ReadJournal<BoostState>(Journal).GpuPower).Value);
        Amd.Offline = false;
        boost.Restore();
        Assert.Equal(-5, Amd.Value);
        Assert.False(File.Exists(Journal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SuperBoostNeverTouchesTheCard(bool adaptive)
    {
        int writes = 0;
        Amd.AfterWrite = _ => writes++;
        App.Settings.Adaptive = adaptive;
        try
        {
            var boost = new BoostService(Journal);
            boost.Apply();
            Assert.Equal(BoostStatus.Active, boost.Status);
            Assert.Empty(Store.ReadJournal<BoostState>(Journal).GpuPower);
            boost.Restore();
            Assert.Equal(BoostStatus.Off, boost.Status);
        }
        finally { App.Settings.Adaptive = false; Amd.AfterWrite = null; }
        Assert.Equal(0, writes);
        Assert.Equal(-5, Amd.Value);
    }

    [Fact]
    public void UnwritableJournalBlocksBoost()
    {
        Directory.CreateDirectory(Journal);
        var boost = new BoostService(Journal);
        boost.Apply();
        Assert.Equal(-5, Amd.Value);
        Assert.Equal(BoostStatus.Off, boost.Status);
        Assert.StartsWith("✗", boost.ResultText);
    }

    [Fact]
    public async Task DamagedJournalIsNeverOverwritten()
    {
        File.WriteAllText(Journal, "{");
        var boost = new BoostService(Journal);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        boost.Changed += () => { if (boost.Status == BoostStatus.Incomplete) done.TrySetResult(); };
        Assert.True(boost.RecoverIfNeeded());
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        boost.Apply();
        Assert.Equal("{", File.ReadAllText(Journal));
        Assert.Equal(-5, Amd.Value);
    }

    [Fact]
    public void FailedSerializationKeepsPreviousJournal()
    {
        Store.SaveJournal(Journal, new { Data = 42 });
        var before = File.ReadAllBytes(Journal);
        Assert.Throws<JournalException>(() => Store.SaveJournal(Journal, new { Data = double.NaN }));
        Assert.Equal(before, File.ReadAllBytes(Journal));
    }

    [Fact]
    public void SameSizeAndDateDifferentProgressIsArchived()
    {
        File.WriteAllText(Save, "level=10");
        var time = File.GetLastWriteTimeUtc(Save);
        var first = SaveBackup.Backup(target, "auto").Version!;
        File.WriteAllText(Save, "level=11");
        File.SetLastWriteTimeUtc(Save, time);
        Assert.Equal(SaveOutcome.Saved, SaveBackup.Backup(target, "auto").Outcome);
        Assert.Equal(2, SaveBackup.Versions(target).Count);
        Assert.Equal(SaveOutcome.Unchanged, SaveBackup.Backup(target, "auto").Outcome);
        Assert.Equal(SaveOutcome.Saved, SaveBackup.Restore(target, first).Outcome);
        Assert.Equal("level=10", File.ReadAllText(Save));
        Assert.Contains(SaveBackup.Versions(target), v => v.Reason == "securite");
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void SettingsCanOnlyReplaceIdenticalProgress(bool changeProgress, int expected)
    {
        string settings = Path.Combine(root, "GameUserSettings.ini");
        SaveFinder.Sources.Add(new(settings, false, ""));
        File.WriteAllText(Save, "A");
        File.WriteAllText(settings, "1");
        var time = File.GetLastWriteTimeUtc(Save);
        Assert.Equal(SaveOutcome.Saved, SaveBackup.Backup(target, "auto").Outcome);
        if (changeProgress) File.WriteAllText(Save, "B");
        File.SetLastWriteTimeUtc(Save, time);
        File.WriteAllText(settings, "2");
        Assert.Equal(SaveOutcome.Saved, SaveBackup.Backup(target, "auto").Outcome);
        Assert.Equal(expected, SaveBackup.Versions(target).Count);
    }

    [Fact]
    public void DamagedArchiveRejectedBeforeWritingGame()
    {
        File.WriteAllText(Save, "old");
        var version = SaveBackup.Backup(target, "manuel").Version!;
        using (var zip = ZipFile.Open(version.File, ZipArchiveMode.Update))
        {
            zip.GetEntry("0/save.dat")!.Delete();
            using var data = zip.CreateEntry("0/save.dat").Open();
            data.Write("bad"u8);
        }
        File.WriteAllText(Save, "new");
        Assert.Equal(SaveOutcome.Failed, SaveBackup.Restore(target, version).Outcome);
        Assert.Equal("new", File.ReadAllText(Save));
    }

    [Fact]
    public void ModProfilesPreservePriorityAndOriginals()
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        string src = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
        string dest = Path.Combine(game, "asset.dat");
        File.WriteAllText(dest, "original");
        var m = new ModManager(new Game("test", game), root);
        m.SaveProfile("Vanilla");
        File.WriteAllText(Path.Combine(src, "asset.dat"), "one");
        var a = m.AddFromFolder(src, "Premier", "");
        File.WriteAllText(Path.Combine(src, "asset.dat"), "two");
        var b = m.AddFromFolder(src, "Second", "");
        Assert.Equal(b, Assert.Single(m.Conflicts([a,b])).Winner);
        Assert.Equal("original", File.ReadAllText(dest));
        m.SetEnabled(a,true);
        m.SetEnabled(b,true);
        m.SaveProfile("Duo");
        Assert.Throws<InvalidOperationException>(() => m.SaveProfile(" duo "));
        m.Move(b,-1);
        Assert.Equal("one", File.ReadAllText(dest));
        m = new ModManager(new Game("test", game), root);
        var duo = m.State.Profiles[1];
        Assert.Equal(duo.Active, m.State.History[0].Active);
        m.ApplyProfile(m.State.History[0]);
        Assert.Equal("two", File.ReadAllText(dest));
        m.ApplyProfile(m.State.History[0]);
        Assert.Equal("one", File.ReadAllText(dest));
        m.ApplyProfile(duo);
        Assert.Equal("two", File.ReadAllText(dest));
        File.WriteAllText(dest, "new");
        var history = m.State.History.ToArray();
        Assert.Throws<IOException>(() => m.Move(m.State.Mods[1], -1));
        Assert.Throws<IOException>(() => m.Remove(m.State.Mods[1]));
        Assert.Throws<IOException>(() => m.SetEnabled(m.State.Mods[1], false));
        Assert.Throws<IOException>(() => m.RestoreOriginal());
        Assert.Equal(history, m.State.History);
        Assert.Throws<IOException>(() => m.ApplyProfile(m.State.Profiles[0]));
        Assert.Equal("new", File.ReadAllText(dest));
        Assert.All(m.State.Mods, mod => Assert.True(mod.Enabled));
        File.WriteAllText(dest, "two");
        m.ApplyProfile(m.State.Profiles[0]);
        Assert.Equal("original", File.ReadAllText(dest));
        Assert.Empty(m.State.Deployed);
        m.Remove(m.State.Mods[0]);
        Assert.Throws<InvalidOperationException>(() => m.ApplyProfile(duo));
        Assert.Equal("original", File.ReadAllText(dest));
        m.DeleteProfile(duo);
        Assert.Single(m.State.Profiles);
    }

    [Fact]
    public void ModHistoryIsBoundedAndRefusesMissingMods()
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        string folder = Directory.CreateDirectory(Path.Combine(root, "src")).FullName;
        File.WriteAllText(Path.Combine(folder, "file.txt"), "test");
        var m = new ModManager(new Game("test", game), root);
        var mod = m.AddFromFolder(folder, "mod", "");
        for (int i = 0; i < 21; i++) m.SetEnabled(mod, !mod.Enabled);
        m.RestoreOriginal();
        m = new ModManager(new Game("test", game), root);
        Assert.Equal(20, m.State.History.Count);
        var snapshot = m.State.History[0];
        m.ApplyProfile(snapshot);
        Assert.Equal("test", File.ReadAllText(Path.Combine(game, "file.txt")));
        m.Remove(m.State.Mods.Single());
        Assert.Throws<InvalidOperationException>(() => m.ApplyProfile(snapshot));
        Assert.Empty(Directory.GetFiles(game));
    }

    [Fact]
    public void ModConflictsRespectWindowsCaseAndTarget()
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        var m = new ModManager(new Game("test", game), root);
        ModEntry Add(string name, string file, string target)
        {
            string dir = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            File.WriteAllText(Path.Combine(dir,file), name);
            return m.AddFromFolder(dir,name,target);
        }
        var a = Add("First","X.bin","data");
        var b = Add("Next","x.BIN","Data");
        var c = Add("Last","x.bin","other");
        var collision = Assert.Single(m.Conflicts([a,b,c]));
        Assert.Equal(b, collision.Winner);
        Assert.Equal(2, collision.Owners.Count);
        Assert.Empty(Directory.GetFiles(game));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ModRestoreCanRetryWithoutDeletingGameFile(bool removeBackup)
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        string folder = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
        string dest = Path.Combine(game, "asset.dat");
        File.WriteAllText(dest, "original");
        File.WriteAllText(Path.Combine(folder, "asset.dat"), "mod");
        var manager = new ModManager(new Game("test", game), root);
        var mod = manager.AddFromFolder(folder, "mod", "");
        manager.SetEnabled(mod, true);
        Assert.Equal("mod", File.ReadAllText(dest));
        if (removeBackup)
        {
            string backup = Path.Combine(root, "test", "backup", "asset.dat");
            File.Delete(backup);
            Assert.Throws<IOException>(() => manager.RestoreOriginal());
            Assert.Equal("mod", File.ReadAllText(dest));
            File.WriteAllText(backup, "original");
        }
        manager.RestoreOriginal();
        Assert.Equal("original", File.ReadAllText(dest));
        Assert.Empty(manager.State.Deployed);
    }

    // État laissé sur le disque par un arrêt pendant File.Copy : journal validé, fichier du jeu à moitié écrit.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TruncatedModFileDoesNotBlockRestore(bool hadOriginal)
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        string folder = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
        string dest = Path.Combine(game, "asset.dat");
        if (hadOriginal) File.WriteAllText(dest, "original");
        File.WriteAllText(Path.Combine(folder, "asset.dat"), "contenu du mod");
        var manager = new ModManager(new Game("test", game), root);
        manager.SetEnabled(manager.AddFromFolder(folder, "mod", ""), true);
        File.WriteAllText(dest, "contenu");
        manager = new ModManager(new Game("test", game), root);
        manager.RestoreOriginal();
        Assert.Equal(hadOriginal, File.Exists(dest));
        if (hadOriginal) Assert.Equal("original", File.ReadAllText(dest));
    }

    [Theory]
    [InlineData("copy", false)]
    [InlineData("copy", true)]
    [InlineData("restore", false)]
    [InlineData("restore", true)]
    public async Task KilledModOperationCanBeFinishedOrRestored(string phase, bool finish)
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        string folder = Directory.CreateDirectory(Path.Combine(root, "source", "neuf", "dossier")).FullName;
        var original = new byte[200_000];
        var modded = new byte[300_000];
        new Random(1).NextBytes(original);
        new Random(2).NextBytes(modded);
        File.WriteAllBytes(Path.Combine(game, "a.pak"), original);
        File.WriteAllBytes(Path.Combine(root, "source", "a.pak"), modded);
        File.WriteAllText(Path.Combine(folder, "b.txt"), "ajout");
        new ModManager(new Game("test", game), root).AddFromFolder(Path.Combine(root, "source"), "mod", "");
        var start = new ProcessStartInfo("dotnet")
        {
            ArgumentList = { typeof(CrashWorker).Assembly.Location, "--mods", phase },
            WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        };
        using var child = Process.Start(start)!;
        try { Assert.Equal("1", await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15))); }
        finally
        {
            if (!child.HasExited) child.Kill();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        Assert.NotEqual(original, File.ReadAllBytes(Path.Combine(game, "a.pak")));

        var manager = new ModManager(new Game("test", game), root);
        Assert.True(manager.State.Interrupted);
        if (finish)
        {
            manager.Resume();
            Assert.Equal(modded, File.ReadAllBytes(Path.Combine(game, "a.pak")));
            Assert.Equal("ajout", File.ReadAllText(Path.Combine(game, "neuf", "dossier", "b.txt")));
            Assert.False(new ModManager(new Game("test", game), root).State.Interrupted);
        }
        manager.RestoreOriginal();
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(game, "a.pak")));
        Assert.Equal(["a.pak"], Directory.EnumerateFileSystemEntries(game).Select(Path.GetFileName));
        Assert.Equal(0, manager.BackupCount);
        Assert.False(new ModManager(new Game("test", game), root).State.Interrupted);
    }

    [Theory]
    [InlineData(0, 0, true)]          // copie complète
    [InlineData(5_000, 0, true)]      // fin manquante
    [InlineData(0, 1_024, true)]      // blocs jamais écrits après une coupure de courant
    [InlineData(0, -1, false)]        // un octet changé
    [InlineData(-1, 0, false)]        // fichier allongé
    public void OnlyInterruptedCopiesAreRecognized(int missing, int holes, bool expected)
    {
        var bytes = new byte[150_000];
        new Random(3).NextBytes(bytes);
        string source = Path.Combine(root, "source.bin");
        File.WriteAllBytes(source, bytes);
        byte[] copy = missing < 0 ? [.. bytes, 1] : bytes[..^missing];
        if (holes > 0) Array.Clear(copy, 70_144, holes);
        if (holes < 0) copy[100_000] ^= 0xFF;
        using var stream = new MemoryStream(copy);
        Assert.Equal(expected, Recovery.IsCopyOf(stream, source));
    }

    [Fact]
    public void ExistingJournalBlocksFreshActivation()
    {
        File.WriteAllText(Journal, "prior");
        var boost = new BoostService(Journal);
        boost.Apply();
        Assert.Equal(BoostStatus.Incomplete, boost.Status);
        Assert.Equal(-5, Amd.Value);
        Assert.Equal("prior", File.ReadAllText(Journal));
    }

    [Fact]
    public void BlockedModsJournalLeavesOriginalUntouched()
    {
        string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        string folder = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
        string dest = Path.Combine(game, "asset.dat");
        File.WriteAllText(dest, "original");
        File.WriteAllText(Path.Combine(folder, "asset.dat"), "mod");
        var manager = new ModManager(new Game("test", game), root);
        var mod = manager.AddFromFolder(folder, "mod", "");
        string path = Path.Combine(root, "test", "mods.json");
        File.Delete(path);
        Directory.CreateDirectory(path);
        Assert.Throws<JournalException>(() => manager.SetEnabled(mod, true));
        Assert.False(mod.Enabled);
        Assert.Equal("original", File.ReadAllText(dest));
    }

    [Fact]
    public void IncompleteScanDoesNotCreatePartialArchive()
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
        File.WriteAllText(Path.Combine(folder, "active.dat"), "ok");
        string nested = folder;
        for (int i = 0; i < 14; i++) nested = Directory.CreateDirectory(Path.Combine(nested, "d")).FullName;
        SaveFinder.Sources = [new(folder, true, "")];
        Assert.Equal(SaveOutcome.Failed, SaveBackup.Backup(target, "auto").Outcome);
        Assert.Empty(SaveBackup.Versions(target));
    }

    [Fact]
    public void RestoreCancelledIfSafetyBackupExceedsLimit()
    {
        File.WriteAllText(Save, "old");
        var version = SaveBackup.Backup(target, "manuel").Version!;
        using (var file = File.Create(Save)) file.SetLength(11 * 1024 * 1024);
        Assert.Equal(SaveOutcome.Failed, SaveBackup.Restore(target, version).Outcome);
        Assert.Equal(11 * 1024 * 1024, new FileInfo(Save).Length);
    }
}
