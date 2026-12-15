using Sample = AstraHub.Services.SmartCap.Sample;

namespace AstraHub.Services;

/// <summary>
/// Réglage de Radeon Chill sur la latence totale, scène par scène (sans effet de bord : testé sur banc).
/// Latence totale = latence mesurée (de l'image à l'écran) + attente moyenne d'une action avant la prochaine image rendue
/// (une demi-image rendue). Une limite qui retire la file d'attente de la carte la fait baisser ; une limite qui coûte des
/// images la fait monter. Le meilleur réglage est donc celui qui donne la plus petite latence totale, sans seuil arbitraire.
/// <list type="bullet">
/// <item>Carte pas saturée : aucune limite (Anti-Lag), il n'y a pas de file à retirer.</item>
/// <item>Carte saturée, FPS stables : latence totale de départ mesurée, puis essais de Chill autour des FPS (3 % au-dessus,
/// puis dans le sens qui gagne), 6 s chacun. Le meilleur est gardé s'il gagne au moins 0,3 ms, sinon retour à Anti-Lag.</item>
/// <item>Limite gardée : retirée et recherchée de nouveau quand la scène change (file revenue, marge retrouvée, FPS qui
/// tombent).</item>
/// </list>
/// Avec la génération d'images, Chill compte d'abord les images rendues (Diablo IV, FSR) ; si les FPS tombent à la moitié,
/// il compte toutes les images et le rapport passe à 1.
/// </summary>
public sealed class ChillTuner
{
    /// <summary>Charge à partir de laquelle la carte est saturée.</summary>
    public const double Busy = 95;
    /// <summary>Gain minimum de latence totale pour garder une limite (en dessous : bruit de mesure).</summary>
    public const double Margin = 0.3;
    /// <summary>
    /// Images perdues au plus avec une limite (3 %, l'écart de mesure d'une scène stable) : au-delà, le réglage est écarté,
    /// quel que soit le gain de latence. Le but : le moins de ms possible sans perdre de FPS.
    /// </summary>
    public const double MaxLoss = 0.03;
    /// <summary>Par essai : secondes ignorées (le pilote et la carte s'adaptent), puis secondes mesurées.</summary>
    public const int Settle = 2, Window = 4;
    /// <summary>Écart de FPS qui fait une autre scène ; une scène où rien n'a gagné n'est pas réessayée pendant <see cref="Forget"/> s.</summary>
    public const double Scene = 0.10;
    public const int Forget = 300;
    /// <summary>Après des essais sans gain : pas de nouvelle recherche pendant ce temps (s).</summary>
    public const int Quiet = 20;
    /// <summary>Recherches sans aucun effet de Chill avant d'abandonner pour la partie (profil du jeu dans AMD Software).</summary>
    public const int NoEffectMax = 2;

    public enum Phase { Watch, Probe, Hold, Off }

    /// <summary>Un réglage mesuré : limite en images affichées (0 : aucune), FPS, latence, latence totale, charge.</summary>
    public readonly record struct Trial(int Cap, int Ratio, double Fps, double Latency, double Total, double Load, double Jitter);

    private readonly int _floor, _upper, _frames;
    private readonly List<Sample> _s = new();
    private readonly List<Trial> _trials = new();
    private readonly List<(double Fps, int At)> _tried = new();
    private int _t, _quietUntil, _noEffect, _dir;
    private double _mult;
    private Trial _base, _held;

    /// <param name="floor">Limite la plus basse (images affichées).</param>
    /// <param name="upper">Limite la plus haute (sous la fréquence de l'écran).</param>
    /// <param name="frames">Images affichées par image rendue (2 avec la génération d'images, sinon 1).</param>
    /// <param name="learned">Rapport déjà connu pour Chill (0 : inconnu).</param>
    public ChillTuner(int floor, int upper, int frames, int learned = 0)
    {
        _floor = floor;
        _upper = Math.Max(floor, upper);
        _frames = Math.Max(1, frames);
        Ratio = learned > 0 ? learned : _frames;
    }

    public Phase State { get; private set; } = Phase.Watch;
    /// <summary>Limite voulue en images affichées (null : aucune, Anti-Lag).</summary>
    public int? Cap { get; private set; }
    /// <summary>Images affichées par image comptée par Chill.</summary>
    public int Ratio { get; private set; }
    /// <summary>Rapport vérifié (0 : pas encore).</summary>
    public int Learned { get; private set; }
    /// <summary>Dernière décision, en clair (pour le journal) ; change à chaque décision.</summary>
    public string Note { get; private set; } = "";
    /// <summary>État lisible pour l'interface.</summary>
    public string Status { get; private set; } = "";
    public Trial Base => _base;
    public Trial Held => _held;

    /// <summary>Latence totale : latence mesurée + une demi-image rendue (attente moyenne d'une action).</summary>
    public static double Total(double fps, double latency, int frames) => latency + 500.0 * Math.Max(1, frames) / Math.Max(1, fps);

    /// <summary>Un relevé d'une seconde, jeu au premier plan. Met à jour <see cref="Cap"/> et <see cref="Ratio"/>.</summary>
    public void Feed(Sample x)
    {
        _t++;
        _s.Add(x);
        if (_s.Count > 20) _s.RemoveAt(0);
        switch (State)
        {
            case Phase.Watch: Watch(); break;
            case Phase.Probe: Probe(); break;
            case Phase.Hold: Hold(); break;
        }
    }

    private void Watch()
    {
        if (_s.Count < 3) return;
        var last = Last(3);
        double fps = Median(last.Select(v => v.Fps)), lat = Median(last.Select(v => v.Latency).Where(v => v > 0));
        bool busy = last.All(v => v.Gpu >= Busy), steady = last.Max(v => v.Fps) <= last.Min(v => v.Fps) * 1.06;
        if (!busy) { Status = "Chill : la carte a de la marge, Anti-Lag gardé (pas de file d'attente)"; return; }
        if (!steady || _t < _quietUntil) return;
        if (!(lat > 0)) { Status = "Chill : latence non mesurée par Windows dans ce jeu, Anti-Lag gardé"; return; }
        _tried.RemoveAll(s => _t - s.At > Forget);
        if (_tried.Any(s => Math.Abs(fps / s.Fps - 1) < Scene)) { Status = "Chill : déjà essayé dans cette scène sans gain, Anti-Lag gardé"; return; }
        if (fps * 1.03 < _floor) { Status = "Chill : FPS trop bas pour une limite, Anti-Lag gardé"; return; }
        _base = new Trial(0, 0, fps, lat, Total(fps, lat, _frames), Median(last.Select(v => v.Load)), Median(_s.Select(v => v.Jitter)));
        _trials.Clear();
        _mult = 1.03;
        _dir = 0;
        Try();
    }

    private void Try()
    {
        int cap = (int)Math.Clamp(Math.Ceiling(_base.Fps * _mult - 1e-9), _floor, _upper);
        State = Phase.Probe;
        Cap = cap;
        _s.Clear();
        Status = $"Chill : réglage en cours, essai à {cap} FPS";
    }

    private void Probe()
    {
        int cap = Cap!.Value;
        var after = _s.Skip(Settle).ToList();
        // Chill compte toutes les images : la limite donnée en images rendues coupe les FPS en deux.
        if (Ratio > 1 && after.Count >= 2 && after.All(v => v.Fps <= cap / (double)Ratio * 1.15))
        {
            Ratio = 1;
            Learned = 1;
            Try();
            return;
        }
        if (after.Count < Window) return;
        double fps = Median(after.Select(v => v.Fps)), lat = Median(after.Select(v => v.Latency).Where(v => v > 0));
        double gpu = Median(after.Select(v => v.Gpu)), jitter = Median(after.Select(v => v.Jitter));
        // Aucun effet : la carte reste saturée aux mêmes FPS sous une limite à peine au-dessus, et la latence ne baisse pas.
        // Chill est ignoré (profil du jeu dans AMD Software) ou compte autrement. Si la latence baisse, Chill agit : c'est un essai normal.
        if (gpu >= 97 && fps >= _base.Fps * 0.98 && cap <= _base.Fps * 1.04 && !(lat < _base.Latency * 0.9))
        {
            if (Ratio == 1 && _frames > 1 && Learned == 0) { Ratio = _frames; Try(); return; }
            _noEffect++;
            Release(true, $"Chill sans effet à {cap} FPS (carte toujours saturée à {fps:0} FPS)");
            if (_noEffect >= NoEffectMax)
            {
                State = Phase.Off;
                Status = "Chill n'a aucun effet dans ce jeu : son profil AMD Software impose ses propres réglages. Anti-Lag gardé.";
            }
            return;
        }
        // Cadence abîmée par la limite (images générées qui saccadent) : réglage écarté.
        bool jerky = _frames > 1 && jitter > _base.Jitter * 1.5 && jitter > _base.Jitter + 0.15;
        // Trop d'images perdues (plus de 3 %) : écarté même si la latence baisse, des FPS en moins ne valent pas une fraction de ms.
        // Les images au-delà de ce que l'écran affiche ne comptent pas.
        bool costly = Costly(fps);
        double total = jerky || costly || !(lat > 0) ? double.PositiveInfinity : Total(fps, lat, _frames);
        var trial = new Trial(cap, Ratio, fps, lat, total, Median(after.Select(v => v.Load)), jitter);
        _trials.Add(trial);
        Learned = Ratio;
        // Sens de recherche : au-dessus si la limite a coûté des images ou n'a rien gagné, en dessous sinon.
        bool better = _trials.Count == 1 || total < _trials[^2].Total;
        if (_trials.Count == 1) _dir = fps < _base.Fps * 0.97 || total >= _base.Total ? 1 : -1;
        if (_trials.Count < 3 && better)
        {
            double next = _mult * (_dir > 0 ? 1.04 : 0.97);
            int nextCap = (int)Math.Clamp(Math.Ceiling(_base.Fps * next - 1e-9), _floor, _upper);
            if (next is >= 0.88 and <= 1.16 && nextCap != cap && _trials.All(v => v.Cap != nextCap))
            {
                _mult = next;
                Try();
                return;
            }
        }
        var best = _trials.MinBy(v => v.Total);
        string tried = string.Join(" · ", _trials.Select(v => $"{v.Cap} FPS → {(double.IsInfinity(v.Total) ? (Costly(v.Fps) ? "trop d'images perdues" : "cadence abîmée") : $"{v.Total:0.0} ms")} ({v.Fps:0} FPS)"));
        if (best.Total <= _base.Total - Margin)
        {
            _held = best;
            Cap = best.Cap;
            Ratio = best.Ratio;
            State = Phase.Hold;
            _s.Clear();
            Note = $"carte saturée à {_base.Fps:0} FPS, latence totale {_base.Total:0.0} ms ({_base.Latency:0.0} mesurée) ; essais : {tried} ; "
                + $"gardé {best.Cap} FPS : {best.Total:0.0} ms ({best.Latency:0.0} mesurée), {best.Fps:0} FPS.";
            Status = $"Chill à {best.Cap} FPS : latence totale {best.Total:0.0} ms au lieu de {_base.Total:0.0}, {best.Fps:0} FPS au lieu de {_base.Fps:0}";
        }
        else Release(true, $"carte saturée à {_base.Fps:0} FPS, latence totale {_base.Total:0.0} ms ; essais : {tried} ; aucun ne gagne, Anti-Lag gardé.");
    }

    private bool Costly(double fps) => fps < Math.Min(_base.Fps, _upper) * (1 - MaxLoss);

    private void Hold()
    {
        int cap = Cap!.Value;
        if (_s.Count < 3) return;
        var last = Last(3);
        double fps = Median(last.Select(v => v.Fps));
        // Génération d'images coupée en jeu : les FPS tombent à la moitié de la limite.
        if (Ratio > 1 && last.All(v => v.Fps <= cap * 0.55)) { Learned = 0; Ratio = _frames; Release(false, $"FPS tombés à la moitié de {cap} (génération d'images coupée ?), nouvelle recherche."); return; }
        // Scène plus lourde : la carte sature sous la limite, la file revient.
        if (last.All(v => v.Gpu >= Busy) && fps < cap * 0.95) { Release(false, $"scène plus lourde ({fps:0} FPS sous {cap}, carte saturée), nouvelle recherche."); return; }
        if (_s.Count < 5) return;
        var last5 = Last(5);
        double fps5 = Median(last5.Select(v => v.Fps));
        // FPS qui tombent sans que la carte sature : processeur, ou Chill qui ralentit plus que prévu.
        if (fps5 < _held.Fps * 0.93 && last5.All(v => v.Load < Busy)) { Release(false, $"FPS tombés à {fps5:0} sous la limite de {cap} sans carte saturée, nouvelle mesure."); return; }
        // Scène plus légère : FPS collés à la limite et carte nettement moins chargée qu'à l'essai.
        if (last5.All(v => v.Fps >= cap * 0.97) && Median(last5.Select(v => v.Load)) < _held.Load - 12) { Release(false, $"scène plus légère (carte à {Median(last5.Select(v => v.Load)):0} % sous {cap} FPS), nouvelle recherche."); return; }
        if (_frames > 1 && _s.Count >= 8)
        {
            double jitter = Median(_s.Skip(_s.Count - 8).Select(v => v.Jitter));
            if (jitter > _base.Jitter * 1.5 && jitter > _base.Jitter + 0.15) Release(true, $"cadence irrégulière sous {cap} FPS ({jitter:0.00} contre {_base.Jitter:0.00}), Anti-Lag remis.");
        }
    }

    private void Release(bool tried, string why)
    {
        if (tried) { _tried.Add((_base.Fps, _t)); _quietUntil = _t + Quiet; }
        Cap = null;
        State = Phase.Watch;
        _s.Clear();
        Note = why;
        Status = tried ? "Chill : aucun réglage ne gagne dans cette scène, Anti-Lag gardé" : "Chill : la scène change, nouvelle mesure";
    }

    private List<Sample> Last(int n) => _s.Skip(Math.Max(0, _s.Count - n)).ToList();

    private static double Median(IEnumerable<double> values)
    {
        var s = values.OrderBy(x => x).ToList();
        return s.Count == 0 ? double.NaN : s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }
}
