using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Compteurs de performance de Windows lus directement (pdh.dll), par leur nom anglais : valable quelle que soit la langue
/// de Windows. Une même mémoire est réutilisée d'une lecture à l'autre : les compteurs « GPU Engine » ont une instance par
/// programme et par moteur, plusieurs centaines, relues chaque seconde. À utiliser depuis un seul fil à la fois.
/// </summary>
internal sealed unsafe class PdhQuery : IDisposable
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern int PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref int size, out int count, IntPtr buffer);
    [DllImport("pdh.dll")] private static extern int PdhCloseQuery(IntPtr query);

    private const uint Format = 0x200 | 0x8000;   // PDH_FMT_DOUBLE | PDH_FMT_NOCAP100
    private const int MoreData = unchecked((int)0x800007D2), ItemSize = 24;

    public delegate void Visitor(ReadOnlySpan<char> instance, double value);

    private IntPtr _query, _buffer;
    private int _capacity;

    public PdhQuery() { if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0) _query = IntPtr.Zero; }

    /// <summary>Ajoute un compteur (« \Memory\Available Bytes », « \GPU Engine(*)\… ») ; zéro si ce PC ne l'a pas.</summary>
    public IntPtr Add(string path) => _query != IntPtr.Zero && PdhAddEnglishCounterW(_query, path, IntPtr.Zero, out IntPtr c) == 0 ? c : IntPtr.Zero;

    /// <summary>Relève tous les compteurs. Un débit ou un pourcentage demande deux relevés.</summary>
    public bool Collect() => _query != IntPtr.Zero && PdhCollectQueryData(_query) == 0;

    /// <summary>Valeur de chaque instance lisible ; false si le compteur n'a rien rendu.</summary>
    public bool Each(IntPtr counter, Visitor visit)
    {
        if (counter == IntPtr.Zero || _query == IntPtr.Zero) return false;
        int count = 0;
        for (int attempt = 0; ; attempt++)
        {
            int size = _capacity;
            int r = PdhGetFormattedCounterArrayW(counter, Format, ref size, out count, _buffer);
            if (r == 0 && _buffer != IntPtr.Zero) break;
            if (r != MoreData || attempt >= 3) return false;
            // Marge : le nombre de programmes change d'une seconde à l'autre.
            Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
            _capacity = size + size / 4 + 1024;
            _buffer = Marshal.AllocHGlobal(_capacity);
        }
        for (int i = 0; i < count; i++)
        {
            byte* item = (byte*)_buffer + i * ItemSize;   // PDH_FMT_COUNTERVALUE_ITEM_W : nom, état, valeur
            if (*(uint*)(item + 8) > 1) continue;         // PDH_CSTATUS_VALID_DATA, PDH_CSTATUS_NEW_DATA
            double value = *(double*)(item + 16);
            if (double.IsFinite(value)) visit(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(*(char**)item), value);
        }
        return true;
    }

    /// <summary>Valeur d'un compteur sans instance ; null s'il est absent ou pas encore calculable.</summary>
    public double? One(IntPtr counter)
    {
        double? value = null;
        Each(counter, (_, v) => value ??= v);
        return value;
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = IntPtr.Zero;
        Marshal.FreeHGlobal(_buffer);
        _buffer = IntPtr.Zero;
        _capacity = 0;
        GC.SuppressFinalize(this);
    }

    ~PdhQuery() => Dispose();
}
