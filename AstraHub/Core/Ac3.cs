using System.Numerics;
using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Décode un son AC-3 stéréo (norme publique ATSC A/52) : celui que la PlayStation 3 joue à l'allumage. Windows n'a plus de
/// décodeur pour ce format. Seul ce qu'un fichier stéréo de console utilise est géré ; le reste est refusé, jamais deviné.
/// </summary>
internal sealed class Ac3
{
    private static readonly int[] Kbps = { 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384, 448, 512, 576, 640 };
    private static readonly int[] SlowGain = { 0x540, 0x4D8, 0x478, 0x410 }, Knee = { 0, 0x700, 0x900, 0xB00 }, Floors = { 0x2F0, 0x2B0, 0x270, 0x230, 0x1F0, 0x170, 0x0F0, -0x800 };
    /// <summary>Seuil d'audition par bande, à 48 kHz.</summary>
    private static readonly int[] Hearing =
    {
        0x4D0, 0x4D0, 0x440, 0x400, 0x3E0, 0x3C0, 0x3B0, 0x3B0, 0x3A0, 0x3A0, 0x3A0, 0x3A0, 0x3A0, 0x390, 0x390, 0x390, 0x380, 0x380, 0x370, 0x370, 0x360, 0x360, 0x350, 0x350, 0x340,
        0x340, 0x330, 0x320, 0x310, 0x300, 0x2F0, 0x2F0, 0x2F0, 0x2F0, 0x300, 0x310, 0x340, 0x390, 0x3E0, 0x420, 0x460, 0x490, 0x4A0, 0x460, 0x440, 0x440, 0x520, 0x800, 0x840, 0x840,
    };
    /// <summary>Somme de deux niveaux en décibels, selon leur écart.</summary>
    private static readonly byte[] LogAdd =
    {
        0x40, 0x3F, 0x3E, 0x3D, 0x3C, 0x3B, 0x3A, 0x39, 0x38, 0x37, 0x36, 0x35, 0x34, 0x34, 0x33, 0x32, 0x31, 0x30, 0x2F, 0x2F, 0x2E, 0x2D, 0x2C, 0x2C, 0x2B, 0x2A, 0x29, 0x29, 0x28, 0x27, 0x26, 0x26,
        0x25, 0x24, 0x24, 0x23, 0x23, 0x22, 0x21, 0x21, 0x20, 0x20, 0x1F, 0x1E, 0x1E, 0x1D, 0x1D, 0x1C, 0x1C, 0x1B, 0x1B, 0x1A, 0x1A, 0x19, 0x19, 0x18, 0x18, 0x17, 0x17, 0x16, 0x16, 0x15, 0x15, 0x15,
        0x14, 0x14, 0x13, 0x13, 0x13, 0x12, 0x12, 0x12, 0x11, 0x11, 0x11, 0x10, 0x10, 0x10, 0x0F, 0x0F, 0x0F, 0x0E, 0x0E, 0x0E, 0x0D, 0x0D, 0x0D, 0x0D, 0x0C, 0x0C, 0x0C, 0x0C, 0x0B, 0x0B, 0x0B, 0x0B,
        0x0A, 0x0A, 0x0A, 0x0A, 0x0A, 0x09, 0x09, 0x09, 0x09, 0x09, 0x08, 0x08, 0x08, 0x08, 0x08, 0x08, 0x07, 0x07, 0x07, 0x07, 0x07, 0x07, 0x06, 0x06, 0x06, 0x06, 0x06, 0x06, 0x06, 0x06, 0x05, 0x05,
        0x05, 0x05, 0x05, 0x05, 0x05, 0x05, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04, 0x03, 0x03, 0x03, 0x03, 0x03, 0x03, 0x03, 0x03, 0x03, 0x03, 0x03, 0x03, 0x03, 0x03, 0x02,
        0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
        0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
    };
    /// <summary>Précision accordée à une fréquence, selon ce qui dépasse du masque.</summary>
    private static readonly byte[] Precision =
    {
        0, 1, 1, 1, 1, 1, 2, 2, 3, 3, 3, 4, 4, 5, 5, 6, 6, 6, 6, 7, 7, 7, 7, 8, 8, 8, 8, 9, 9, 9, 9, 10,
        10, 10, 10, 11, 11, 11, 11, 12, 12, 12, 12, 13, 13, 13, 13, 14, 14, 14, 14, 14, 14, 14, 14, 15, 15, 15, 15, 15, 15, 15, 15, 15,
    };
    private static readonly int[] Wide = { 0, 0, 0, 3, 0, 4, 5, 6, 7, 8, 9, 10, 11, 12, 14, 16 };
    private static readonly int[] BandAt = Bands();
    private static int[] Bands()
    {
        var at = new int[51];
        int bin = 0;
        for (int i = 0; i < 50; i++) { at[i] = bin; bin += i < 28 ? 1 : i < 35 ? 3 : i < 41 ? 6 : i < 45 ? 12 : 24; }
        at[50] = bin;
        return at;
    }

    private readonly byte[] _file;
    private int _bit, _end;
    private uint _noise = 1;

    // Ce qu'un bloc garde du précédent.
    private readonly int[] _last = new int[2], _gainCode = new int[2], _fine = new int[2];
    private readonly int[][] _exponents = { new int[256], new int[256] }, _delta = { new int[50], new int[50] };
    private readonly bool[] _matrix = new bool[4];
    private int _slowDecay, _fastDecay, _slowGain, _knee, _floor, _coarse;
    private float _gain = 1;

    private readonly float[][] _bins = { new float[256], new float[256] }, _tail = { new float[256], new float[256] };
    private readonly float[] _long = Cosines(512, 0), _first = Cosines(256, -1), _second = Cosines(256, 1), _window = Window(), _wave = new float[512], _half = new float[128];

    private Ac3(byte[] file) => _file = file;

    /// <summary>Son complet (stéréo entrelacée, 48 kHz), ou null si le fichier n'est pas de l'AC-3 stéréo à 48 kHz.</summary>
    public static short[]? Decode(byte[] file)
    {
        if (file.Length < 7 || file[0] != 0x0B || file[1] != 0x77 || file[4] >> 6 != 0 || (file[4] & 63) >= 38 || file[5] >> 3 > 8 || file[6] >> 5 != 2) return null;
        int size = Kbps[(file[4] & 63) >> 1] * 4, frames = file.Length / size;
        var to = new short[frames * 1536 * 2];
        var ac3 = new Ac3(file);
        for (int f = 0; f < frames; f++)
            if (!ac3.Frame(f * size, size, to.AsSpan(f * 1536 * 2, 1536 * 2))) return null;
        return to;
    }

    private int Read(int bits)
    {
        int value = 0;
        for (; bits > 0; bits--, _bit++)
        {
            if (_bit >= _end) throw new InvalidDataException("trame AC-3 trop courte");
            value = value << 1 | _file[_bit >> 3] >> 7 - (_bit & 7) & 1;
        }
        return value;
    }
    private bool Flag() => Read(1) != 0;
    private void Skip(int bits) => _bit += bits;

    private bool Frame(int at, int size, Span<short> to)
    {
        if (_file[at] != 0x0B || _file[at + 1] != 0x77) return false;
        (_bit, _end) = ((at + 5) * 8, (at + size) * 8);
        Skip(8);                              // version, usage
        if (Read(3) != 2) return false;       // deux voies seulement
        Skip(2);
        if (Flag()) return false;             // voie de basses
        Skip(5);
        if (Flag()) Skip(8);
        if (Flag()) Skip(8);
        if (Flag()) Skip(7);
        Skip(2);
        if (Flag()) Skip(14);
        if (Flag()) Skip(14);
        if (Flag()) Skip((Read(6) + 1) * 8);
        for (int block = 0; block < 6; block++)
            if (!Block(block == 0, to.Slice(block * 512, 512))) return false;
        return _bit <= _end - 17;             // il reste au moins la fin de trame et sa somme de contrôle
    }

    private bool Block(bool start, Span<short> to)
    {
        Span<bool> split = stackalloc bool[2], dither = stackalloc bool[2];
        for (int c = 0; c < 2; c++) split[c] = Flag();
        for (int c = 0; c < 2; c++) dither[c] = Flag();
        if (Flag()) { int x = Read(8); _gain = MathF.ScaleB((32 + (x & 31)) / 64f, ((sbyte)x >> 5) + 1); } else if (start) _gain = 1;
        if (Flag() && Flag()) return false;   // voies couplées : aucun son de console vu ne s'en sert
        if (Flag()) for (int b = 0; b < 4; b++) _matrix[b] = Flag();
        Span<int> mode = stackalloc int[2];
        for (int c = 0; c < 2; c++) mode[c] = Read(2);
        for (int c = 0; c < 2; c++) if (mode[c] != 0) { int wide = Read(6); if (wide > 60) return false; _last[c] = 37 + 3 * (wide + 12); } else if (start) return false;
        for (int c = 0; c < 2; c++)
        {
            if (mode[c] == 0) continue;
            int step = 1 << mode[c] - 1, exponent = Read(4), bin = 1;
            _exponents[c][0] = exponent;
            for (int g = (_last[c] - 1 + 3 * (step - 1)) / (3 * step); g > 0; g--)
            {
                int three = Read(7);
                if (three > 124) return false;
                foreach (int d in (ReadOnlySpan<int>)[three / 25, three / 5 % 5, three % 5])
                {
                    exponent += d - 2;
                    if (exponent is < 0 or > 24) return false;
                    for (int i = 0; i < step && bin < 256; i++) _exponents[c][bin++] = exponent;
                }
            }
            Skip(2);
        }
        if (Flag()) (_slowDecay, _fastDecay, _slowGain, _knee, _floor) = (0x0F + 2 * Read(2), 0x3F + 20 * Read(2), SlowGain[Read(2)], Knee[Read(2)], Floors[Read(3)]); else if (start) return false;
        if (Flag()) { _coarse = Read(6); for (int c = 0; c < 2; c++) (_fine[c], _gainCode[c]) = (Read(4), Read(3)); } else if (start) return false;
        if (start) foreach (var d in _delta) Array.Clear(d);
        if (Flag())
        {
            Span<int> kind = stackalloc int[2];
            for (int c = 0; c < 2; c++) kind[c] = Read(2);
            for (int c = 0; c < 2; c++)
            {
                if (kind[c] == 3) return false;
                if (kind[c] != 0) Array.Clear(_delta[c]);
                if (kind[c] != 1) continue;
                for (int n = Read(3), band = 0; n >= 0; n--)
                {
                    band += Read(5);
                    int count = Read(4), by = Read(3);
                    for (by = by < 4 ? by - 4 << 7 : by - 3 << 7; count > 0 && band < 50; count--) _delta[c][band++] = by;
                }
            }
        }
        if (Flag()) Skip(8 * Read(9));

        // Fréquences : chacune a sa précision ; les moins précises voyagent par deux ou trois.
        Span<int> bap = stackalloc int[256];
        int by3 = 0, left3 = 0, by5 = 0, left5 = 0, by11 = 0, left11 = 0;
        for (int c = 0; c < 2; c++)
        {
            Allocate(c, bap);
            var bins = _bins[c];
            for (int i = 0; i < _last[c]; i++)
            {
                float value;
                switch (bap[i])
                {
                    case 0:
                        _noise = _noise * 1664525 + 1013904223;
                        value = dither[c] ? (int)_noise / 2147483648f * 0.7071f : 0;
                        break;
                    case 1: if (left3 == 0) (by3, left3) = (Read(5), 3); value = (2 * (left3 == 3 ? by3 / 9 : left3 == 2 ? by3 / 3 % 3 : by3 % 3) - 2) / 3f; left3--; break;
                    case 2: if (left5 == 0) (by5, left5) = (Read(7), 3); value = (2 * (left5 == 3 ? by5 / 25 : left5 == 2 ? by5 / 5 % 5 : by5 % 5) - 4) / 5f; left5--; break;
                    case 3: value = (2 * Read(3) - 6) / 7f; break;
                    case 4: if (left11 == 0) (by11, left11) = (Read(7), 2); value = (2 * (left11 == 2 ? by11 / 11 : by11 % 11) - 10) / 11f; left11--; break;
                    case 5: value = (2 * Read(4) - 14) / 15f; break;
                    default: int bits = Wide[bap[i]]; value = (Read(bits) << 32 - bits) / 2147483648f; break;
                }
                bins[i] = MathF.ScaleB(value, -_exponents[c][i]);
            }
            Array.Clear(bins, _last[c], 256 - _last[c]);
        }
        for (int b = 0, last = Math.Min(_last[0], _last[1]); b < 4; b++)
            if (_matrix[b])
                for (int i = b switch { 0 => 13, 1 => 25, 2 => 37, _ => 61 }, end = Math.Min(last, b switch { 0 => 25, 1 => 37, 2 => 61, _ => 253 }); i < end; i++)
                    (_bins[0][i], _bins[1][i]) = (_bins[0][i] + _bins[1][i], _bins[0][i] - _bins[1][i]);
        for (int c = 0; c < 2; c++) Sound(c, split[c], to);
        return true;
    }

    /// <summary>Retrouve la précision de chaque fréquence comme l'encodeur l'a choisie : d'après ce que l'oreille entend.</summary>
    private void Allocate(int c, Span<int> bap)
    {
        bap.Clear();
        if (_coarse == 0 && _fine[0] == 0 && _fine[1] == 0) return;
        var exponents = _exponents[c];
        int last = _last[c], bands = 0;
        Span<int> level = stackalloc int[51], excite = stackalloc int[50];
        for (int bin = 0; bin < last; bands++)
        {
            int sum = 3072 - (exponents[bin++] << 7);
            for (; bin < Math.Min(BandAt[bands + 1], last); bin++)
            {
                int next = 3072 - (exponents[bin] << 7);
                sum = Math.Max(sum, next) + Louder(Math.Abs(sum - next) >> 1);
            }
            level[bands] = sum;
        }
        int gain = 0x80 * (_gainCode[c] + 1), low = 0, fast = 0, slow = 0, b = 0;
        bool leaking = false;
        for (; b < bands; b++)
        {
            if (b < 22) low = Low(low, level[b], b + 1 < bands ? level[b + 1] : level[b], b);
            if (!leaking)
            {
                // Tout en bas du spectre, le masque suit les bandes tant qu'elles baissent.
                (fast, slow) = (level[b] - gain, level[b] - _slowGain);
                excite[b] = fast - low;
                if (b >= 2 && (level[b] <= level[b + 1] || b == 6)) leaking = true;
                continue;
            }
            fast = Math.Max(fast - _fastDecay, level[b] - gain);
            slow = Math.Max(slow - _slowDecay, level[b] - _slowGain);
            excite[b] = Math.Max(b < 22 ? fast - low : fast, slow);
        }
        int offset = (_coarse - 15 << 4) + _fine[c] << 2;
        for (b = 0; b < bands; b++)
        {
            int mask = excite[b];
            if (level[b] < _knee) mask += _knee - level[b] >> 2;
            mask = Math.Max(mask, Hearing[b]) + _delta[c][b];
            mask = (Math.Max(0, mask - offset - _floor) & 0x1FE0) + _floor;
            for (int bin = BandAt[b]; bin < Math.Min(BandAt[b + 1], last); bin++)
                bap[bin] = Precision[Math.Clamp(3072 - (exponents[bin] << 7) - mask >> 5, 0, 63)];
        }
    }

    private static int Louder(int apart) => apart < LogAdd.Length ? LogAdd[apart] : 0;

    private static int Low(int a, int here, int next, int band) =>
        band < 20 && here + 256 == next ? band < 7 ? 384 : 320 : band >= 20 ? Math.Max(0, a - 128) : here > next ? Math.Max(0, a - 64) : a;

    // ───────────── Retour au son ─────────────

    private void Sound(int c, bool split, Span<short> to)
    {
        var bins = _bins[c];
        if (split)
            for (int part = 0; part < 2; part++)
            {
                for (int k = 0; k < 128; k++) _half[k] = bins[2 * k + part];
                Turn(part == 0 ? _first : _second, _half, _wave.AsSpan(256 * part, 256));
            }
        else Turn(_long, bins, _wave);
        var tail = _tail[c];
        for (int i = 0; i < 256; i++)
        {
            float value = 2 * (_wave[i] * _window[i] + tail[i]) * _gain;
            tail[i] = _wave[256 + i] * _window[255 - i];
            to[2 * i + c] = (short)Math.Clamp(value * 32768f, -32768, 32767);
        }
    }

    private static void Turn(float[] cosines, ReadOnlySpan<float> bins, Span<float> wave)
    {
        var x = MemoryMarshal.Cast<float, Vector<float>>(bins);
        for (int n = 0; n < wave.Length; n++)
        {
            var row = MemoryMarshal.Cast<float, Vector<float>>(cosines.AsSpan(n * bins.Length, bins.Length));
            var sum = Vector<float>.Zero;
            for (int k = 0; k < x.Length; k++) sum += x[k] * row[k];
            wave[n] = -Vector.Sum(sum);
        }
    }

    private static float[] Cosines(int size, int shift)
    {
        var table = new float[size * size / 2];
        for (int n = 0; n < size; n++)
            for (int k = 0; k < size / 2; k++)
                table[n * size / 2 + k] = (float)Math.Cos(Math.PI / (2 * size) * (2 * n + 1) * (2 * k + 1) + Math.PI / 4 * (2 * k + 1) * (1 + shift));
        return table;
    }

    /// <summary>Fondu d'un bloc au suivant : fenêtre de Kaiser-Bessel (alpha 5) de la norme.</summary>
    private static float[] Window()
    {
        var sum = new double[257];
        double total = 0;
        for (int i = 0; i <= 256; i++)
        {
            double x = Math.PI * 5 * Math.Sqrt(1 - Math.Pow(2.0 * i / 256 - 1, 2)), term = 1, bessel = 1;
            for (int k = 1; k < 60; k++) { term *= x / 2 / k * (x / 2 / k); bessel += term; }
            sum[i] = total += bessel;
        }
        return Enumerable.Range(0, 256).Select(i => (float)Math.Sqrt(sum[i] / total)).ToArray();
    }
}
