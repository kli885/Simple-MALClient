using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace SimpleMALClient.Controls;

/// <summary>
/// Makes the cards in a GridView slide to their new place when the grid gets wider or narrower and they
/// move between rows, instead of jumping there. Turn it on in XAML with
/// <c>controls:ReflowAnimation.IsEnabled="True"</c> on the GridView.
/// </summary>
/// <remarks>
/// Works like CSS <c>transition: transform</c>: each card's composition visual gets an "implicit
/// animation", so whenever layout moves the card, the compositor animates from the old spot to the new one.
/// The catch is that the grid also moves cards for reasons that shouldn't animate: it creates them, and
/// while scrolling it reuses ("recycles") a card that scrolled off the top for an item coming in at the
/// bottom. So a card's animation is switched off whenever it is given an item, and back on only once it
/// has been drawn in its new place.
/// </remarks>
public static class ReflowAnimation
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(ReflowAnimation), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(ListViewBase grid) => (bool)grid.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(ListViewBase grid, bool value) => grid.SetValue(IsEnabledProperty, value);

    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(300);

    private static ImplicitAnimationCollection? _animations;

    /// <summary>Cards waiting to get their animation back, with how many frames are left to wait.</summary>
    private static readonly Dictionary<SelectorItem, int> Pending = [];
    private static bool _hooked;

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListViewBase grid) return;
        grid.ContainerContentChanging -= Grid_ContainerContentChanging;
        if ((bool)e.NewValue) grid.ContainerContentChanging += Grid_ContainerContentChanging;
    }

    private static void Grid_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        var container = args.ItemContainer;
        ElementCompositionPreview.GetElementVisual(container).ImplicitAnimations = null;
        Pending.Remove(container);
        if (args.InRecycleQueue) return;

        // This runs during a layout pass, before the card is placed. Wait two frames: the rest of this one
        // (where layout places it and it is drawn) and the next, so that placement is done before animating.
        Pending[container] = 2;
        if (!_hooked)
        {
            CompositionTarget.Rendering += OnRendering;
            _hooked = true;
        }
    }

    private static void OnRendering(object? sender, object e)
    {
        foreach (var container in Pending.Keys.ToList())
        {
            if (--Pending[container] > 0) continue;
            Pending.Remove(container);
            var visual = ElementCompositionPreview.GetElementVisual(container);
            visual.ImplicitAnimations = GetAnimations(visual.Compositor);
        }

        if (Pending.Count == 0)
        {
            CompositionTarget.Rendering -= OnRendering;
            _hooked = false;
        }
    }

    private static ImplicitAnimationCollection GetAnimations(Compositor compositor)
    {
        if (_animations != null) return _animations;

        // Fluent's "decelerate" curve: starts quick, settles gently into place.
        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));
        var offset = compositor.CreateVector3KeyFrameAnimation();
        offset.Target = nameof(Visual.Offset);
        offset.InsertExpressionKeyFrame(1f, "this.FinalValue", easing); // from wherever it is now to the new spot
        offset.Duration = Duration;

        _animations = compositor.CreateImplicitAnimationCollection();
        _animations[nameof(Visual.Offset)] = offset;
        return _animations;
    }
}
