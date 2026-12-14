// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows.Input;
using ReadyCode.Shortcuts;
using Xunit;

namespace ReadyCode.Tests;

public class ShortcutProfileEditorTests
{
    private static readonly Dictionary<KeyChord, string> _fixed = new()
    {
        [new KeyChord(Key.C, ModifierKeys.Control)] = "Copy",
        [new KeyChord(Key.D1, ModifierKeys.Control)] = ShortcutProfileEditor.QuickKeysUse,
        [new KeyChord(Key.F3, ModifierKeys.Shift)] = ShortcutProfileEditor.QuickKeysUse,
        [new KeyChord(Key.F, ModifierKeys.Alt)] = "opening the File menu",
    };

    [Fact]
    public void StartsWithTheSavedActiveProfile_OrDefaultIfItsGone()
    {
        var saved = new ShortcutProfile { Name = "Mine" };

        Assert.Equal("Mine", new ShortcutProfileEditor([saved], "mine", _fixed).ActiveName);
        Assert.True(new ShortcutProfileEditor([saved], "Deleted", _fixed).IsDefaultActive);
    }

    [Fact]
    public void WorksOnCopies_TheSavedProfilesDontChange()
    {
        var saved = new ShortcutProfile { Name = "Mine" };
        var editor = new ShortcutProfileEditor([saved], "Mine", _fixed);

        editor.SetShortcut("Git.Fetch", KeySequence.Parse("Ctrl+Shift+F12"));
        editor.RenameActive("Renamed");

        Assert.Empty(saved.Overrides);
        Assert.Equal("Mine", saved.Name);
    }

    [Fact]
    public void Default_CantBeChanged()
    {
        var editor = Editor();

        Assert.Throws<InvalidOperationException>(() => editor.SetShortcut("Git.Fetch", KeySequence.Parse("Ctrl+Shift+F12")));
        Assert.Throws<InvalidOperationException>(() => editor.RenameActive("X"));
        Assert.Throws<InvalidOperationException>(() => editor.DeleteActive());
    }

    [Theory]
    [InlineData("", "Enter a name")]
    [InlineData("  ", "Enter a name")]
    [InlineData("default", "built-in")]
    [InlineData("MINE", "already a profile")]
    public void ValidateProfileName_Rejects(string name, string expected)
    {
        var editor = new ShortcutProfileEditor([new ShortcutProfile { Name = "Mine" }], "Default", _fixed);

        Assert.Contains(expected, editor.ValidateProfileName(name));
    }

    [Fact]
    public void ValidateProfileName_RenamingMayKeepItsOwnName()
    {
        var editor = new ShortcutProfileEditor([new ShortcutProfile { Name = "Mine" }], "Mine", _fixed);

        Assert.Null(editor.ValidateProfileName("MINE", editor.Active));
        Assert.Null(editor.ValidateProfileName("Other"));
    }

    [Fact]
    public void SuggestProfileName_SkipsNamesInUse()
    {
        var editor = Editor();
        Assert.Equal("My Shortcuts", editor.SuggestProfileName());

        editor.CreateProfile("My Shortcuts");
        Assert.Equal("My Shortcuts 2", editor.SuggestProfileName());
    }

    [Fact]
    public void CreateProfile_CopiesTheActiveProfile_AndBecomesActive()
    {
        var editor = Editor();
        editor.CreateProfile("First");
        editor.SetShortcut("Git.Fetch", KeySequence.Parse("Ctrl+Shift+F12"));

        editor.CreateProfile("Second");

        Assert.Equal("Second", editor.ActiveName);
        Assert.Equal("Ctrl+Shift+F12", editor.Map.GetDisplayText("Git.Fetch"));
        Assert.Equal(2, editor.Profiles.Count);
    }

    [Fact]
    public void SetShortcut_TakesTheKeysFromTheCommandThatHadThem()
    {
        var editor = EditableEditor();

        editor.SetShortcut("Git.Fetch", KeySequence.Parse("Ctrl+S"));

        Assert.Equal("Ctrl+S", editor.Map.GetDisplayText("Git.Fetch"));
        Assert.Equal("", editor.Map.GetDisplayText("File.Save"));
        Assert.Equal([], editor.Active!.Overrides["File.Save"]);
    }

    [Fact]
    public void SetShortcut_FirstStepOfTwoStepShortcuts_TakesThemAll()
    {
        var editor = EditableEditor();

        editor.SetShortcut("Git.Fetch", KeySequence.Parse("Ctrl+K"));

        Assert.Equal("", editor.Map.GetDisplayText("File.OpenFolder"));
        Assert.Equal("", editor.Map.GetDisplayText("Edit.CommentSelection"));
    }

    [Fact]
    public void SetShortcut_BackToTheDefault_LeavesNoChangeSaved()
    {
        var editor = EditableEditor();
        editor.SetShortcut("File.Save", KeySequence.Parse("Ctrl+Alt+S"));

        editor.SetShortcut("File.Save", KeySequence.Parse("Ctrl+S"));

        Assert.Empty(editor.Active!.Overrides);
        Assert.False(editor.IsChanged("File.Save"));
    }

    [Fact]
    public void RemoveShortcuts_LeavesTheCommandWithNone()
    {
        var editor = EditableEditor();

        editor.RemoveShortcuts("File.Save");

        Assert.Empty(editor.Map.Get("File.Save"));
        Assert.True(editor.IsChanged("File.Save"));
    }

    [Fact]
    public void ResetToDefault_TakesTheDefaultBackFromAnotherCommand()
    {
        var editor = EditableEditor();
        editor.SetShortcut("Git.Fetch", KeySequence.Parse("Ctrl+S"));

        editor.ResetToDefault("File.Save");

        Assert.Equal("Ctrl+S", editor.Map.GetDisplayText("File.Save"));
        Assert.Equal("", editor.Map.GetDisplayText("Git.Fetch"));
        Assert.False(editor.IsChanged("File.Save"));
    }

    [Fact]
    public void ResetAll_ClearsEveryChange()
    {
        var editor = EditableEditor();
        editor.SetShortcut("Git.Fetch", KeySequence.Parse("Ctrl+S"));

        editor.ResetAll();

        Assert.Empty(editor.Active!.Overrides);
        Assert.Equal("Ctrl+S", editor.Map.GetDisplayText("File.Save"));
    }

    [Fact]
    public void DeleteActive_SwitchesToDefault()
    {
        var editor = EditableEditor();

        editor.DeleteActive();

        Assert.True(editor.IsDefaultActive);
        Assert.Empty(editor.Profiles);
    }

    [Theory]
    [InlineData("A", "typing and editing")]
    [InlineData("Shift+A", "typing and editing")]
    [InlineData("Enter", "editing text")]
    [InlineData("Shift+Space", "editing text")]
    [InlineData("Ctrl+Left", "editing text")]
    [InlineData("Ctrl+Space", "editing text")]
    [InlineData("Ctrl+Delete", "editing text")]
    [InlineData("Insert", "editing text")]
    [InlineData("Ctrl+Backspace", "editing text")]
    [InlineData("Win+E", "Windows key")]
    [InlineData("Ctrl+C", "Copy")]
    [InlineData("Ctrl+1", "Quick Keys")]
    [InlineData("Ctrl+1 Ctrl+2", "Quick Keys")]
    [InlineData("Shift+F3", "Quick Keys")]
    [InlineData("Alt+F", "File menu")]
    public void Check_RejectsKeysThatCantBeShortcuts(string keys, string expected)
    {
        var check = Editor().Check("Git.Fetch", KeySequence.Parse(keys));

        Assert.Contains(expected, check.Error);
    }

    [Theory]
    [InlineData("F7")]
    [InlineData("Shift+F12")]
    [InlineData("Delete")]
    [InlineData("Alt+Enter")]
    [InlineData("Alt+Delete")]
    [InlineData("Ctrl+Shift+F12")]
    [InlineData("Alt+Shift+F")]
    [InlineData("Ctrl+K X")]   // a two-step shortcut's second key can be a plain letter
    public void Check_AcceptsUsableKeys(string keys)
    {
        Assert.Null(Editor().Check("Git.Fetch", KeySequence.Parse(keys)).Error);
    }

    [Fact]
    public void Check_FindPreviousMayShareItsKeysWithTheQuickKeys()
    {
        // Find Previous only acts while the Find bar is open, so its default works alongside the
        // Quick Keys' Shift+F3.
        Assert.Null(Editor().Check("Edit.FindPrevious", KeySequence.Parse("Shift+F3")).Error);
        Assert.NotNull(Editor().Check("Edit.FindPrevious", KeySequence.Parse("Ctrl+C")).Error);
    }

    [Fact]
    public void Check_ListsTheCommandsThatAlreadyUseTheKeys()
    {
        var check = Editor().Check("Git.Fetch", KeySequence.Parse("Ctrl+S"));

        Assert.Null(check.Error);
        Assert.Equal(["File.Save"], check.Clashes.Select(c => c.Id));
    }

    private static ShortcutProfileEditor Editor() => new([], ShortcutProfile.DefaultName, _fixed);

    private static ShortcutProfileEditor EditableEditor()
    {
        var editor = Editor();
        editor.CreateProfile("Mine");
        return editor;
    }
}
