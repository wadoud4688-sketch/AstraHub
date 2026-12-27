using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using AstraHub.Services;

namespace AstraHub.Controls;

/// <summary>Progression en deux mots, à côté de sa barre : « 43 % » pour l'histoire, « ★ 5/21 » pour les succès d'un jeu qui ne dit rien de son histoire.</summary>
public sealed class StoryLabel : TextBlock
{
    public static readonly DependencyProperty StoryProperty = DependencyProperty.Register(nameof(Story), typeof(Story), typeof(StoryLabel),
        new PropertyMetadata(null, (d, _) => ((StoryLabel)d).Show()));
    public Story? Story { get => (Story?)GetValue(StoryProperty); set => SetValue(StoryProperty, value); }

    public StoryLabel() => Visibility = Visibility.Collapsed;

    private void Show()
    {
        Inlines.Clear();
        Visibility = Story is { Shown: true } ? Visibility.Visible : Visibility.Collapsed;
        if (Story is not { Shown: true } story) return;
        if (story.Trophies)
        {
            var star = new Run("\uE735") { FontSize = FontSize * .82 };
            star.SetResourceReference(TextElement.FontFamilyProperty, "IconFont");
            star.SetResourceReference(TextElement.ForegroundProperty, "Accent2");
            Inlines.Add(star);
        }
        Inlines.Add(new Run((story.Trophies ? " " : "") + story.Short));
    }
}
