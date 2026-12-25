using SimpleMALClient.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace SimpleMALClient.Controls;

/// <summary>One card in a <see cref="MediaStrip"/>: the title plus a short line under it.</summary>
public sealed record StripEntry(MediaItem Item, string? Caption);

/// <summary>A horizontally scrolling row of small poster cards (Related, Recommended by users).</summary>
public sealed partial class MediaStrip : UserControl
{
    /// <summary>Raised when a card is clicked.</summary>
    public event EventHandler<MediaItem>? ItemInvoked;

    public MediaStrip()
    {
        InitializeComponent();
    }

    public int Count => (Cards.ItemsSource as IReadOnlyList<StripEntry>)?.Count ?? 0;

    public void SetItems(IEnumerable<StripEntry> entries)
    {
        var items = entries.ToList();
        // Same cards as before (a saved copy was just refreshed): leave them, and the scroll position, alone.
        if (Cards.ItemsSource is List<StripEntry> current && current.SequenceEqual(items)) return;
        Cards.ItemsSource = items;
        Scroller.ChangeView(0, null, null, disableAnimation: true);
        UpdateArrows();
    }

    /// <summary>Scrolls to a title's card if it's not in view, including whatever the strip itself is in.</summary>
    public void BringIntoView(MediaItem item)
    {
        var entry = (Cards.ItemsSource as IEnumerable<StripEntry>)?.FirstOrDefault(e => e.Item == item);
        if (entry is not null) (Cards.ContainerFromItem(entry) as UIElement)?.StartBringIntoView();
    }

    private void Card_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is StripEntry entry)
            ItemInvoked?.Invoke(this, entry.Item);
    }

    // Scroll by most of a "page", keeping one card's worth of overlap so you don't lose your place.
    private void Prev_Click(object sender, RoutedEventArgs e) =>
        Scroller.ChangeView(Math.Max(0, Scroller.HorizontalOffset - PageStep), null, null);

    private void Next_Click(object sender, RoutedEventArgs e) =>
        Scroller.ChangeView(Math.Min(Scroller.ScrollableWidth, Scroller.HorizontalOffset + PageStep), null, null);

    private double PageStep => Math.Max(118, Scroller.ViewportWidth - 118);

    private void Scroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) => UpdateArrows();
    private void Scroller_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateArrows();
    private void Cards_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateArrows();

    private void Scroller_PointerEntered(object sender, PointerRoutedEventArgs e) => HideScrollBarArrows();

    private void UpdateArrows()
    {
        PrevButton.Visibility = Ui.VisibleIf(Scroller.HorizontalOffset > 1);
        NextButton.Visibility = Ui.VisibleIf(Scroller.HorizontalOffset < Scroller.ScrollableWidth - 1);
        HideScrollBarArrows();
    }

    private bool _scrollBarArrowsHidden;

    /// <summary>
    /// Removes the little arrow buttons at each end of the scrollbar (the ‹ › overlay buttons do that job).
    /// The scrollbar's template only fades them in and out, so there's no style setting for this: we find
    /// them by name once the scrollbar has been built and shrink them to zero width, which lets the track use the space.
    /// They must stay Visible: the scrollbar subtracts the arrows' ActualWidth when it works out how far the
    /// thumb can travel, and a Collapsed element keeps its old ActualWidth, so the thumb would stop short.
    /// </summary>
    private void HideScrollBarArrows()
    {
        if (_scrollBarArrowsHidden) return;
        var found = 0;
        foreach (var element in Descendants(Scroller))
        {
            if (element is FrameworkElement { Name: "HorizontalSmallDecrease" or "HorizontalSmallIncrease" } arrow)
            {
                arrow.Width = 0;
                arrow.MinWidth = 0;
                arrow.IsHitTestVisible = false;
                found++;
            }
        }
        _scrollBarArrowsHidden = found == 2;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var grandchild in Descendants(child))
                yield return grandchild;
        }
    }
}
