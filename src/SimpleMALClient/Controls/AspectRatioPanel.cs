using Windows.Foundation;
using Microsoft.UI.Xaml.Controls;

namespace SimpleMALClient.Controls;

/// <summary>
/// Takes the width it's given and makes itself Ratio times as tall, like CSS aspect-ratio.
/// Every child is stretched over the whole area (stack them like position: absolute; inset: 0).
/// </summary>
public sealed partial class AspectRatioPanel : Panel
{
    /// <summary>Height divided by width. MAL posters are about 225 × 318, so 1.41.</summary>
    public double Ratio { get; set; } = 1.41;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 150 : availableSize.Width;
        var size = new Size(width, width * Ratio);
        foreach (var child in Children) child.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children) child.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
        return finalSize;
    }
}
