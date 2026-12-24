using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Pendant une partie : vitesse de la vue et état réel de Radeon Boost pour ce jeu, lu dans le pilote (jamais écrit ici).
/// Sans carte AMD qui sait faire Radeon Boost, rien n'est écouté.
/// </summary>
internal sealed class MotionProbe : IDisposable
{
    private MoveWatch? _watch;
    private bool _useless;
    private long _next, _nextProfile;
    private int _pid;
    private Dictionary<string, string> _profile = new();

    /// <summary>Boost actif ; null : inconnu, ou Radeon Chill actif (il change lui aussi les images quand on bouge).</summary>
    public bool? Boost { get; private set; }
    /// <summary>L'état du pilote vient de changer.</summary>
    public bool Changed { get; private set; }

    /// <param name="pid">Jeu mesuré ; 0 : pas encore trouvé.</param>
    public List<MotionGain.Slot> Take(int pid)
    {
        Changed = false;
        if (_useless) return [];
        if (ClickTester.Running) { Stop(); return []; }   // le test au clic a besoin de l'écoute de la souris
        long now = Environment.TickCount64;
        if (now >= _next || pid != _pid)
        {
            _next = now + 5000;
            var boost = Amd.Read(AmdSetting.RadeonBoost);
            if (boost.Count == 0) { _useless = true; Stop(); return []; }
            if (now >= _nextProfile || pid != _pid)
            {
                _nextProfile = now + 60000;
                _profile = pid > 0 && ProcessUtil.GetPath(pid) is { } exe ? AmdGameProfile.Settings(exe) : new();
            }
            _pid = pid;
            var cards = Amd.GameGpuKeys().Select(k => int.TryParse(k[(k.IndexOf(':') + 1)..], out int n) ? n : -1).ToHashSet();
            bool? state = State(boost.Any(v => v.Value != 0), Amd.Read(AmdSetting.Chill).Any(v => v.Value != 0), _profile, cards);
            Changed = state != Boost;
            Boost = state;
        }
        _watch ??= new MoveWatch();
        if (_watch.Error.Length == 0) return _watch.Take();
        Log.Info($"Mouvement de la vue : {_watch.Error}.");
        _useless = true;
        Stop();
        return [];
    }

    /// <summary>Le profil AMD Software du jeu passe avant le réglage général. Chill actif : mesure impossible (null).</summary>
    internal static bool? State(bool boost, bool chill, IReadOnlyDictionary<string, string> profile, IReadOnlyCollection<int> cards)
    {
        bool Of(string name, bool general) => AmdGameProfile.Values(profile.GetValueOrDefault(name), cards) is { Count: > 0 } own ? own.Any(v => v != 0) : general;
        return Of("Chil_PFEnable", chill) ? null : Of("Bst_PFEnable", boost);
    }

    private void Stop() { _watch?.Dispose(); _watch = null; }
    public void Dispose() => Stop();
}
