// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Tokenizer;
using Xunit;

namespace ReadyCode.Tests;

public class PetsciiKeyboardMapTests
{
    [Theory]
    [InlineData(65, "A")]
    [InlineData(193, "SHIFT+A")]
    [InlineData(32, "SPACE")]
    [InlineData(160, "SHIFT+SPACE")]
    [InlineData(13, "RETURN")]
    [InlineData(141, "SHIFT+RETURN")]
    [InlineData(19, "CLR/HOME")]
    [InlineData(147, "SHIFT+CLR/HOME")]
    [InlineData(20, "INST/DEL")]
    [InlineData(148, "SHIFT+INST/DEL")]
    [InlineData(17, "CRSR DOWN")]
    [InlineData(145, "SHIFT+CRSR DOWN")]
    [InlineData(133, "F1")]
    [InlineData(137, "SHIFT+F1")]
    [InlineData(5, "CTRL+2")]
    [InlineData(144, "CTRL+1")]
    [InlineData(28, "CTRL+3")]
    [InlineData(18, "CTRL+9")]
    [InlineData(146, "CTRL+0")]
    [InlineData(129, "C=+1")]
    public void GetKeyCombinations_ListsTheKeyFirst(int code, string expected)
    {
        var combinations = PetsciiKeyboardMap.GetKeyCombinations((byte)code);

        Assert.Equal(expected, combinations[0]);
    }

    [Fact]
    public void GetKeyCombinations_LetterHasOneCombination()
    {
        Assert.Equal(["A"], PetsciiKeyboardMap.GetKeyCombinations(65));
        Assert.Equal(["SHIFT+A"], PetsciiKeyboardMap.GetKeyCombinations(193));
    }

    [Fact]
    public void GetKeyCombinations_ListsEveryCombinationForACode()
    {
        // White is on CTRL+2's keycap; CTRL+E types it too.
        Assert.Equal(["CTRL+2", "CTRL+E"], PetsciiKeyboardMap.GetKeyCombinations(5));
        // SHIFT and C= both turn INST/DEL into INSERT.
        Assert.Equal(["SHIFT+INST/DEL", "C=+INST/DEL"], PetsciiKeyboardMap.GetKeyCombinations(148));
    }

    [Fact]
    public void GetKeyCombinations_CodeWithNoKey_IsEmpty()
    {
        Assert.Empty(PetsciiKeyboardMap.GetKeyCombinations(0));
        Assert.Empty(PetsciiKeyboardMap.GetKeyCombinations(255));
    }

    [Fact]
    public void GetKeyCombinations_ModifierKeysAloneTypeNothing()
    {
        // The decode tables hold 1, 2 and 4 at the SHIFT, C= and CTRL positions as modifier
        // flags; they aren't typed codes, so only the CTRL+letter combinations remain.
        Assert.Equal(["CTRL+A"], PetsciiKeyboardMap.GetKeyCombinations(1));
        Assert.Equal(["CTRL+B"], PetsciiKeyboardMap.GetKeyCombinations(2));
        Assert.Equal(["CTRL+D"], PetsciiKeyboardMap.GetKeyCombinations(4));
    }

    [Fact]
    public void GetTooltipText_SingleCombination()
    {
        Assert.Equal("Keys: A", PetsciiKeyboardMap.GetTooltipText(65));
    }

    [Fact]
    public void GetTooltipText_SeveralCombinations_JoinedWithOr()
    {
        Assert.Equal("Keys: CTRL+2 or CTRL+E", PetsciiKeyboardMap.GetTooltipText(5));
    }

    [Fact]
    public void GetTooltipText_NoKey_SuggestsChr()
    {
        Assert.Equal("No key combination - use CHR$(0)", PetsciiKeyboardMap.GetTooltipText(0));
    }
}
