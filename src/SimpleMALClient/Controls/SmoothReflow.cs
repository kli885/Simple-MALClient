using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using SimpleMALClient.ViewModels;

namespace SimpleMALClient.Controls;

/// <summary>
/// For when a GridView of cards gets wider or narrower and the cards move between rows: keeps your place in the
/// list, and makes the cards slide to their new spots instead of jumping there. Turn it on in XAML with
/// <c>controls:SmoothReflow.IsEnabled="True"</c> on the GridView.
/// </summary>
/// <remarks>
/// <para>
/// Keeping your place: with fewer columns every card ends up further down, but the grid stays scrolled as far as
/// it was, so it would show quite different cards. This scrolls it so that one card stays at the same height on
/// screen: the one opened last if it's in view, otherwise the first one that is.
/// </para>
/// <para>
/// Sliding works like CSS <c>transition: transform</c>: each card's composition visual gets an "implicit
/// animation", so whenever layout moves the card, the compositor animates from the old spot to the new one.
/// The catch is that the grid also moves cards for reasons that shouldn't animate: it creates them, and
/// while scrolling it reuses ("recycles") a card that scrolled off the top for an item coming in at the
/// bottom. So a card's animation is switched off whenever it is given an item, and back on only once it
/// has been drawn in its new place.
/// </para>
/// <para>
/// That covers cards added, removed or sorted. When the number of columns changes, the grid scrolls as well, which
/// would make the cards fly in from far away (and many were only just created), so then each card is told where on
/// screen to slide from.
/// </para>
/// </remarks>
public sealed class SmoothReflow
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(SmoothReflow), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(GridView grid) => (bool)grid.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(GridView grid, bool value) => grid.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        // It's only ever set once, in XAML, so there's no need to be able to turn it off again.
        if (d is GridView grid && (bool)e.NewValue) _ = new SmoothReflow(grid);
    }

    private readonly GridView _grid;
    private readonly SynchronizationContext _ui = SynchronizationContext.Current!; // does nothing once the window has closed
    private ScrollViewer? _scroller;
    private double _width;  // the grid's width and scroll position before the change being handled
    private double _offset;
    private Move? _move;

    private SmoothReflow(GridView grid)
    {
        _grid = grid;
        grid.ContainerContentChanging += Grid_ContainerContentChanging;
        grid.SizeChanged += Grid_SizeChanged;
    }

    // ---- Keeping your place ----

    /// <summary>Where the cards are for one width and scroll position. They all have the same size.</summary>
    private readonly record struct Arrangement(int Columns, double Left, double Top, double CardWidth, double CardHeight)
    {
        public double Y(int index) => Top + index / Columns * CardHeight;
        public Vector2 Position(int index) => new((float)(Left + index % Columns * CardWidth), (float)Y(index));
    }

    /// <summary>A change in the number of columns.</summary>
    private sealed record Move(Arrangement From, Arrangement To, int Anchor)
    {
        /// <summary>How far a card's old spot on screen is from its new one.</summary>
        public Vector3 Distance(int index) => new(From.Position(index) - To.Position(index), 0);
    }

    private Arrangement Arrange(double width, double offset, double cardWidth, double cardHeight)
    {
        var room = width - _grid.Padding.Left - _grid.Padding.Right;
        var columns = Math.Max(1, (int)(room / cardWidth));
        var left = _grid.Padding.Left + (room - columns * cardWidth) / 2; // the rows are centred
        return new Arrangement(columns, left, _grid.Padding.Top - offset, cardWidth, cardHeight);
    }

    private void Scroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        // A wider grid makes a shorter list, which can itself move the scroll position, and this runs before
        // Grid_SizeChanged then. That needs to know where it was before, so only note it down afterwards.
        _ui.Post(_ =>
        {
            if (_move is null) _offset = _scroller!.VerticalOffset;
        }, null);
    }

    private void Grid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var (oldWidth, newWidth) = (_width, e.NewSize.Width);
        _width = newWidth;
        if (_scroller is null)
        {
            _scroller = FindScroller(_grid);
            if (_scroller is not null) _scroller.ViewChanged += Scroller_ViewChanged;
            return;
        }
        if (oldWidth == 0) return;
        // A page can move its controls around when it gets narrower, which then changes the grid's height too.
        // That's still the same move, so do it again with the new height. Otherwise only the width matters.
        var sameMove = oldWidth == newWidth ? _move : null;
        if (oldWidth == newWidth && sameMove is null) return;
        if (_grid.ItemsPanelRoot is not ItemsWrapGrid panel) return;
        if (panel.Children.OfType<GridViewItem>().FirstOrDefault(c => c.ActualHeight > 0) is not { } card) return;

        var cardWidth = card.ActualWidth + card.Margin.Left + card.Margin.Right;
        var cardHeight = card.ActualHeight + card.Margin.Top + card.Margin.Bottom;
        var from = sameMove?.From ?? Arrange(oldWidth, _offset, cardWidth, cardHeight);
        var to = Arrange(newWidth, 0, cardWidth, cardHeight);
        if (from.Columns == to.Columns) return;

        // Stay at the same height on screen, or as near to it as shows the whole card.
        var anchor = sameMove?.Anchor ?? Anchor(from);
        var lowest = Math.Max(0, _grid.ActualHeight - cardHeight);
        var offset = to.Y(anchor) - Math.Clamp(from.Y(anchor), 0, lowest);
        var rows = (_grid.Items.Count + to.Columns - 1) / to.Columns;
        var longest = rows * cardHeight + _grid.Padding.Top + _grid.Padding.Bottom - _grid.ActualHeight;
        offset = Math.Clamp(offset, 0, Math.Max(0, longest));

        _offset = offset;
        _move = new Move(from, to with { Top = to.Top - offset }, anchor);
        foreach (var container in panel.Children.OfType<GridViewItem>())
            SlideInto(container, _grid.IndexFromContainer(container));
        _scroller.ChangeView(null, offset, null, disableAnimation: true);
        AfterTwoFrames(_grid, () =>
        {
            _move = null;
            _offset = _scroller.VerticalOffset;
        });
    }

    /// <summary>The card to keep in place: the one opened last if any of it is in view, else the first whole one.</summary>
    private int Anchor(Arrangement before)
    {
        if (DetailsPanel.LastShown is { } item && _grid.Items.IndexOf(item) is var index and >= 0 &&
            before.Y(index) > -before.CardHeight && before.Y(index) < _grid.ActualHeight)
            return index;
        var row = Math.Max(0, (int)Math.Ceiling(-before.Top / before.CardHeight));
        return Math.Clamp(row * before.Columns, 0, Math.Max(0, _grid.Items.Count - 1));
    }

    private static ScrollViewer? FindScroller(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as ScrollViewer ?? FindScroller(child)) is { } found) return found;
        }
        return null;
    }

    // ---- Sliding ----

    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(300);
    private const string Translation = "Translation"; // like CSS translate: added to where layout puts the card

    private static ImplicitAnimationCollection? _animations;

    private void Grid_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        var container = args.ItemContainer;
        TurnOff(container);
        if (args.InRecycleQueue) return;

        if (_move is not null) SlideInto(container, args.ItemIndex);
        else TurnOnSoon(container);
    }

    /// <summary>Slides a card to its new spot from where it was on screen before the grid changed.</summary>
    private void SlideInto(SelectorItem container, int index)
    {
        TurnOff(container);
        TurnOnSoon(container);
        if (index < 0 || _move is not { } move) return;

        ElementCompositionPreview.SetIsTranslationEnabled(container, true);
        var visual = ElementCompositionPreview.GetElementVisual(container);
        var slide = visual.Compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0f, move.Distance(index));
        slide.InsertKeyFrame(1f, Vector3.Zero, Easing(visual.Compositor));
        slide.Duration = Duration;
        visual.StartAnimation(Translation, slide);
    }

    private static void TurnOff(SelectorItem container)
    {
        var visual = ElementCompositionPreview.GetElementVisual(container);
        visual.ImplicitAnimations = null;
        Pending.Remove(container);
        if (visual.Properties.TryGetVector3(Translation, out _) == CompositionGetValueStatus.Succeeded)
        {
            visual.StopAnimation(Translation);
            visual.Properties.InsertVector3(Translation, Vector3.Zero);
        }
    }

    private static void TurnOnSoon(SelectorItem container)
    {
        // This runs during a layout pass, before the card is placed. Wait two frames: the rest of this one
        // (where layout places it and it is drawn) and the next, so that placement is done before animating.
        AfterTwoFrames(container, () =>
        {
            var visual = ElementCompositionPreview.GetElementVisual(container);
            visual.ImplicitAnimations = GetAnimations(visual.Compositor);
        });
    }

    /// <summary>What's waiting, for which control, with how many frames are left to wait.</summary>
    private static readonly Dictionary<Control, (int Frames, Action Action)> Pending = [];
    private static bool _hooked;

    /// <summary>Replaces anything already waiting for the same control.</summary>
    private static void AfterTwoFrames(Control control, Action action)
    {
        Pending[control] = (2, action);
        if (_hooked) return;
        CompositionTarget.Rendering += OnRendering;
        _hooked = true;
    }

    private static void OnRendering(object? sender, object e)
    {
        foreach (var (control, (frames, action)) in Pending.ToList())
        {
            if (frames > 1)
            {
                Pending[control] = (frames - 1, action);
                continue;
            }
            Pending.Remove(control);
            action();
        }

        if (Pending.Count > 0) return;
        CompositionTarget.Rendering -= OnRendering;
        _hooked = false;
    }

    private static CompositionEasingFunction Easing(Compositor compositor) =>
        // Fluent's "decelerate" curve: starts quick, settles gently into place.
        compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));

    private static ImplicitAnimationCollection GetAnimations(Compositor compositor)
    {
        if (_animations != null) return _animations;

        var offset = compositor.CreateVector3KeyFrameAnimation();
        offset.Target = nameof(Visual.Offset);
        offset.InsertExpressionKeyFrame(1f, "this.FinalValue", Easing(compositor)); // from wherever it is now to the new spot
        offset.Duration = Duration;

        _animations = compositor.CreateImplicitAnimationCollection();
        _animations[nameof(Visual.Offset)] = offset;
        return _animations;
    }
}
