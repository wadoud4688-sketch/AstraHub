using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using AstraHub.Services;

namespace AstraHub.Controls;

/// <summary>
/// Barre de progression de l'histoire (ou des succès, pour un jeu qui ne dit rien de son histoire), remplie selon la part finie :
/// sous la pochette, et en plus grand sur la fiche du jeu.
/// Sans progression sûre, elle disparaît.
/// </summary>
public sealed class StoryBar : FrameworkElement
{
    public static readonly DependencyProperty StoryProperty = DependencyProperty.Register(nameof(Story), typeof(Story), typeof(StoryBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((StoryBar)d).Update()));
    public static readonly DependencyProperty TrackProperty = Brush(nameof(Track));
    public static readonly DependencyProperty FillProperty = Brush(nameof(Fill));
    public static readonly DependencyProperty FullProperty = Brush(nameof(Full));

    /// <summary>Part déjà montrée, de 0 à 1 : la barre se remplit quand on arrive sur un jeu.</summary>
    public static readonly DependencyProperty ShownProperty = DependencyProperty.Register(nameof(Shown), typeof(double), typeof(StoryBar), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Shown { get => (double)GetValue(ShownProperty); set => SetValue(ShownProperty, value); }

    private static DependencyProperty Brush(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(StoryBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Story? Story { get => (Story?)GetValue(StoryProperty); set => SetValue(StoryProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    /// <summary>Couleur d'une histoire terminée.</summary>
    public Brush? Full { get => (Brush?)GetValue(FullProperty); set => SetValue(FullProperty, value); }

    /// <summary>Affichée même à 0 % (fiche du jeu).</summary>
    public bool Always { get; set; }

    public StoryBar()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        SetResourceReference(TrackProperty, "Raise5");
        SetResourceReference(FillProperty, "AccentGradient");
        SetResourceReference(FullProperty, "Good");
    }

    private void Update() => Visibility = Story is { Total: > 0 } s && (Always || s.Shown) ? Visibility.Visible : Visibility.Collapsed;

    protected override void OnRender(DrawingContext dc)
    {
        if (Story is not { Total: > 0 } story || ActualWidth < 4 || ActualHeight < 1) return;
        double width = ActualWidth, height = ActualHeight, round = height / 2;
        dc.DrawRoundedRectangle(Track, null, new Rect(0, 0, width, height), round, round);
        if (story.Done > 0) dc.DrawRoundedRectangle(story.Finished ? Full : Fill, null, new Rect(0, 0, Math.Max(height, width * story.Share * Math.Clamp(Shown, 0, 1)), height), round, round);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>Lecteur d'écran : « Histoire : 43 % », « 5 succès sur 21 ».</summary>
    private sealed class Peer(StoryBar bar) : FrameworkElementAutomationPeer(bar)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ProgressBar;
        protected override string GetClassNameCore() => nameof(StoryBar);
        protected override string GetNameCore() => bar.Story is { } s ? s.Finished || s.Trophies ? s.Text : "Histoire : " + s.Text : "";
    }
}
