using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraHub.Core;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>Niveaux lus en continu, hors du fil d'interface, tant que la page « Dolby Atmos » est affichée.</summary>
internal sealed class LiveSound : IDisposable
{
    /// <param name="State">Ce que fait le moteur d'AstraHub sur la sortie par défaut ; null s'il n'y tourne pas.</param>
    /// <param name="Peak">Niveau réel de la sortie (0 à 1), mesuré par Windows.</param>
    /// <param name="Playing">Un son sort depuis au moins une seconde et demie.</param>
    public sealed record Reading(string? DeviceId, SoundState? State, float Peak, bool Playing);

    private readonly Thread _thread;
    private volatile bool _stop;
    private volatile Reading _last = new(null, null, 0, false);
    public Reading Last => _last;
    /// <summary>Fenêtre réduite : plus personne ne regarde, deux lectures par seconde suffisent.</summary>
    public volatile bool Resting;

    public LiveSound()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Niveau du son", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private void Run()
    {
        Audio.Meter? meter = null;
        using var monitor = new SoundEngine.Monitor();
        long again = 0, since = 0;
        try
        {
            while (!_stop)
            {
                long now = Environment.TickCount64;
                // La sortie par défaut peut changer à tout moment (casque branché) : la bonne est reprise toutes les deux secondes.
                if (now >= again) { meter?.Dispose(); meter = new Audio.Meter(); again = now + 2000; }
                float peak = meter!.Peak();
                if (peak < 0) { peak = 0; again = Math.Min(again, now + 300); }
                since = peak > 0.0005f ? since == 0 ? now : since : 0;
                _last = new Reading(meter.DeviceId, monitor.Read(meter.DeviceId), peak, since != 0 && now - since > 1500);
                Thread.Sleep(Resting ? 500 : 20);
            }
        }
        catch (Exception e) { Log.Error("Niveau du son", e); }
        finally { meter?.Dispose(); }
    }

    public void Dispose() => _stop = true;
}

/// <summary>Barre de niveau en décibels (-60 à 0) : montée immédiate, descente douce. Seule une translation bouge : rien n'est redessiné.</summary>
internal sealed class LevelBar : Grid
{
    private readonly TranslateTransform _move = new();
    private readonly Border _fill;
    private double _shown = -60;
    private const double Low = -60;

    public LevelBar(string brush)
    {
        Height = 10;
        var track = new Border { CornerRadius = new CornerRadius(5) };
        track.SetResourceReference(Border.BackgroundProperty, "Raise2");
        _fill = new Border { CornerRadius = new CornerRadius(5), RenderTransform = _move };
        _fill.SetResourceReference(Border.BackgroundProperty, brush);
        Children.Add(track);
        Children.Add(_fill);
        SizeChanged += (_, e) => { Clip = new RectangleGeometry(new Rect(e.NewSize), 5, 5); Place(); };
    }

    /// <param name="level">De 0 à 1.</param>
    /// <param name="seconds">Temps écoulé depuis l'image précédente.</param>
    public void Show(double level, double seconds)
    {
        double db = level > 0 ? Math.Clamp(20 * Math.Log10(level), Low, 0) : Low;
        double next = db >= _shown ? db : Math.Max(db, _shown - 45 * seconds);
        if (Math.Abs(next - _shown) < 0.01) return;
        _shown = next;
        Place();
    }

    /// <summary>Niveau affiché, en décibels ; null quand rien ne joue.</summary>
    public double? Db => _shown > Low + 0.5 ? _shown : null;

    private void Place() => _move.X = -(1 - (_shown - Low) / -Low) * ActualWidth;
}
