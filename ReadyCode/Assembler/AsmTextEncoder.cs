// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Tokenizer;

namespace ReadyCode.Assembler;

/// <summary>
/// Converts a single source character to the byte a ".byte"/".text" string literal should emit
/// for it, per the active <see cref="AsmTextEncoding"/> - see AsmLineParser's ".encoding" handling.
/// </summary>
public static class AsmTextEncoder
{
    #region Public Methods

    /// <summary>
    /// Encodes a single character under the given text encoding.
    /// </summary>
    /// <param name="c">The source character.</param>
    /// <param name="encoding">The active encoding.</param>
    /// <returns>The byte to emit for this character.</returns>
    public static byte Encode(char c, AsmTextEncoding encoding)
    {
        TryEncode(c, encoding, out byte value);
        return value;
    }

    /// <summary>
    /// Encodes a single character under the given text encoding, reporting a character that has
    /// no PETSCII byte. The default encoding (<see cref="AsmTextEncoding.Ascii"/>) is the same
    /// conversion BASIC uses for string literals (<see cref="BasicTokenizer.TryGetStringLiteralByte"/>),
    /// so ".text "HELLO"" assembles to the bytes PRINT "HELLO" stores.
    /// </summary>
    /// <param name="c">The source character.</param>
    /// <param name="encoding">The active encoding.</param>
    /// <param name="value">The byte to emit for this character.</param>
    /// <returns>False if the character has no PETSCII equivalent (its code is above U+00FF).</returns>
    public static bool TryEncode(char c, AsmTextEncoding encoding, out byte value)
    {
        bool hasPetscii = BasicTokenizer.TryGetStringLiteralByte(c, out byte basicByte);

        byte petscii = encoding switch
        {
            AsmTextEncoding.PetsciiUpper or AsmTextEncoding.ScreenCodeUpper => ToPetsciiUpper(c),
            AsmTextEncoding.PetsciiMixed or AsmTextEncoding.ScreenCodeMixed => ToPetsciiMixed(c),
            _ => basicByte,
        };

        value = encoding is AsmTextEncoding.ScreenCodeUpper or AsmTextEncoding.ScreenCodeMixed
            ? PetsciiScreenCodeMap.ToScreenCode(petscii)
            : petscii;
        return hasPetscii;
    }

    #endregion

    #region Private Methods

    private static byte ToPetsciiUpper(char c) => char.IsAsciiLetter(c) ? (byte)char.ToUpperInvariant(c) : unchecked((byte)c);

    private static byte ToPetsciiMixed(char c)
    {
        if (!char.IsAsciiLetter(c)) return unchecked((byte)c);

        byte upper = (byte)char.ToUpperInvariant(c);
        return char.IsUpper(c) ? (byte)(upper + 0x80) : upper;
    }

    #endregion
}

