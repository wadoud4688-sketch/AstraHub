using AstraHub.Core;
using AstraHub.Services;
using Microsoft.Win32;
using Xunit;

public sealed class WindowsRecoveryTests
{
    [WindowsFact]
    public async Task RecoverWindowsRegistryFromPersistedJournal()
    {
        string key = @"Software\AstraHubChecks-" + Guid.NewGuid().ToString("N");
        string dir = Directory.CreateTempSubdirectory("astra-hkcu-").FullName;
        string path = Path.Combine(dir, "boost.json");
        Log.Redirect = Path.Combine(dir, "diagnostic.log");
        using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        try
        {
            RegBackup.Write(new("HKCU", key, "Existing", 23));
            var alreadyRestored = RegBackup.Capture("HKCU", key, "Partial");
            Store.SaveJournal(path, new BoostState
            {
                AppliedAt = DateTime.Now,
                RestorePending = true,
                Registry = [RegBackup.Capture("HKCU", key, "Existing"), RegBackup.Capture("HKCU", key, "New"), alreadyRestored]
            });
            RegBackup.Write(new("HKCU", key, "Existing", "99"));
            RegBackup.Write(new("HKCU", key, "New", "temp"));
            RegBackup.Write(new("HKCU", key, "Partial", "temp"));
            // Interruption après la première suppression, avant la mise à jour du journal.
            alreadyRestored.Restore();
            Assert.False(RegBackup.Capture("HKCU", key, "Partial").Existed);
            var service = new BoostService(path);
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            service.Changed += () => { if (service.Status != BoostStatus.Restoring) done.TrySetResult(); };
            Assert.True(service.RecoverIfNeeded());
            await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(BoostStatus.Off, service.Status);
            using var restored = root.OpenSubKey(key);
            Assert.NotNull(restored);
            Assert.Equal(23, restored.GetValue("Existing"));
            Assert.Equal(RegistryValueKind.DWord, restored.GetValueKind("Existing"));
            Assert.Null(restored.GetValue("New"));
            Assert.Null(restored.GetValue("Partial"));
            Assert.False(File.Exists(path));
            Assert.False(new BoostService(path).RecoverIfNeeded());
        }
        finally
        {
            global::AstraHub.Tests.TestLog.Redirect();
            root.DeleteSubKeyTree(key, false);
            Directory.Delete(dir, true);
        }
    }
}

public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Nécessite le registre Windows";
    }
}
