using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Ce que le Super Boost adaptatif a mesuré, jeu par jeu (boost_memoire.json) : un réglage qui a fait ses preuves s'applique
/// dès le début de la partie suivante, un réglage sans effet n'est pas réessayé à chaque fois, et un essai coupé par la fin
/// de la partie reprend où il en était. Un nouveau pilote graphique, ou le temps qui passe, remet tout en question.
/// </summary>
internal sealed class BoostMemory(string path)
{
    public sealed class Line
    {
        public string Action { get; set; } = "";
        public string Answer { get; set; } = "";
        public bool OnLow { get; set; }
        public DateTime At { get; set; }
        public List<double> Fps { get; set; } = new();
        public List<double> Low { get; set; } = new();
    }

    public sealed class Entry
    {
        public string Name { get; set; } = "";
        /// <summary>Carte et pilote au moment des mesures.</summary>
        public string Context { get; set; } = "";
        public DateTime At { get; set; }
        /// <summary>Ce qui limitait le jeu.</summary>
        public string Limit { get; set; } = "";
        public List<Line> Lines { get; set; } = new();
    }

    public sealed class Data
    {
        public Dictionary<string, Entry> Games { get; set; } = new();
    }

    /// <summary>Durée de validité d'un réglage gardé, et d'un réglage écarté.</summary>
    internal static readonly TimeSpan KeptFor = TimeSpan.FromDays(30), DroppedFor = TimeSpan.FromDays(14);

    private readonly object _gate = new();
    private Data? _data;

    private Data Read() => _data ??= File.Exists(path) ? Store.Load<Data>(path) : new Data();

    /// <summary>Réglages à essayer pour ce jeu, avec les mesures encore valables.</summary>
    internal List<AdaptiveTrial.Evidence> Recall(string game, string context, IEnumerable<BoostAction> options, DateTime now)
    {
        lock (_gate)
        {
            var entry = Read().Games.GetValueOrDefault(game);
            bool same = entry != null && entry.Context == context;
            return options.Select(option =>
            {
                var line = same ? entry!.Lines.FirstOrDefault(l => l.Action == option.ToString()) : null;
                if (line == null || line.Fps.Count != line.Low.Count || !Enum.TryParse(line.Answer, out AdaptiveTrial.Answer answer)
                    || now - line.At > (answer == AdaptiveTrial.Answer.Kept ? KeptFor : DroppedFor) || line.At > now)
                    return new AdaptiveTrial.Evidence(option);
                return new AdaptiveTrial.Evidence(option) { Fps = [.. line.Fps], Low = [.. line.Low], OnLow = line.OnLow, Answer = answer };
            }).ToList();
        }
    }

    /// <summary>Garde ce que la partie a appris. Un verdict déjà connu conserve sa date : il finit par être revérifié.</summary>
    internal void Learn(string game, string name, string context, AdaptiveTrial trial, DateTime now)
    {
        lock (_gate)
        {
            var data = Read();
            var before = data.Games.GetValueOrDefault(game);
            var entry = before is { } known && known.Context == context ? known : new Entry { Context = context };
            entry.Name = name;
            entry.At = now;
            if (trial.Diagnosis.Length > 0) entry.Limit = trial.Diagnosis;
            bool any = false;
            foreach (var e in trial.All)
            {
                if (e.Fps.Count == 0) continue;
                any = true;
                var line = entry.Lines.FirstOrDefault(l => l.Action == e.Action.ToString());
                if (line != null && line.Fps.Count == e.Fps.Count && line.Answer == e.Answer.ToString()) continue;
                if (line == null) entry.Lines.Add(line = new Line { Action = e.Action.ToString() });
                line.Answer = e.Answer.ToString();
                line.OnLow = e.OnLow;
                line.At = now;
                line.Fps = e.Fps.Select(v => Math.Round(v, 5)).ToList();
                line.Low = e.Low.Select(v => Math.Round(v, 5)).ToList();
            }
            if (!any && before == null) return;
            data.Games[game] = entry;
            Store.Save(path, data);
        }
    }

    /// <summary>Jeux mesurés, le plus récent d'abord (copie pour l'affichage).</summary>
    internal List<(string Key, Entry Entry)> Games()
    {
        lock (_gate)
            return Read().Games.OrderByDescending(g => g.Value.At).Select(g => (g.Key, new Entry
            {
                Name = g.Value.Name, Context = g.Value.Context, At = g.Value.At, Limit = g.Value.Limit, Lines = [.. g.Value.Lines]
            })).ToList();
    }

    internal static AdaptiveTrial.Evidence? Evidence(Line line) =>
        Enum.TryParse(line.Action, out BoostAction action) && Enum.TryParse(line.Answer, out AdaptiveTrial.Answer answer)
            ? new AdaptiveTrial.Evidence(action) { Fps = line.Fps, Low = line.Low, OnLow = line.OnLow, Answer = answer } : null;
}
