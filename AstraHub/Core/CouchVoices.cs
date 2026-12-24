namespace AstraHub.Core;

/// <summary>
/// Sons de l'affichage habituel du mode canapé, synthétisés par AstraHub : en stéréo, avec la résonance d'une petite pièce. Ils se
/// mêlent au lieu de se couper. Le déplacement est un « toc » de clavier crémeux, sans aucun écho : on l'entend à chaque jeu. Le lancement
/// monte pendant que le logo s'envole et se pose avec lui (<see cref="Landing"/>).
/// </summary>
internal static class CouchVoices
{
    internal const int Rate = 44100;
    /// <summary>Instant où le logo du jeu arrive au centre de l'écran, en secondes après l'appui.</summary>
    internal const double Landing = 1.10;

    internal static readonly UiSounds.Kind[] Kinds = [UiSounds.Kind.Move, UiSounds.Kind.Left, UiSounds.Kind.Shelf, UiSounds.Kind.Select, UiSounds.Kind.Back, UiSounds.Kind.Limit, UiSounds.Kind.Launch];

    /// <summary>Échantillons entrelacés gauche, droite.</summary>
    internal static short[] Render(UiSounds.Kind kind)
    {
        switch (kind)
        {
            case UiSounds.Kind.Move: { var s = new Studio(.13); s.Cream(1); return s.Mix(0); }
            case UiSounds.Kind.Left: { var s = new Studio(.13); s.Cream(.89); return s.Mix(0); }
            case UiSounds.Kind.Shelf:
            {
                var s = new Studio(.85);
                s.Air(0, .30, .10, 380, 2400, -.7, .7);
                s.Note(587.3, .05, .34, .050, -.35);
                s.Note(880, .11, .46, .055, .35);
                s.Note(1174.7, .11, .30, .012, 0);
                return s.Mix(.30);
            }
            case UiSounds.Kind.Select:
            {
                var s = new Studio(.95);
                s.Note(293.7, 0, .30, .070, 0);
                s.Note(587.3, 0, .42, .075, -.3);
                s.Note(880, .018, .44, .055, .3);
                s.Note(1174.7, .036, .40, .030, 0);
                return s.Mix(.28);
            }
            case UiSounds.Kind.Back:
            {
                var s = new Studio(.60);
                s.Note(880, 0, .16, .062, .25);
                s.Note(587.3, .055, .26, .070, -.25);
                s.Note(293.7, .055, .20, .034, 0);
                return s.Mix(.22);
            }
            case UiSounds.Kind.Limit:
            {
                var s = new Studio(.32);
                s.Fall(150, 72, 0, .16, .30);
                s.Note(220, 0, .06, .05, 0);
                return s.Mix(0);
            }
            case UiSounds.Kind.Launch:
            {
                var s = new Studio(3.6);
                s.Note(587.3, 0, .30, .060, -.2);
                s.Note(880, .02, .32, .045, .2);
                s.Air(.02, Landing + .02, .20, 160, 4200, -.8, .5);
                // L'accord se gonfle jusqu'à l'arrivée du logo, puis s'éteint lentement.
                (double Freq, double Pan)[] chord = [(146.8, 0), (220, -.5), (293.7, .5), (440, -.35), (554.4, .4), (659.3, 0)];
                foreach (var (f, pan) in chord) s.Swell(f, .05, Landing, 3.3, f < 200 ? .070 : .042, pan);
                s.Fall(96, 41, Landing - .01, 1.1, .27);
                double[] bells = [1174.7, 1760, 2217.5];
                for (int i = 0; i < bells.Length; i++) s.Note(bells[i], Landing + i * .085, 1.1, .030 - i * .006, (i - 1) * .6);
                return s.Mix(.34);
            }
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    /// <summary>Une piste stéréo, et la petite pièce où elle résonne.</summary>
    private sealed class Studio(double seconds)
    {
        private readonly double[] _left = new double[(int)(seconds * Rate)], _right = new double[(int)(seconds * Rate)];

        private void Add(int at, double v, double pan)
        {
            if (at < 0 || at >= _left.Length) return;
            double angle = (pan + 1) * Math.PI / 4, full = Math.Sqrt(2);
            _left[at] += v * Math.Cos(angle) * full;
            _right[at] += v * Math.Sin(angle) * full;
        }

        // Résonances d'une touche posée sur du bois : hauteur (Hz), durée (s), force. Les graves durent, les aigus s'éteignent aussitôt.
        private static readonly (double Freq, double Fade, double Gain)[] Key = [(118, .024, .55), (212, .026, .62), (338, .018, .42), (545, .010, .22), (905, .005, .10)];

        /// <summary>
        /// Le « toc » des déplacements, comme une touche de clavier bien amortie : cinq résonances graves, un souffle de feutre au lieu
        /// du clic, rien de brillant, et le silence après un vingtième de seconde.
        /// </summary>
        public void Cream(double pitch)
        {
            const double length = .11;
            uint seed = 0x2545F491;
            double phase = 0, felt = 0, felt2 = 0, slow = 0, soft = 0, soft2 = 0;
            for (int i = 0; i < (int)(length * Rate); i++)
            {
                double t = (double)i / Rate, v = 0;
                phase += pitch * (1 + .10 * Math.Exp(-t / .006)) / Rate;
                foreach (var (f, fade, gain) in Key) v += gain * Math.Sin(Math.Tau * f * phase) * Math.Exp(-t / fade);
                seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                felt += .181 * (seed / 2147483648.0 - 1 - felt);
                felt2 += .181 * (felt - felt2);
                slow += .031 * (felt2 - slow);
                v += (felt2 - slow) * .55 * Math.Exp(-t / .0045);
                double attack = t < .0022 ? .5 - .5 * Math.Cos(Math.PI * t / .0022) : 1, end = Math.Min(1, (length - t) / .02);
                soft += .269 * (v * attack * end - soft);
                soft2 += .269 * (soft - soft2);
                Add(i, soft2 * .64, 0);
            }
        }

        /// <summary>Note douce : attaque de 6 ms, une pointe d'octave qui s'éteint plus vite, comme un verre qu'on effleure.</summary>
        public void Note(double f, double at, double length, double gain, double pan)
        {
            int from = (int)(at * Rate), count = (int)(length * Rate);
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / Rate, rest = 1 - (double)i / count;
                double env = Math.Min(1, t / .006) * Math.Exp(-t / (length / 4)) * Math.Min(1, rest * 8);
                Add(from + i, (Math.Sin(Math.Tau * f * t) + .16 * Math.Sin(Math.Tau * 2 * f * t) * Math.Exp(-t / (length / 9))) * env * gain, pan);
            }
        }

        /// <summary>Coup sourd dont la note tombe.</summary>
        public void Fall(double from, double to, double at, double length, double gain)
        {
            int start = (int)(at * Rate), count = (int)(length * Rate);
            double phase = 0;
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / Rate, k = 1 - Math.Exp(-t / (length / 6));
                phase += (from + (to - from) * k) / Rate;
                Add(start + i, Math.Sin(Math.Tau * phase) * Math.Min(1, t / .008) * Math.Exp(-t / (length / 4)) * Math.Min(1, (1 - (double)i / count) * 8) * gain, 0);
            }
        }

        /// <summary>Note tenue qui enfle jusqu'à <paramref name="peak"/>, puis s'éteint ; deux voix à peine désaccordées l'élargissent.</summary>
        public void Swell(double f, double at, double peak, double end, double gain, double pan)
        {
            int start = (int)(at * Rate), top = (int)(peak * Rate), last = (int)(end * Rate);
            for (int i = start; i < last; i++)
            {
                double t = (double)(i - start) / Rate;
                double env = i < top ? Math.Pow((double)(i - start) / (top - start), 2.2) : Math.Exp(-(double)(i - top) / Rate / .62) * Math.Min(1, (double)(last - i) / (Rate * .3));
                double v = Math.Sin(Math.Tau * f * .9985 * t) + Math.Sin(Math.Tau * f * 1.0015 * t) + .22 * Math.Sin(Math.Tau * f * 2 * t);
                Add(i, v * .55 * env * gain * 2, pan);
            }
        }

        /// <summary>Souffle filtré qui monte dans l'aigu en traversant l'écran.</summary>
        public void Air(double at, double length, double gain, double from, double to, double panFrom, double panTo)
        {
            int start = (int)(at * Rate), count = (int)(length * Rate);
            uint seed = 0x9E3779B9;
            double b0 = 0, a1 = 0, a2 = 0, x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / count;
                if (i % 16 == 0)
                {
                    double w = Math.Tau * from * Math.Pow(to / from, t) / Rate, alpha = Math.Sin(w) / 1.8, a0 = 1 + alpha;
                    (b0, a1, a2) = (alpha / a0, -2 * Math.Cos(w) / a0, (1 - alpha) / a0);
                }
                seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                double x = seed / 2147483648.0 - 1, y = b0 * (x - x2) - a1 * y1 - a2 * y2;
                (x2, x1, y2, y1) = (x1, x, y1, y);
                double env = t < .72 ? Math.Pow(t / .72, 2) : Math.Pow((1 - t) / .28, 1.6);
                Add(start + i, y * env * gain, panFrom + (panTo - panFrom) * t);
            }
        }

        /// <summary>Ajoute la pièce (quatre échos rebouclés par côté, puis deux diffuseurs) et rend les échantillons.</summary>
        public short[] Mix(double room)
        {
            var wetLeft = Room(_left, 0);
            var wetRight = Room(_right, 23);
            var pcm = new short[_left.Length * 2];
            int fade = Rate / 50;
            for (int i = 0; i < _left.Length; i++)
            {
                double end = Math.Min(1, (double)(_left.Length - 1 - i) / fade);
                pcm[i * 2] = Sample((_left[i] + room * wetLeft[i]) * end);
                pcm[i * 2 + 1] = Sample((_right[i] + room * wetRight[i]) * end);
            }
            return pcm;
        }

        private static short Sample(double v) => (short)(Math.Clamp(v, -1, 1) * 32000);

        private static double[] Room(double[] dry, int spread)
        {
            var wet = new double[dry.Length];
            foreach (int size in new[] { 1116, 1277, 1422, 1617 })
            {
                var echo = new double[size + spread];
                double soft = 0;
                for (int i = 0, k = 0; i < dry.Length; i++, k = k + 1 == echo.Length ? 0 : k + 1)
                {
                    double back = echo[k];
                    soft += .55 * (back - soft);   // chaque écho perd un peu d'aigu
                    echo[k] = dry[i] + soft * .76;
                    wet[i] += back * .5;
                }
            }
            foreach (int size in new[] { 556, 225 })
            {
                var line = new double[size + spread];
                for (int i = 0, k = 0; i < wet.Length; i++, k = k + 1 == line.Length ? 0 : k + 1)
                {
                    double back = line[k], v = wet[i];
                    line[k] = v + back * .5;
                    wet[i] = back - v * .5;
                }
            }
            return wet;
        }
    }
}
