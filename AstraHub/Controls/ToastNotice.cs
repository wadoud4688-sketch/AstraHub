using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace AstraHub.Controls;

/// <summary>Message local à la fenêtre. Un seul délai, réarmé à chaque message.</summary>
public sealed class ToastNotice : Border
{
    private readonly TextBlock _icon = new() { FontSize = 17, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _text = new() { FontSize = 13, LineHeight = 19, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12,0,0,0) };
    private readonly DispatcherTimer _timer = new();
    private int _revision;

    public ToastNotice()
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Bottom;
        MaxWidth = 640;
        Padding = new Thickness(17,12,17,12);
        CornerRadius = new CornerRadius(16);
        BorderThickness = new Thickness(1);
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        SetResourceReference(BackgroundProperty, "ToastBg");
        _icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        _text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        Child = new DockPanel { Children = { _icon, _text } };
        _timer.Tick += (_, _) => Expire();
        Unloaded += (_, _) => Reset();
    }

    internal void Show(string message, bool error)
    {
        _timer.Stop();
        _revision++;
        _icon.Text = error ? "\uE7BA" : "\uE946";
        _icon.SetResourceReference(TextBlock.ForegroundProperty, error ? "BadText" : "Accent2");
        SetResourceReference(BorderBrushProperty, error ? "BadLine" : "Stroke");
        _text.Text = message;
        AutomationProperties.SetLiveSetting(_text, error ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        Visibility = Visibility.Visible;
        PopupMotion.Enter(this);
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(_text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        _timer.Interval = TimeSpan.FromMilliseconds(error ? 6500 : 4000);
        _timer.Start();
    }

    internal void Expire()
    {
        _timer.Stop();
        int revision = _revision;
        PopupMotion.Exit(this, () => { if (revision == _revision) Reset(); });
    }

    private void Reset()
    {
        _revision++;
        _timer.Stop();
        BeginAnimation(OpacityProperty, null);
        Visibility = Visibility.Collapsed;
        _text.Text = "";
    }
}
