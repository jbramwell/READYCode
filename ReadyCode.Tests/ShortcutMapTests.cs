// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Shortcuts;
using Xunit;

namespace ReadyCode.Tests;

public class ShortcutMapTests
{
    [Fact]
    public void Default_HasTheCatalogDefaults()
    {
        Assert.Equal("Ctrl+S", ShortcutMap.Default.GetDisplayText("File.Save"));
        Assert.Equal("Ctrl+K Ctrl+O", ShortcutMap.Default.GetDisplayText("File.OpenFolder"));
        Assert.Equal("", ShortcutMap.Default.GetDisplayText("Git.Fetch"));
    }

    [Fact]
    public void Profile_ChangesOnlyTheCommandsItLists()
    {
        var map = new ShortcutMap(Profile(("File.Save", ["Ctrl+Alt+S"]), ("Git.Fetch", ["Ctrl+Shift+F12"])));

        Assert.Equal("Ctrl+Alt+S", map.GetDisplayText("File.Save"));
        Assert.Equal("Ctrl+Shift+F12", map.GetDisplayText("Git.Fetch"));
        Assert.Equal("Ctrl+Shift+S", map.GetDisplayText("File.SaveAs"));
    }

    [Fact]
    public void Profile_EmptyListRemovesTheShortcut()
    {
        var map = new ShortcutMap(Profile(("Edit.Renumber", [])));

        Assert.Empty(map.Get("Edit.Renumber"));
        Assert.Equal("", map.GetDisplayText("Edit.Renumber"));
    }

    [Fact]
    public void Profile_SkipsInvalidTextAndUnknownCommands()
    {
        var map = new ShortcutMap(Profile(("File.Save", ["Ctrl+Bogus", "Ctrl+Alt+S"]), ("Not.ACommand", ["Ctrl+Q"])));

        Assert.Equal([KeySequence.Parse("Ctrl+Alt+S")], map.Get("File.Save"));
        Assert.Empty(map.Get("Not.ACommand"));
        Assert.DoesNotContain(map.GetBindings(), b => b.Definition.Id == "Not.ACommand");
    }

    [Fact]
    public void Profile_CommandCanHaveSeveralShortcuts_MenusShowTheFirst()
    {
        var map = new ShortcutMap(Profile(("File.Save", ["Ctrl+Alt+S", "F2"])));

        Assert.Equal(2, map.Get("File.Save").Count);
        Assert.Equal("Ctrl+Alt+S", map.GetDisplayText("File.Save"));
    }

    [Fact]
    public void FindClashes_SameKeys()
    {
        var clashes = ShortcutMap.Default.FindClashes(KeySequence.Parse("Ctrl+S"), exceptId: "Git.Fetch");

        Assert.Equal(["File.Save"], clashes.Select(c => c.Id));
    }

    [Fact]
    public void FindClashes_FirstStepOfTwoStepShortcuts()
    {
        var clashes = ShortcutMap.Default.FindClashes(KeySequence.Parse("Ctrl+K"));

        Assert.Contains(clashes, c => c.Id == "File.OpenFolder");
        Assert.Contains(clashes, c => c.Id == "Edit.CommentSelection");
    }

    [Fact]
    public void FindClashes_LeavesOutTheCommandBeingChanged()
    {
        Assert.Empty(ShortcutMap.Default.FindClashes(KeySequence.Parse("Ctrl+S"), exceptId: "File.Save"));
    }

    [Fact]
    public void Clone_CopiesTheChangesUnderANewName()
    {
        var original = Profile(("File.Save", ["Ctrl+Alt+S"]));

        var copy = original.Clone("Copy");
        copy.Overrides["File.Save"].Add("F2");

        Assert.Equal("Copy", copy.Name);
        Assert.Equal(["Ctrl+Alt+S"], original.Overrides["File.Save"]);
    }

    private static ShortcutProfile Profile(params (string Id, List<string> Shortcuts)[] overrides) => new()
    {
        Name = "Test",
        Overrides = overrides.ToDictionary(o => o.Id, o => o.Shortcuts),
    };
}
