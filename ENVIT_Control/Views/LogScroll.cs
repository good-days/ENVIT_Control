using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;

namespace ENVIT_Control.Views;

/// <summary>
/// Scroll position of a log list (Plan D29): the lines the user looks at stay where they are while lines arrive.
/// Only a list that shows its last line follows the newest line; a list scrolled away from the end is held, also
/// when the oldest line is dropped at the capacity of the log.
/// </summary>
/// <remarks>
/// The position is set through the <see cref="ScrollViewer"/>, after the list has laid the change out.
/// <see cref="ListBox.ScrollIntoView"/> called from the change of the collection, before that layout, moved the
/// list to its first line (reported by the developer and reproduced, Instruction v00.01.05 section 2).
/// </remarks>
public sealed class LogScroll
{
    // Offsets of the list are counted in lines (ScrollViewer.CanContentScroll).
    private const double HalfLine = 0.5;

    private readonly ListBox _list;
    private readonly INotifyCollectionChanged _lines;
    private ScrollViewer? _scroll;
    private double? _requestedOffset;

    private LogScroll(ListBox list, INotifyCollectionChanged lines)
    {
        _list = list;
        _lines = lines;
        _lines.CollectionChanged += OnLinesChanged;
        _list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
    }

    /// <summary>True while the list shows its last line and goes on with the newest line.</summary>
    public bool IsFollowing { get; private set; } = true;

    public static LogScroll Attach(ListBox list, INotifyCollectionChanged lines)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(lines);
        return new LogScroll(list, lines);
    }

    public void Detach()
    {
        _lines.CollectionChanged -= OnLinesChanged;
        _list.RemoveHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
    }

    /// <summary>The scroll viewer reports after every layout that changed its offset, its content or its size.</summary>
    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource is not ScrollViewer scroll || !ReferenceEquals(scroll.TemplatedParent, _list))
        {
            return;
        }

        _scroll = scroll;
        if (e.VerticalChange != 0)
        {
            _requestedOffset = null;
        }

        if (scroll.VerticalOffset >= scroll.ScrollableHeight - HalfLine)
        {
            IsFollowing = true;
        }
        else if (e.VerticalChange != 0 && e.ViewportHeightChange == 0)
        {
            // Moved away from the end: by the user, or held in place below.
            IsFollowing = false;
        }
        else if (IsFollowing)
        {
            // Lines were added below the last line in view, or the list changed its height.
            scroll.ScrollToBottom();
        }
    }

    /// <summary>
    /// A line dropped above the lines in view moves every line up by one: the offset goes back by as much, so the
    /// same lines stay in view.
    /// </summary>
    private void OnLinesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            _requestedOffset = null;
            return;
        }

        if (e.Action != NotifyCollectionChangedAction.Remove || IsFollowing || _scroll is not { CanContentScroll: true } scroll
            || e.OldItems is not { Count: > 0 } removed)
        {
            return;
        }

        // Several lines can change before the next layout: the offset asked for last counts, not the offset shown.
        double offset = _requestedOffset ?? scroll.VerticalOffset;
        if (e.OldStartingIndex >= offset)
        {
            return;
        }

        double held = Math.Max(0, offset - removed.Count);
        if (held != offset)
        {
            _requestedOffset = held;
            scroll.ScrollToVerticalOffset(held);
        }
    }
}
