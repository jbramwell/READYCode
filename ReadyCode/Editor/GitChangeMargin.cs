// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using ReadyCode.Git;

namespace ReadyCode.Editor;

/// <summary>
/// The narrow strip next to the text showing what's changed since the version Git has, as in
/// VS Code: a green bar for new lines, a blue bar for changed lines, and a red triangle where
/// lines were removed. Clicking a marker raises <see cref="ChangeClicked"/>; the host owns the
/// data and decides what a click does.
/// </summary>
public sealed class GitChangeMargin : AbstractMargin
{
    #region Private Fields

    private const double _width = 7;
    private const double _barWidth = 3;
    private const double _triangleSize = 5;

    private static readonly Brush _fallbackAdded    = Frozen(Color.FromRgb(0x48, 0x98, 0x5D));
    private static readonly Brush _fallbackModified = Frozen(Color.FromRgb(0x1B, 0x81, 0xA8));
    private static readonly Brush _fallbackDeleted  = Frozen(Color.FromRgb(0xC7, 0x4E, 0x39));

    private IReadOnlyList<GitLineChange> _changes = [];

    #endregion

    #region Public Properties

    /// <summary>
    /// Gets or sets the changes to show. Setting it redraws the margin.
    /// </summary>
    public IReadOnlyList<GitLineChange> Changes
    {
        get => _changes;
        set
        {
            _changes = value;
            Cursor = value.Count > 0 ? Cursors.Hand : null;
            InvalidateVisual();
        }
    }

    /// <summary>
    /// Occurs when the user clicks a change marker, carrying the change.
    /// </summary>
    public event EventHandler<GitLineChange>? ChangeClicked;

    #endregion

    #region Protected Methods

    /// <summary>
    /// Measures a fixed-width margin, wide enough for a bar or a deletion triangle plus a gap
    /// before the text.
    /// </summary>
    protected override Size MeasureOverride(Size availableSize) => new(_width, 0);

    /// <summary>
    /// Draws the markers for the visible lines.
    /// </summary>
    protected override void OnRender(DrawingContext drawingContext)
    {
        var textView = TextView;
        if (textView == null || !textView.VisualLinesValid) return;

        // Something has to be drawn everywhere for clicks to reach OnMouseDown (see BreakpointMargin).
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (_changes.Count == 0) return;

        var added    = Theme("ThemeGitGutterAdded", _fallbackAdded);
        var modified = Theme("ThemeGitGutterModified", _fallbackModified);
        var deleted  = Theme("ThemeGitGutterDeleted", _fallbackDeleted);

        foreach (VisualLine line in textView.VisualLines)
        {
            int lineNumber = line.FirstDocumentLine.LineNumber;
            double top = line.VisualTop - textView.VerticalOffset;

            foreach (var change in _changes)
            {
                if (change.Kind == GitLineChangeKind.Deleted)
                {
                    // At the boundary below the line the removed lines followed (above line 1
                    // when they were at the top).
                    double? y = change.StartLine == lineNumber ? top + line.Height
                              : change.StartLine == 0 && lineNumber == 1 ? top
                              : null;
                    if (y is { } edge)
                        drawingContext.DrawGeometry(deleted, null, Triangle(edge));
                }
                else if (lineNumber >= change.StartLine && lineNumber < change.StartLine + change.LineCount)
                {
                    var brush = change.Kind == GitLineChangeKind.Added ? added : modified;
                    drawingContext.DrawRectangle(brush, null, new Rect(1, top, _barWidth, line.Height));
                }
            }
        }
    }

    /// <summary>
    /// Hooks the text view's redraw events so markers follow scrolling and editing.
    /// </summary>
    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView != null)
        {
            oldTextView.VisualLinesChanged -= TextView_Changed;
            oldTextView.ScrollOffsetChanged -= TextView_Changed;
        }

        base.OnTextViewChanged(oldTextView, newTextView);

        if (newTextView != null)
        {
            newTextView.VisualLinesChanged += TextView_Changed;
            newTextView.ScrollOffsetChanged += TextView_Changed;
        }

        InvalidateVisual();
    }

    /// <summary>
    /// Raises <see cref="ChangeClicked"/> for a click on a marker.
    /// </summary>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        var textView = TextView;
        if (textView != null && textView.VisualLinesValid && _changes.Count > 0)
        {
            double clickY = e.GetPosition(this).Y;
            foreach (VisualLine line in textView.VisualLines)
            {
                double top = line.VisualTop - textView.VerticalOffset;
                if (clickY < top || clickY >= top + line.Height) continue;

                if (_changes.FirstOrDefault(c => c.Covers(line.FirstDocumentLine.LineNumber)) is { } change)
                {
                    ChangeClicked?.Invoke(this, change);
                    e.Handled = true;
                }
                break;
            }
        }

        base.OnMouseDown(e);
    }

    #endregion

    #region Private Methods

    private void TextView_Changed(object? sender, EventArgs e) => InvalidateVisual();

    // Theme colors are looked up as they're drawn, so switching themes takes effect at once.
    private Brush Theme(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    private static Geometry Triangle(double y)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(0, y - _triangleSize), isFilled: true, isClosed: true);
            ctx.LineTo(new Point(_triangleSize, y), isStroked: false, isSmoothJoin: false);
            ctx.LineTo(new Point(0, y + _triangleSize), isStroked: false, isSmoothJoin: false);
        }
        geometry.Freeze();
        return geometry;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    #endregion
}
