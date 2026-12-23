using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SimpleMALClient.Controls;

/// <summary>
/// An invisible strip that shows the left-right resize cursor on hover.
/// (The cursor can only be set from inside a control's own class, hence this tiny subclass.)
/// </summary>
public sealed partial class SizerGrip : Grid
{
    public SizerGrip()
    {
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        Background = new SolidColorBrush(Colors.Transparent); // transparent, but still catches the mouse
    }
}
