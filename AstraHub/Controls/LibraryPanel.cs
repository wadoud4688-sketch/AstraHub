using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace AstraHub.Controls;

/// <summary>Conserve le défilement en pixels du ScrollViewer et ne crée que les rangées proches.</summary>
public sealed class LibraryPanel : VirtualizingPanel
{
    // Dimensions des modèles GameCard et GameRow, marges comprises.
    public bool Rows { get; set; }
    // 230 couvre l’image et sa marge. Les deux légendes dépendent de la police et du DPI.
    private double _measuredHeight;
    private double RowHeight => Math.Max(_measuredHeight, Rows ? 78 : 230);
    private int _columns = 1;
    private ScrollViewer? _scroll;
    // MeasureOverride précède Loaded lors du retour dans Jeux. Ne pas recréer les
    // premières rangées pour les jeter dès que le ScrollViewer est reconnecté.
    private double _lastViewport = 900;
    private double _lastOffset;

    public LibraryPanel()
    {
        Loaded += (_, _) =>
        {
            for (DependencyObject? p = this; p != null; p = VisualTreeHelper.GetParent(p))
                if (p is ScrollViewer scroll)
                {
                    _scroll = scroll;
                    scroll.ScrollChanged += OnScroll;
                    InvalidateMeasure();
                    break;
                }
        };
        Unloaded += (_, _) =>
        {
            if (_scroll != null) _scroll.ScrollChanged -= OnScroll;
            _scroll = null;
        };
    }

    private void OnScroll(object sender, ScrollChangedEventArgs e)
    {
        // Les cartes déjà faites glissent sans calcul : rien à refaire tant qu'aucune rangée n'entre ni ne sort.
        if (e.ViewportHeightChange != 0 || e.VerticalChange != 0 && Shown(e.VerticalOffset, e.ViewportHeight) != _shown) InvalidateMeasure();
    }

    private (int First, int End) _shown;
    private int _count;

    /// <summary>Rangées à l'écran, plus une de chaque côté.</summary>
    private (int First, int End) Shown(double offset, double viewport)
    {
        int rows = (_count + _columns - 1) / _columns;
        double top = Math.Clamp(offset, 0, Math.Max(0, rows * RowHeight - viewport));
        return (Math.Max(0, (int)(top / RowHeight) - 1) * _columns, Math.Min(_count, ((int)Math.Ceiling((top + viewport) / RowHeight) + 1) * _columns));
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        base.OnItemsChanged(sender, args);
        if (args.ItemUICount > 0)
        {
            var pos = args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Move
                ? args.OldPosition : args.Position;
            RemoveInternalChildRange(pos.Index, args.ItemUICount);
        }
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var owner = ItemsControl.GetItemsOwner(this);
        int count = owner.Items.Count;
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : 156;
        _columns = Rows ? 1 : Math.Max(1, (int)(width / 156));
        int rows = (count + _columns - 1) / _columns;
        if (_scroll is { ViewportHeight: > 0 })
        {
            _lastViewport = _scroll.ViewportHeight;
            _lastOffset = _scroll.VerticalOffset;
        }
        _count = count;
        var (first, end) = _shown = Shown(_lastOffset, _lastViewport);

        var children = InternalChildren;
        var generator = ItemContainerGenerator;
        for (int i = children.Count - 1; i >= 0; --i)
        {
            var position = new GeneratorPosition(i, 0);
            int index = generator.IndexFromGeneratorPosition(position);
            if (index >= first && index < end || children[i].IsKeyboardFocusWithin) continue;
            generator.Remove(position, 1);
            RemoveInternalChildRange(i, 1);
        }
        if (first < end)
        {
            var start = generator.GeneratorPositionFromIndex(first);
            int child = start.Offset == 0 ? start.Index : start.Index + 1;
            using var batch = generator.StartAt(start, GeneratorDirection.Forward, true);
            for (int index = first; index < end; index++, child++)
            {
                var element = (UIElement)generator.GenerateNext(out bool created);
                if (created)
                {
                    InsertInternalChild(child, element);
                    generator.PrepareItemContainer(element);
                }
                element.Measure(new Size(Rows ? width : 156, double.PositiveInfinity));
                _measuredHeight = Math.Max(_measuredHeight, element.DesiredSize.Height);
            }
        }
        return new Size(width, rows * RowHeight);
    }

    protected override Size ArrangeOverride(Size size)
    {
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            int index = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            InternalChildren[i].Arrange(new Rect(index % _columns * 156, index / _columns * RowHeight,
                Rows ? size.Width : 156, RowHeight));
        }
        return size;
    }

    protected override void BringIndexIntoView(int index)
    {
        if (index < 0 || index >= ItemsControl.GetItemsOwner(this).Items.Count) return;
        BringIntoView(new Rect(0, index / _columns * RowHeight, 1, RowHeight));
    }
}
