// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows.Input;
using ReadyCode.Shortcuts;
using Xunit;

namespace ReadyCode.Tests;

public class KeySequenceTests
{
    [Theory]
    [InlineData("Ctrl+S", Key.S, ModifierKeys.Control)]
    [InlineData("F5", Key.F5, ModifierKeys.None)]
    [InlineData("Delete", Key.Delete, ModifierKeys.None)]
    [InlineData("Ctrl+,", Key.OemComma, ModifierKeys.Control)]
    [InlineData("Ctrl+Alt+Shift+F9", Key.F9, ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift)]
    [InlineData("Shift+Alt+Enter", Key.Enter, ModifierKeys.Shift | ModifierKeys.Alt)]
    [InlineData("shift+alt+return", Key.Enter, ModifierKeys.Shift | ModifierKeys.Alt)]
    [InlineData("Ctrl+1", Key.D1, ModifierKeys.Control)]
    [InlineData("Ctrl+Num +", Key.Add, ModifierKeys.Control)]
    public void TryParse_SingleChord(string text, Key key, ModifierKeys modifiers)
    {
        Assert.True(KeySequence.TryParse(text, out var sequence));

        Assert.Equal(new KeyChord(key, modifiers), sequence!.First);
        Assert.False(sequence.IsChord);
    }

    [Fact]
    public void TryParse_TwoStepShortcut()
    {
        Assert.True(KeySequence.TryParse("Ctrl+K Ctrl+O", out var sequence));

        Assert.Equal(new KeyChord(Key.K, ModifierKeys.Control), sequence!.First);
        Assert.Equal(new KeyChord(Key.O, ModifierKeys.Control), sequence.Second);
    }

    [Fact]
    public void TryParse_TwoStepShortcutWithPlainSecondKey()
    {
        Assert.True(KeySequence.TryParse("Ctrl+K F", out var sequence));

        Assert.Equal(new KeyChord(Key.F, ModifierKeys.None), sequence!.Second);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+Bogus")]
    [InlineData("Hyper+S")]
    [InlineData("Ctrl+K Ctrl+O Ctrl+P")]
    public void TryParse_RejectsInvalidText(string? text)
    {
        Assert.False(KeySequence.TryParse(text, out _));
    }

    [Theory]
    [InlineData("Shift+Alt+Enter", "Alt+Shift+Enter")]
    [InlineData("Alt+Ctrl+F5", "Ctrl+Alt+F5")]
    [InlineData("ctrl+k ctrl+o", "Ctrl+K Ctrl+O")]
    [InlineData("Ctrl+OemComma", "Ctrl+,")]
    [InlineData("Ctrl+Escape", "Ctrl+Esc")]
    [InlineData("Ctrl+Num 5", "Ctrl+Num 5")]
    public void ToString_UsesMenuStyleWithModifiersInOrder(string text, string expected)
    {
        Assert.Equal(expected, KeySequence.Parse(text).ToString());
    }

    [Fact]
    public void EveryCatalogDefault_RoundTripsThroughItsText()
    {
        foreach (var definition in ShortcutCatalog.All)
        {
            foreach (var shortcut in definition.Defaults)
                Assert.Equal(shortcut, KeySequence.Parse(shortcut.ToString()));
        }
    }

    [Theory]
    [InlineData("Ctrl+S", "Ctrl+S", true)]
    [InlineData("Ctrl+S", "Ctrl+Shift+S", false)]
    [InlineData("Ctrl+K", "Ctrl+K Ctrl+O", true)]   // Ctrl+K alone would block the two-step shortcut
    [InlineData("Ctrl+K Ctrl+O", "Ctrl+K", true)]
    [InlineData("Ctrl+K Ctrl+O", "Ctrl+K Ctrl+O", true)]
    [InlineData("Ctrl+K Ctrl+O", "Ctrl+K Ctrl+C", false)]
    [InlineData("Ctrl+K Ctrl+O", "Ctrl+O", false)]
    public void ClashesWith(string a, string b, bool expected)
    {
        Assert.Equal(expected, KeySequence.Parse(a).ClashesWith(KeySequence.Parse(b)));
    }
}
