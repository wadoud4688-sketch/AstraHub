using System.Buffers.Binary;

namespace AstraHub.Core;

/// <summary>
/// Joue les sons du menu de la PlayStation 2 lus dans le BIOS de l'utilisateur (<see cref="Ps2Bios"/>) comme sa puce sonore :
/// voix échantillonnées avec leur enveloppe, partition du BIOS, puis l'écho de la console avec ses propres réglages.
/// </summary>
internal sealed class Ps2Synth
{
    public const int Rate = 48000;

    private sealed class Voice
    {
        public float[] Wave = []; public int LoopStart = -1;
        public double At, Step; public float Left, Right;
        public int Attack, Sustain; public int Phase, Wait; public int Level;
        public int Channel = -1, Note; public bool Echo;
    }

    private readonly Bank _bank;
    private readonly byte[] _head;
    private readonly List<Voice> _voices = new();
    private readonly Echo _echo;

    // Partition en cours.
    private byte[] _score = [];
    private int _next, _running, _loopAt = -1;
    private double _wait, _tick;
    private readonly int[] _program = new int[16], _volume = new int[16], _pan = new int[16], _expression = new int[16];

    /// <summary>Niveaux relevés sur la console : l'écho face aux voix, et les bruits du menu face à la musique.</summary>
    private const float EchoLevel = 0.1525f, EffectLevel = 1.367f;

    public Ps2Synth(Bank bank) => (_bank, _head, _echo) = (bank, bank.Head, new Echo(bank.Driver));

    /// <summary>Ce que le BIOS contient : instruments, bruits et partitions du menu. Les échantillons sont dépliés une seule fois.</summary>
    public sealed class Bank(Ps2Bios bios)
    {
        internal readonly byte[] Head = bios.Item("SNDIMAGE", "SNDBOOTH"), Body = bios.Item("SNDIMAGE", "SNDBOOTB");
        internal readonly byte[] Effects = bios.Item("SNDIMAGE", "SNDOSDDH"), EffectBody = bios.Item("SNDIMAGE", "SNDOSDDB");
        internal readonly byte[] Driver = bios.Raw("OSDSND");
        internal readonly int[] Pitches = MakePitches(bios.Raw("OSDSND"));
        private readonly Dictionary<(bool Effect, int At), (float[] Wave, int Loop)> _waves = new();
        private readonly Ps2Bios _bios = bios;

        /// <summary>Toutes les pièces attendues sont là (les tout premiers BIOS rangent leurs sons autrement).</summary>
        public bool Works => Head.Length > 0x100 && Body.Length > 0 && Effects.Length >= 0xA0 + 64 * 14 && EffectBody.Length > 0 && Score("SNDCLOKS").Length > 0x114;
        public byte[] Score(string name) => _bios.Item("SNDIMAGE", name);

        internal (float[] Wave, int Loop) Wave(bool effect, int at)
        {
            lock (_waves)
                return _waves.TryGetValue((effect, at), out var known) ? known : _waves[(effect, at)] = Unpack(effect ? EffectBody : Body, at);
        }
    }

    public bool Playing => _next >= 0 && _score.Length > 0;
    /// <summary>Plus rien ne joue ni ne s'éteint (l'écho, lui, traîne encore une à deux secondes).</summary>
    public bool Silent => !Playing && _voices.Count == 0;

    // ───────────── Bruits du menu ─────────────

    /// <summary>Déclenche un bruit de la banque du menu (de 0 à 13) ; certains sont une paire de voix.</summary>
    public void Effect(int id)
    {
        while (true)
        {
            var e = _bank.Effects.AsSpan(0xA0 + 64 * id, 20);
            var (wave, loop) = _bank.Wave(true, BinaryPrimitives.ReadInt32LittleEndian(e[16..]));
            _voices.Add(new Voice
            {
                Wave = wave, LoopStart = loop, Step = U16(e, 4) * 44100 / 48000 / 4096.0, Left = U16(e, 0) / 32768f * EffectLevel, Right = U16(e, 2) / 32768f * EffectLevel,
                Attack = U16(e, 8), Sustain = U16(e, 10), Echo = e[14] != 0,
            });
            if (e[6] != 1) return;   // lié au suivant
            id++;
        }
    }

    /// <summary>
    /// Hauteur d'une note, en seizièmes de demi-ton : lue dans la table du pilote de la console, avec ses arrondis d'origine.
    /// Ils comptent : ils font battre lentement deux voix presque pareilles.
    /// </summary>
    private double Pitch(int steps)
    {
        int octave = (int)Math.Floor(steps / 192.0);
        int value = _bank.Pitches[steps - 192 * octave] * 44100 / 48000;   // le pilote compte pour 44,1 kHz, la puce tourne à 48
        return (octave < 0 ? value >> -octave : value << octave) / 4096.0;
    }

    /// <summary>La table du pilote : une octave en 192 pas, de 4096 (vitesse normale) à 8192. Recalculée si elle est introuvable.</summary>
    private static int[] MakePitches(byte[] driver)
    {
        for (int at = 0; at + 2 * 193 <= driver.Length; at += 2)
            if (U16(driver, at) == 4096 && U16(driver, at + 2 * 192) == 8192 && Math.Abs(U16(driver, at + 2 * 96) - 5793) < 4)
                return Enumerable.Range(0, 192).Select(i => (int)U16(driver, at + 2 * i)).ToArray();
        return Enumerable.Range(0, 192).Select(i => (int)(4096 * Math.Pow(2, i / 192.0))).ToArray();
    }

    // ───────────── Partition ─────────────

    /// <summary>Lance une partition du BIOS (« SNDCLOKS » : la musique du menu).</summary>
    public void Play(byte[] score)
    {
        _score = score;
        (_next, _running, _loopAt, _wait, _call) = (0x110, 0, -1, 0, 0);
        if (score.Length < 0x114) { _next = -1; return; }
        Tempo(U16(score, 4));
        for (int c = 0; c < 16; c++) (_program[c], _volume[c], _pan[c], _expression[c]) = (score[0x12 + 16 * c], score[0x13 + 16 * c], score[0x14 + 16 * c], 127);
    }

    /// <summary>Temps de la partition passé à chaque appel du pilote de la console : il se croit appelé 60 fois par seconde.</summary>
    private void Tempo(int beats) => _tick = beats * U16(_score, 2) / (60.0 * 60);
    /// <summary>En fait, il l'est toutes les 16 384 microsecondes : sa musique va 1,7 % plus vite que ce qui est écrit.</summary>
    private const double Call = 16384e-6 * Rate;
    private double _call;

    private void Advance()
    {
        if (--_call > 0) return;
        _call += Call;
        while (_next >= 0 && _wait <= 0)
        {
            if (_next >= _score.Length) { _next = -1; return; }
            int s = _score[_next];
            if (s >= 0x80) { _next++; _running = s; } else s = _running;
            int channel = s & 15;
            switch (s >> 4)
            {
                case 0x9: { int note = _score[_next++], force = _score[_next++]; if (force > 0) On(channel, note, force); else Off(channel, note); break; }
                case 0x8: { int note = _score[_next++]; _next++; Off(channel, note); break; }
                case 0xB:
                    int control = _score[_next++], value = _score[_next++];
                    if (control == 7) _volume[channel] = value;
                    else if (control == 10) _pan[channel] = value;
                    else if (control == 11) _expression[channel] = value;
                    else if (control == 99 && value == 20) _loopAt = _next;
                    break;
                case 0xC: _program[channel] = _score[_next++]; break;
                case 0xF:
                    int meta = _score[_next++];
                    if (meta == 0x51) { Tempo(U16(_score, _next)); _next += 2; }
                    else if (meta == 0x2F) { if (_loopAt < 0) { _next = -1; return; } _next = _loopAt; }
                    break;
                default: _next += 2; break;
            }
            int delta = 0, b;
            do { b = _next < _score.Length ? _score[_next++] : 0; delta = delta << 7 | b & 127; } while (b >= 0x80);
            _wait += delta;
        }
        _wait -= _tick;
    }

    private void On(int channel, int note, int force)
    {
        int program = _program[channel], table = 0x80 + 2 * (program + 1);
        if (program > U16(_head, 0x80) || U16(_head, table) == 0xFFFF) return;
        int p = 0x80 + U16(_head, table), tones = (_head[p] & 0x7F) + 1;
        for (int t = 0; t < tones; t++)
        {
            var tone = _head.AsSpan(p + 8 + 16 * t, 16);
            if (note < tone[0] || note > tone[1]) continue;
            var (wave, loop) = _bank.Wave(false, U16(tone, 4) * 8);
            double level = force / 127.0 * _volume[channel] / 127 * _expression[channel] / 127 * _head[p + 1] / 127 * tone[11] / 127;
            double left = level, right = level;
            int pan = Math.Clamp(tone[12] + _head[p + 2] + _pan[channel] - 128, 0, 127);
            if (pan < 64) right *= pan / 64.0; else left *= (127 - pan) / 63.0;
            double side = 1 + 0.06 * Math.Abs(pan - 64) / 64;   // mesuré : une voix toute d'un côté sort 6 % plus fort
            (left, right) = (left * side, right * side);
            double pitch = Pitch((note - tone[2]) * 16 + (sbyte)tone[3]);
            _voices.Add(new Voice { Wave = wave, LoopStart = loop, Step = pitch, Left = (float)left, Right = (float)right, Attack = U16(tone, 6), Sustain = U16(tone, 8), Channel = channel, Note = note, Echo = (tone[15] & 0x80) != 0 });
        }
    }

    private void Off(int channel, int note)
    {
        foreach (var v in _voices) if (v.Channel == channel && v.Note == note && v.Phase < 3) (v.Phase, v.Wait) = (3, 0);
    }

    // ───────────── Son ─────────────

    /// <summary>Calcule la suite du son (stéréo entrelacée, 48 kHz).</summary>
    public void Render(Span<float> to)
    {
        for (int i = 0; i + 1 < to.Length; i += 2)
        {
            if (_next >= 0 && _score.Length > 0) Advance();
            float left = 0, right = 0, wetLeft = 0, wetRight = 0;
            for (int n = _voices.Count - 1; n >= 0; n--)
            {
                var v = _voices[n];
                if (!Envelope(v)) { _voices.RemoveAt(n); continue; }
                float s = Sample(v) * v.Level / 32767f;
                left += s * v.Left;
                right += s * v.Right;
                if (v.Echo) { wetLeft += s * v.Left; wetRight += s * v.Right; }
                v.At += v.Step;
                if (v.At >= v.Wave.Length)
                    if (v.LoopStart >= 0) v.At = v.LoopStart + (v.At - v.Wave.Length) % (v.Wave.Length - v.LoopStart); else _voices.RemoveAt(n);
            }
            _echo.Add(wetLeft, wetRight);
            left = left + _echo.Left * EchoLevel;
            right = right + _echo.Right * EchoLevel;
            // Sortie de la console : elle ne laisse pas passer le continu ni les tout premiers graves (38 Hz).
            (_outLeft, _lastLeft) = (left - _lastLeft + 0.995f * _outLeft, left);
            (_outRight, _lastRight) = (right - _lastRight + 0.995f * _outRight, right);
            to[i] = _outLeft;
            to[i + 1] = _outRight;
        }
    }

    private float _lastLeft, _lastRight, _outLeft, _outRight;

    /// <summary>Lecture entre deux échantillons : la cloche à quatre points de la puce, qui adoucit les aigus.</summary>
    private static float Sample(Voice v)
    {
        int at = (int)v.At;
        int row = (int)((v.At - at) * 256) * 4;
        return Bell[row] * Get(v, at - 1) + Bell[row + 1] * Get(v, at) + Bell[row + 2] * Get(v, at + 1) + Bell[row + 3] * Get(v, at + 2);
    }

    private static float Get(Voice v, int i) => i < 0 ? 0 : i < v.Wave.Length ? v.Wave[i] : v.LoopStart >= 0 ? v.Wave[Math.Min(v.LoopStart + i - v.Wave.Length, v.Wave.Length - 1)] : 0;

    private static readonly float[] Bell = MakeBell();
    private static float[] MakeBell()
    {
        var bell = new float[256 * 4];
        for (int i = 0; i < 256; i++)
        {
            double sum = 0, x = i / 256.0;
            for (int k = 0; k < 4; k++) { double d = k - 1 - x, g = Math.Exp(-d * d / 0.641); bell[i * 4 + k] = (float)g; sum += g; }
            for (int k = 0; k < 4; k++) bell[i * 4 + k] /= (float)sum;
        }
        return bell;
    }

    /// <summary>Enveloppe : montée, chute, tenue, extinction. Faux quand la voix est éteinte.</summary>
    private static bool Envelope(Voice v)
    {
        if (v.Wait > 0) { v.Wait--; return true; }
        int hold = Math.Min(((v.Attack & 15) + 1) * 0x800, 0x7FFF);
        bool down, exp; int shift, step;
        switch (v.Phase)
        {
            case 0: (down, exp, shift, step) = (false, v.Attack >> 15 != 0, v.Attack >> 10 & 31, 7 - (v.Attack >> 8 & 3)); break;
            case 1: (down, exp, shift, step) = (true, true, v.Attack >> 4 & 15, -8); break;
            case 2: (down, exp, shift, step) = ((v.Sustain >> 14 & 1) != 0, v.Sustain >> 15 != 0, v.Sustain >> 8 & 31, v.Sustain >> 6 & 3); step = down ? -8 + step : 7 - step; break;
            default: (down, exp, shift, step) = (true, (v.Sustain & 32) != 0, v.Sustain & 31, -8); break;
        }
        int every = 1 << Math.Max(0, shift - 11), by = step << Math.Max(0, 11 - shift);
        if (exp && !down && v.Level > 0x6000) every *= 4;
        if (exp && down) by = by * v.Level >> 15;
        v.Level = Math.Clamp(v.Level + by, 0, 0x7FFF);
        v.Wait = every - 1;
        if (v.Phase == 0 && v.Level >= 0x7FFF) v.Phase = 1;
        else if (v.Phase == 1 && v.Level <= hold) v.Phase = 2;
        return v.Level > 0 || v.Phase == 0 || v.Phase == 2 && !down;
    }

    /// <summary>Échantillon compressé de la console (ADPCM, 28 valeurs pour 16 octets), avec son point de boucle.</summary>
    internal static (float[] Wave, int Loop) Unpack(byte[] body, int at)
    {
        var samples = new List<float>();
        int one = 0, two = 0, loop = -1;
        for (int o = at; o + 16 <= body.Length; o += 16)
        {
            int shift = body[o] & 15, filter = Math.Min(body[o] >> 4, 4), flags = body[o + 1];
            if (flags == 7) { loop = -1; break; }
            if ((flags & 4) != 0) loop = samples.Count;
            for (int i = 0; i < 28; i++)
            {
                int n = body[o + 2 + i / 2] >> (i % 2 * 4) & 15;
                int value = Math.Clamp((((n > 7 ? n - 16 : n) << 12) >> shift) + (one * First[filter] + two * Second[filter] >> 6), -32768, 32767);
                samples.Add(value / 32768f);
                (two, one) = (one, value);
            }
            if ((flags & 1) == 0) continue;
            if ((flags & 2) == 0) loop = -1; else if (loop < 0) loop = 0;
            break;
        }
        if (samples.Count == 0) samples.Add(0);
        return (samples.ToArray(), loop);
    }
    private static readonly int[] First = [0, 60, 115, 98, 122], Second = [0, 0, -52, -55, -60];

    private static int U16(ReadOnlySpan<byte> from, int at) => BinaryPrimitives.ReadUInt16LittleEndian(from[at..]);

    /// <summary>Écho de la puce : réflexions sur les murs, quatre retards, deux filtres passe-tout. Calculé à 24 kHz, comme elle.</summary>
    private sealed class Echo
    {
        /// <summary>Réglage du menu : « Studio C », le quatrième de la table du pilote (retrouvé en mesurant l'écho de la console).</summary>
        private const int Preset = 3;
        private readonly float[] _room = [];
        private readonly int[] _a = new int[32];
        private readonly float[] _v = new float[32];
        // Passage de 48 à 24 kHz et retour : le filtre de la puce, sur les 39 dernières valeurs (doublées, pour les lire d'un trait).
        private readonly float[] _inLeft = new float[2 * Taps], _inRight = new float[2 * Taps], _outLeft = new float[2 * Taps], _outRight = new float[2 * Taps];
        private int _at, _now;
        public float Left, Right;

        private const int Taps = 39;
        private static readonly float[] Filter = new int[] { -1, 0, 2, 0, -10, 0, 35, 0, -103, 0, 266, 0, -616, 0, 1332, 0, -2960, 0, 10246, 16384, 10246, 0, -2960, 0, 1332, 0, -616, 0, 266, 0, -103, 0, 35, 0, -10, 0, 2, 0, -1 }.Select(x => x / 32768f).ToArray();

        /// <param name="driver">Pilote sonore du BIOS : il contient les réglages d'écho de la console.</param>
        public Echo(byte[] driver)
        {
            int table = driver.AsSpan().IndexOf(new byte[] { 0x7D, 0, 0x5B, 0, 0x80, 0x6D, 0xB8, 0x54 });   // premier réglage : « Room »
            if (table < 0 || table + 68 * (Preset + 1) > driver.Length) return;
            int longest = 0;
            for (int i = 0; i < 32; i++)
            {
                int raw = U16(driver, table + 68 * Preset + 2 * i);
                _v[i] = (short)raw / 32768f;
                _a[i] = raw * 4;
                if (i is 0 or 1 or >= 10 and < 30) longest = Math.Max(longest, _a[i]);
            }
            _room = new float[longest + 8];
        }

        private int Place(int a) { a += _at; return a >= _room.Length ? a - _room.Length : a; }

        public void Add(float left, float right)
        {
            if (_room.Length == 0) return;
            _now = _now + 1 == Taps ? 0 : _now + 1;
            _inLeft[_now] = _inLeft[_now + Taps] = left;
            _inRight[_now] = _inRight[_now + Taps] = right;
            float l = 0, r = 0;
            _even = !_even;
            if (_even)
            {
                float iir = _v[2], wall = _v[7];
                l = Sum(_inLeft) * _v[30];
                r = Sum(_inRight) * _v[31];
                Wall(10, l + _room[Place(_a[16])] * wall, iir);
                Wall(11, r + _room[Place(_a[17])] * wall, iir);
                Wall(18, l + _room[Place(_a[24])] * wall, iir);
                Wall(19, r + _room[Place(_a[25])] * wall, iir);
                l = Pass(28, 1, 9, Pass(26, 0, 8, Late(0)));
                r = Pass(29, 1, 9, Pass(27, 0, 8, Late(1)));
                _at = Place(1);
            }
            _outLeft[_now] = _outLeft[_now + Taps] = l;
            _outRight[_now] = _outRight[_now + Taps] = r;
            Left = 2 * Sum(_outLeft);   // une valeur sur deux est vide
            Right = 2 * Sum(_outRight);
        }
        private bool _even;

        private float Sum(float[] line)
        {
            float sum = Filter[19] * line[_now + 20];
            for (int k = 0; k < Taps; k += 2) sum += Filter[k] * line[_now + 1 + k];
            return sum;
        }

        private void Wall(int to, float target, float iir)
        {
            float last = _room[Place(_a[to] - 1)];
            _room[Place(_a[to])] = (target - last) * iir + last;
        }

        private float Late(int ear) => _v[3] * _room[Place(_a[12 + ear])] + _v[4] * _room[Place(_a[14 + ear])] + _v[5] * _room[Place(_a[20 + ear])] + _v[6] * _room[Place(_a[22 + ear])];

        private float Pass(int to, int by, int gain, float x)
        {
            float back = _room[Place(_a[to] - _a[by])], y = x - _v[gain] * back;
            _room[Place(_a[to])] = y;
            return y * _v[gain] + back;
        }
    }
}
