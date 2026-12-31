// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Debugger;
using Xunit;

namespace ReadyCode.Tests;

/// <summary>
/// Tests for <see cref="BreakpointStore"/>.
/// </summary>
public class BreakpointStoreTests
{
    #region Public Methods

    [Fact]
    public void Toggle_NoExistingBreakpoint_AddsEnabledBreakpoint()
    {
        var store = new BreakpointStore();
        var added = store.Toggle("main.bas", 100);

        Assert.NotNull(added);
        Assert.True(added.IsEnabled);
        Assert.Equal((ushort)100, added.LineNumber);
        Assert.Contains((ushort)100, store.EnabledLinesFor("main.bas"));
    }

    [Fact]
    public void Toggle_ExistingBreakpoint_RemovesIt()
    {
        var store = new BreakpointStore();
        store.Toggle("main.bas", 100);
        var result = store.Toggle("main.bas", 100);

        Assert.Null(result);
        Assert.Null(store.Find("main.bas", 100));
    }

    [Fact]
    public void Find_IsCaseInsensitiveOnFilePath()
    {
        var store = new BreakpointStore();
        store.Toggle("Main.bas", 100);

        Assert.NotNull(store.Find("main.BAS", 100));
    }

    [Fact]
    public void SetEnabled_DisablesWithoutRemoving()
    {
        var store = new BreakpointStore();
        store.Toggle("main.bas", 100);
        store.SetEnabled("main.bas", 100, false);

        Assert.False(store.Find("main.bas", 100)!.IsEnabled);
        Assert.Contains((ushort)100, store.DisabledLinesFor("main.bas"));
        Assert.DoesNotContain((ushort)100, store.EnabledLinesFor("main.bas"));
    }

    [Fact]
    public void Remove_DeletesBreakpoint()
    {
        var store = new BreakpointStore();
        store.Toggle("main.bas", 100);
        store.Remove("main.bas", 100);

        Assert.Null(store.Find("main.bas", 100));
    }

    [Fact]
    public void Remove_NonExistentBreakpoint_DoesNotThrow()
    {
        var store = new BreakpointStore();
        store.Remove("main.bas", 999); // should be a no-op
        Assert.Empty(store.Breakpoints);
    }

    [Fact]
    public void EnabledLinesFor_OnlyReturnsLinesFromTheGivenFile()
    {
        var store = new BreakpointStore();
        store.Toggle("main.bas", 100);
        store.Toggle("other.bas", 200);

        Assert.Equal(new ushort[] { 100 }, store.EnabledLinesFor("main.bas"));
    }

    [Fact]
    public void ReplaceAll_DiscardsPreviousBreakpointsAndAddsNewOnes()
    {
        var store = new BreakpointStore();
        store.Toggle("old.bas", 999);

        store.ReplaceAll(new[]
        {
            new Breakpoint { FilePath = "main.bas", LineNumber = 100, IsEnabled = true },
            new Breakpoint { FilePath = "main.bas", LineNumber = 200, IsEnabled = false },
        });

        Assert.Null(store.Find("old.bas", 999));
        Assert.Equal(2, store.Breakpoints.Count);
        Assert.Contains((ushort)100, store.EnabledLinesFor("main.bas"));
        Assert.Contains((ushort)200, store.DisabledLinesFor("main.bas"));
    }

    [Theory]
    [InlineData(1, true, 2)]   // before the first
    [InlineData(2, true, 4)]   // on one: moves to the next, not itself
    [InlineData(3, true, 4)]   // between two
    [InlineData(5, true, 2)]   // on the last: wraps to the first
    [InlineData(6, false, 5)]  // after the last
    [InlineData(4, false, 2)]  // on one: moves to the previous
    [InlineData(2, false, 5)]  // on the first: wraps to the last
    public void FindAdjacentDocumentLine_FindsNearestAndWraps(int current, bool forward, int expected)
    {
        var store = new BreakpointStore();
        store.Toggle("main.bas", 50); // set out of order
        store.Toggle("main.bas", 20);
        store.Toggle("main.bas", 40);
        store.SetEnabled("main.bas", 40, false); // disabled ones count too
        store.Toggle("main.bas", 99);  // its line no longer exists
        store.Toggle("other.bas", 30); // another file's
        var documentLines = Enumerable.Range(1, 6).ToDictionary(n => (ushort)(n * 10), n => n);

        Assert.Equal(expected, store.FindAdjacentDocumentLine("MAIN.bas", documentLines, current, forward));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FindAdjacentDocumentLine_HandlesOneOrNoBreakpoints(bool forward)
    {
        var store = new BreakpointStore();
        var documentLines = new Dictionary<ushort, int> { [10] = 1, [20] = 2 };
        store.Toggle("other.bas", 10);
        Assert.Null(store.FindAdjacentDocumentLine("main.bas", documentLines, 1, forward));

        store.Toggle("main.bas", 20);
        Assert.Equal(2, store.FindAdjacentDocumentLine("main.bas", documentLines, 2, forward));
    }

    [Fact]
    public void Clear_RemovesEveryBreakpoint()
    {
        var store = new BreakpointStore();
        store.Toggle("main.bas", 100);
        store.Toggle("other.bas", 200);
        store.Clear();

        Assert.Empty(store.Breakpoints);
    }

    #endregion
}
