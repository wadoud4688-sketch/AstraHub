using System.Diagnostics.CodeAnalysis;

namespace AstraHub.Core;

/// <summary>
/// Petite réserve : une fois pleine, seul l'élément resté le plus longtemps sans servir est retiré. Tout vider d'un coup obligeait
/// à relire les images des jeux voisins. Utilisable depuis plusieurs fils.
/// </summary>
internal sealed class RecentCache<T>(int capacity)
{
    private readonly LinkedList<(string Key, T Value)> _order = new();   // le dernier utilisé en tête
    private readonly Dictionary<string, LinkedListNode<(string Key, T Value)>> _nodes = new();

    public int Count { get { lock (_nodes) return _nodes.Count; } }

    public void Clear() { lock (_nodes) { _nodes.Clear(); _order.Clear(); } }

    public void Remove(string key) { lock (_nodes) if (_nodes.Remove(key, out var node)) _order.Remove(node); }

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out T value)
    {
        lock (_nodes)
        {
            if (!_nodes.TryGetValue(key, out var node)) { value = default; return false; }
            _order.Remove(node);
            _order.AddFirst(node);
            value = node.Value.Value;
            return true;
        }
    }

    public T this[string key]
    {
        set
        {
            lock (_nodes)
            {
                if (_nodes.Remove(key, out var old)) _order.Remove(old);
                _nodes[key] = _order.AddFirst((key, value));
                while (_nodes.Count > capacity && _order.Last is { } last)
                {
                    _nodes.Remove(last.Value.Key);
                    _order.RemoveLast();
                }
            }
        }
    }
}
