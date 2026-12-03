using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ENVIT_Control.Services;

/// <summary>
/// Text is not dragged out of an input box and not dropped into one (Plan D39, Instruction v00.03.06). A box of
/// this program selects its text when it gets the focus, so a press and a move on it would start the drag and drop
/// of WPF and carry the value into the next box. One place turns that off for every text box of the program,
/// those added later too. Copy and paste by key or menu stay.
/// </summary>
public static class TextDragDrop
{
    private static int _disabled;
    private static WeakReference<TextBoxBase>? _pressedBox;
    private static Point _pressedAt;

    /// <summary>Call once when the program starts. More calls do nothing.</summary>
    public static void Disable()
    {
        if (Interlocked.Exchange(ref _disabled, 1) != 0)
        {
            return;
        }

        EventManager.RegisterClassHandler(typeof(TextBoxBase), UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnPress), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(TextBoxBase), DataObject.CopyingEvent, new DataObjectCopyingEventHandler(OnCopying), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(TextBoxBase), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(PasswordBox), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded), handledEventsToo: true);
    }

    /// <summary>Where the button went down: a cancelled drag starts its selection there.</summary>
    internal static void RememberPress(TextBoxBase box, Point at)
    {
        _pressedBox = new WeakReference<TextBoxBase>(box);
        _pressedAt = at;
    }

    /// <summary>The caret position a click at the point gives: before the character under the left half, after
    /// it under the right half.</summary>
    internal static int CaretIndexAt(TextBox box, Point at)
    {
        int index = box.GetCharacterIndexFromPoint(at, snapToText: true);
        if (index < 0)
        {
            return box.CaretIndex;
        }

        double left = box.GetRectFromCharacterIndex(index).X;
        double right = box.GetRectFromCharacterIndex(index, trailingEdge: true).X;
        return at.X > (left + right) / 2 ? index + 1 : index;
    }

    private static void OnPress(object sender, MouseButtonEventArgs e)
    {
        var box = (TextBoxBase)sender;
        RememberPress(box, e.GetPosition(box));
    }

    /// <summary>WPF asks for the data when a drag starts, and when text is copied. Only the drag is refused. The
    /// move of the mouse then selects as usual; the caret goes to where the button went down, or the selection
    /// would start at the old one.</summary>
    private static void OnCopying(object sender, DataObjectCopyingEventArgs e)
    {
        if (!e.IsDragDrop)
        {
            return;
        }

        e.CancelCommand();
        if (sender is TextBox box && _pressedBox is not null && _pressedBox.TryGetTarget(out TextBoxBase? pressed) && ReferenceEquals(pressed, box))
        {
            box.Select(CaretIndexAt(box, _pressedAt), 0);
        }
    }

    /// <summary>The default style of WPF lets a text box take dropped text. A value on the box itself comes
    /// before the style.</summary>
    private static void OnLoaded(object sender, RoutedEventArgs e) => ((UIElement)sender).AllowDrop = false;
}
