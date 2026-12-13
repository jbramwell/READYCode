// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;
using System.Windows.Media;
using ReadyCode.Git;

namespace ReadyCode.Views;

/// <summary>
/// Draws one row of the Source Control Graph: the lanes crossing it and, for a commit row, the
/// commit's dot. Rows sit directly on top of each other, so the lines join up into the graph.
/// </summary>
public sealed class GitGraphCell : FrameworkElement
{
    #region Constants

    /// <summary>The width of one lane column.</summary>
    public const double LaneWidth = 11;

    private const double DotRadius = 3.5;
    private const double LineThickness = 1.5;

    #endregion

    #region Dependency Properties

    /// <summary>The commit row to draw; null for a row under an expanded commit.</summary>
    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(
        nameof(Row), typeof(GitGraphRow), typeof(GitGraphCell),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>For a row under an expanded commit, the lanes to draw straight down.</summary>
    public static readonly DependencyProperty LanesProperty = DependencyProperty.Register(
        nameof(Lanes), typeof(IReadOnlyList<GitGraphLane>), typeof(GitGraphCell),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>How many lane columns wide the cell is.</summary>
    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns), typeof(int), typeof(GitGraphCell),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Whether the commit is the checked-out one: its dot is drawn as a ring.</summary>
    public static readonly DependencyProperty IsHeadProperty = DependencyProperty.Register(
        nameof(IsHead), typeof(bool), typeof(GitGraphCell),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    #endregion

    #region Private Fields

    // The lane colors, in turn - VS Code's graph colors, with its current-branch blue first.
    private static readonly Pen[] Pens = new[] { "#4AA1F3", "#FFB000", "#DC267F", "#40B0A6", "#B66DFF", "#E07A2E" }
        .Select(c =>
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c));
            brush.Freeze();
            var pen = new Pen(brush, LineThickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            return pen;
        })
        .ToArray();

    #endregion

    #region Public Properties

    /// <summary>Gets or sets the commit row to draw.</summary>
    public GitGraphRow? Row
    {
        get => (GitGraphRow?)GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    /// <summary>Gets or sets the lanes to draw straight down, for a row under an expanded commit.</summary>
    public IReadOnlyList<GitGraphLane>? Lanes
    {
        get => (IReadOnlyList<GitGraphLane>?)GetValue(LanesProperty);
        set => SetValue(LanesProperty, value);
    }

    /// <summary>Gets or sets how many lane columns wide the cell is.</summary>
    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    /// <summary>Gets or sets whether the commit is the checked-out one.</summary>
    public bool IsHead
    {
        get => (bool)GetValue(IsHeadProperty);
        set => SetValue(IsHeadProperty, value);
    }

    #endregion

    #region Protected Methods

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize) =>
        new(Math.Max(Columns, Row?.Width ?? 0) * LaneWidth + 4, 0);

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        double h = ActualHeight;
        if (h <= 0) return;

        if (Row is not { } row)
        {
            foreach (var lane in Lanes ?? [])
                dc.DrawLine(PenFor(lane.Color), new Point(X(lane.Column), 0), new Point(X(lane.Column), h));
            return;
        }

        double mid = h / 2;
        double dot = X(row.Column);
        foreach (var line in row.Lines)
        {
            var pen = PenFor(line.Color);
            double from = X(line.From), to = X(line.To);
            switch (line.Part)
            {
                case GitGraphLinePart.Through:
                    DrawCurve(dc, pen, new Point(from, 0), new Point(to, h));
                    break;
                case GitGraphLinePart.Top:
                    // Stops at the dot's edge, so a ring stays hollow.
                    DrawCurve(dc, pen, new Point(from, 0), new Point(dot, mid - DotRadius));
                    break;
                case GitGraphLinePart.Bottom:
                    DrawCurve(dc, pen, new Point(dot, mid + DotRadius), new Point(to, h));
                    break;
            }
        }

        var dotPen = PenFor(row.Color);
        var center = new Point(dot, mid);
        bool isMerge = row.Lines.Count(l => l.Part == GitGraphLinePart.Bottom) > 1;
        if (IsHead)
        {
            dc.DrawEllipse(null, dotPen, center, DotRadius, DotRadius);
        }
        else if (isMerge)
        {
            dc.DrawEllipse(null, dotPen, center, DotRadius, DotRadius);
            dc.DrawEllipse(dotPen.Brush, null, center, 1.5, 1.5);
        }
        else
        {
            dc.DrawEllipse(dotPen.Brush, null, center, DotRadius + 0.5, DotRadius + 0.5);
        }
    }

    #endregion

    #region Private Methods

    private static double X(int column) => column * LaneWidth + LaneWidth / 2 + 2;

    private static Pen PenFor(int color) => Pens[color % Pens.Length];

    // A straight line when both ends are in the same column; otherwise an S-curve that leaves and
    // arrives vertically.
    private static void DrawCurve(DrawingContext dc, Pen pen, Point start, Point end)
    {
        if (Math.Abs(start.X - end.X) < 0.5)
        {
            dc.DrawLine(pen, start, end);
            return;
        }

        double midY = (start.Y + end.Y) / 2;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(start, isFilled: false, isClosed: false);
            ctx.BezierTo(new Point(start.X, midY), new Point(end.X, midY), end, isStroked: true, isSmoothJoin: false);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }

    #endregion
}
