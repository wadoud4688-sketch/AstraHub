using Microsoft.Win32;

namespace AstraHub.Core;

/// <summary>Valeur de registre à appliquer (DWORD ou chaîne, ou <see cref="RegDelete.Value"/> pour la supprimer).</summary>
public record RegValue(string Hive, string Key, string Name, object Value);

/// <summary>Marque « supprimer cette valeur » (la sauvegarde permet de la remettre).</summary>
public sealed class RegDelete
{
    public static readonly RegDelete Value = new();
    private RegDelete() { }
}

/// <summary>Sauvegarde d'une valeur de registre avant modification, pour restauration exacte.</summary>
public class RegBackup
{
    public string Hive { get; set; } = "HKCU";
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public bool KeyExisted { get; set; }
    public bool Existed { get; set; }
    public RegistryValueKind Kind { get; set; }
    public string? Data { get; set; }

    private static RegistryKey Base(string hive) => RegistryKey.OpenBaseKey(
        hive == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);

    /// <summary>Capture l'état actuel d'une valeur.</summary>
    public static RegBackup Capture(string hive, string key, string name)
    {
        var b = new RegBackup { Hive = hive, Key = key, Name = name };
        using var root = Base(hive);
        using var k = root.OpenSubKey(key, false);
        if (k == null) return b;
        b.KeyExisted = true;
        object? v = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (v == null) return b;
        b.Existed = true;
        b.Kind = k.GetValueKind(name);
        b.Data = b.Kind switch
        {
            RegistryValueKind.Binary => Convert.ToBase64String((byte[])v),
            RegistryValueKind.MultiString => string.Join("\n", (string[])v),
            _ => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)
        };
        return b;
    }

    /// <summary>Sauvegarde puis écrit la valeur. Retourne la sauvegarde (à conserver pour restaurer).</summary>
    public static RegBackup Apply(RegValue value)
    {
        var backup = Capture(value.Hive, value.Key, value.Name);
        Write(value);
        return backup;
    }

    public static void Write(RegValue value)
    {
        using var root = Base(value.Hive);
        if (value.Value is RegDelete)
        {
            using var existing = root.OpenSubKey(value.Key, true);
            existing?.DeleteValue(value.Name, false);
            return;
        }
        using var k = root.CreateSubKey(value.Key, true);
        if (value.Value is int i) k.SetValue(value.Name, i, RegistryValueKind.DWord);
        else k.SetValue(value.Name, value.Value.ToString() ?? "", RegistryValueKind.String);
    }

    /// <summary>Remet la valeur exactement comme avant (ou la supprime si elle n'existait pas).</summary>
    public void Restore()
    {
        using var root = Base(Hive);
        if (Existed)
        {
            using var k = root.CreateSubKey(Key, true);
            object data = Kind switch
            {
                RegistryValueKind.DWord => unchecked((int)long.Parse(Data ?? "0")),
                RegistryValueKind.QWord => long.Parse(Data ?? "0"),
                RegistryValueKind.Binary => Convert.FromBase64String(Data ?? ""),
                RegistryValueKind.MultiString => (Data ?? "").Split('\n'),
                _ => Data ?? ""
            };
            k.SetValue(Name, data, Kind == RegistryValueKind.Unknown || Kind == RegistryValueKind.None ? RegistryValueKind.String : Kind);
            return;
        }

        using (var k = root.OpenSubKey(Key, true))
            k?.DeleteValue(Name, false);

        // Si la clé a été créée par AstraHub et qu'elle est vide, on la retire aussi.
        if (!KeyExisted)
        {
            string current = Key;
            for (int depth = 0; depth < 3 && current.Contains('\\'); depth++)
            {
                using (var k = root.OpenSubKey(current, false))
                {
                    if (k == null || k.ValueCount > 0 || k.SubKeyCount > 0) break;
                }
                try { root.DeleteSubKey(current, false); } catch { break; }
                current = current[..current.LastIndexOf('\\')];
            }
        }
    }
}

/// <summary>Jeux de réglages registre persistants (activables / restaurables), utilisés par la rubrique Sécurité.</summary>
public static class RegTweaks
{
    private static readonly object Gate = new();

    private static Dictionary<string, List<RegBackup>> LoadState() =>
        Store.Load<Dictionary<string, List<RegBackup>>>(AppPaths.TweaksState);

    public static bool IsApplied(string setId)
    {
        lock (Gate) return LoadState().ContainsKey(setId);
    }

    public static void Apply(string setId, IEnumerable<RegValue> values)
    {
        lock (Gate)
        {
            var state = LoadState();
            bool first = !state.ContainsKey(setId);
            var backups = first ? new List<RegBackup>() : state[setId];
            foreach (var v in values)
            {
                if (first || !backups.Any(b => b.Hive == v.Hive && b.Key == v.Key && b.Name == v.Name))
                    backups.Add(RegBackup.Capture(v.Hive, v.Key, v.Name));
                // La sauvegarde est enregistrée AVANT l'écriture : un plantage ne perd jamais l'original.
                state[setId] = backups;
                if (!Store.Save(AppPaths.TweaksState, state))
                    throw new InvalidOperationException("valeurs d'origine impossibles à enregistrer : rien n'a été modifié de plus.");
                RegBackup.Write(v);
            }
        }
    }

    public static void Restore(string setId)
    {
        lock (Gate)
        {
            var state = LoadState();
            if (!state.TryGetValue(setId, out var backups)) return;
            var failed = new List<RegBackup>();
            foreach (var b in Enumerable.Reverse(backups))
            {
                try { b.Restore(); } catch (Exception e) { failed.Insert(0, b); Log.Error($"Restauration {b.Key}\\{b.Name}", e); }
            }
            // Valeurs refusées par Windows : leur original est gardé, pour un nouvel essai (le réglage reste affiché actif).
            if (failed.Count > 0) state[setId] = failed; else state.Remove(setId);
            Store.Save(AppPaths.TweaksState, state);
            if (failed.Count > 0)
                throw new InvalidOperationException(Fmt.Agree(failed.Count, $"{failed.Count} valeur(s) du registre refusée(s) par Windows : originaux gardés, réessayez plus tard."));
        }
    }
}
