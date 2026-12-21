using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using AstraHub.Models;
using AstraHub.Services;

// Test explicite réservé à une installation de confiance de RimWorld 1.6 sans mods locaux.
// Les deux mods XML et le lecteur de définitions ne vivent que dans la copie.
internal static class RimWorldChecks
{
    internal static void Verify(string installation)
    {
        string source = Path.GetFullPath(installation);
        if (!File.ReadAllText(Path.Combine(source,"Version.txt")).StartsWith("1.6.") ||
            Directory.GetDirectories(Path.Combine(source,"Mods")).Length != 0)
            throw new InvalidOperationException("Installation RimWorld 1.6 sans mods locaux requise.");
        var temp = Directory.CreateTempSubdirectory("AstraRim-");
        string root = temp.FullName;
        string copy = Path.Combine(root,"game");
        string profile = Path.Combine(root,"profile");
        string managed = Path.Combine(copy,"RimWorldWin64_Data","Managed");
        string config = Directory.CreateDirectory(Path.Combine(profile,"Config")).FullName;
        static string Hash(string path)
        {
            using var f = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(f));
        }
        try
        {
            var files = Directory.EnumerateFiles(source,"*",new EnumerationOptions {
                RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint
            }).ToDictionary(f => Path.GetRelativePath(source,f),Hash);
            foreach (var rel in files.Keys)
            {
                string dest = Path.Combine(copy,rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(Path.Combine(source,rel),dest);
            }
            var manager = new ModManager(new Game { Id = "rim-test", InstallDir = copy },root);
            string Pack(string id)
            {
                string pack = Path.Combine(root,id);
                Directory.CreateDirectory(Path.Combine(pack,"About"));
                File.WriteAllText(Path.Combine(pack,"About","About.xml"),
                    $"<ModMetaData><name>Astra {id}</name><author>AstraHub</author><packageId>astra.{id}</packageId><supportedVersions><li>1.6</li></supportedVersions><description>Local test</description></ModMetaData>");
                return pack;
            }
            ModEntry Weight(string item, string mass)
            {
                string pack = Pack(item);
                Directory.CreateDirectory(Path.Combine(pack,"Patches"));
                File.WriteAllText(Path.Combine(pack,"Patches","Weight.xml"),
                    $"<Patch><Operation Class=\"PatchOperationReplace\"><xpath>Defs/ThingDef[defName=\"{item}\"]/statBases/Mass</xpath><value><Mass>{mass}</Mass></value></Operation></Patch>");
                return manager.AddFromFolder(pack,item,Path.Combine("Mods",item));
            }
            var steel = Weight("Steel","0.25");
            var wood = Weight("WoodLog","0.2");
            var probe = Pack("reader");
            string assemblies = Directory.CreateDirectory(Path.Combine(probe,"Assemblies")).FullName;
            string cs = Path.Combine(root,"Reader.cs");
            File.WriteAllText(cs,"""
                using System.Linq;
                using Verse;
                [StaticConstructorOnStartup]
                public static class AstraReader {
                    static float Mass(string name) {
                        return DefDatabase<ThingDef>.GetNamed(name).statBases.Single(s => s.stat.defName == "Mass").value;
                    }
                    static AstraReader() {
                        UnityEngine.Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "ASTRA_MASS {0} {1}",Mass("Steel"),Mass("WoodLog")));
                        UnityEngine.Application.Quit();
                    }
                }
                """);
            var compiler = Hidden(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "Microsoft.NET","Framework64","v4.0.30319","csc.exe"),root);
            compiler.RedirectStandardOutput = true;
            compiler.ArgumentList.Add("/noconfig");
            compiler.ArgumentList.Add("/nostdlib+");
            compiler.ArgumentList.Add("/target:library");
            compiler.ArgumentList.Add("/out:" + Path.Combine(assemblies,"Reader.dll"));
            foreach (string reference in new[]{"mscorlib","System","System.Core","netstandard","Assembly-CSharp","UnityEngine.CoreModule"})
                compiler.ArgumentList.Add("/reference:" + Path.Combine(managed,reference+".dll"));
            compiler.ArgumentList.Add(cs);
            Run(compiler);
            var reader = manager.AddFromFolder(probe,"Reader",Path.Combine("Mods","Reader"));
            manager.SetEnabled(reader,true);
            manager.SaveProfile("Base");
            manager.SetEnabled(steel,true);
            manager.SetEnabled(wood,true);

            void Check(bool enabled)
            {
                string extra = enabled ? "<li>astra.steel</li><li>astra.woodlog</li>" : "";
                string version = File.ReadAllText(Path.Combine(copy,"Version.txt")).Split(' ')[0];
                File.WriteAllText(Path.Combine(config,"ModsConfig.xml"),
                    $"<ModsConfigData><version>{version}</version><activeMods><li>ludeon.rimworld</li>{extra}<li>astra.reader</li></activeMods><knownExpansions><li>ludeon.rimworld.royalty</li><li>ludeon.rimworld.ideology</li><li>ludeon.rimworld.biotech</li><li>ludeon.rimworld.anomaly</li><li>ludeon.rimworld.odyssey</li></knownExpansions></ModsConfigData>");
                string log = Path.Combine(root,enabled ? "mods.log" : "base.log");
                var start = Hidden(Path.Combine(copy,"RimWorldWin64.exe"),copy);
                foreach (string arg in new[]{"-batchmode","-nosound","-noSteam","-savedatafolder="+profile,"-logFile",log})
                    start.ArgumentList.Add(arg);
                try { Run(start); }
                finally
                {
                    if (File.Exists(log))
                    {
                        var lines = File.ReadAllLines(log);
                        foreach (var line in lines.Where(s => s.StartsWith("ASTRA_MASS"))) Console.WriteLine(line);
                        int error = Array.FindIndex(lines,s => s.Contains("Exception") || s.Contains("Error") || s.Contains("Failed"));
                        if (error >= 0) Console.WriteLine(string.Join(Environment.NewLine,lines.Skip(error).Take(5)));
                    }
                }
                if (File.ReadLines(log).Any(s => s.Contains("Exception"))) throw new Exception("Erreur du moteur de jeu");
                if (!File.ReadAllLines(log).Contains(enabled ? "ASTRA_MASS 0.25 0.2" : "ASTRA_MASS 0.5 0.4"))
                    throw new Exception("Valeurs en jeu incorrectes");
            }
            Check(true);
            manager.ApplyProfile(manager.State.Profiles.Single());
            Check(false);
            manager.RestoreOriginal();
            if (files.Any(kv => Hash(Path.Combine(source,kv.Key)) != kv.Value || Hash(Path.Combine(copy,kv.Key)) != kv.Value) ||
                Directory.GetDirectories(Path.Combine(copy,"Mods")).Length > 0) throw new Exception("Écart après restauration");
            Console.WriteLine($"RimWorld : deux démarrages, deux mods et {files.Count} fichiers contrôlés.");
        }
        finally { temp.Delete(true); }
    }

    private static ProcessStartInfo Hidden(string exe,string dir) =>
        new(exe) { WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };

    private static void Run(ProcessStartInfo start)
    {
        using var child = Process.Start(start) ?? throw new Exception("Démarrage impossible");
        var output = start.RedirectStandardOutput ? child.StandardOutput.ReadToEndAsync() : null;
        if (!child.WaitForExit(90000))
        {
            child.Kill();
            child.WaitForExit();
            throw new TimeoutException("Délai de la copie de test dépassé.");
        }
        if (output != null) Console.WriteLine(output.GetAwaiter().GetResult());
        if (child.ExitCode != 0) throw new Exception("Code de sortie " + child.ExitCode);
    }
}
