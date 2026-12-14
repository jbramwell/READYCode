// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace ReadyCode.Tokenizer;

/// <summary>
/// Which C64 key combinations type each PETSCII code, worked out from the KERNAL's keyboard
/// decode tables (the same tables the C64 uses when a key is pressed).
/// </summary>
public static class PetsciiKeyboardMap
{
    #region Private Fields

    // The keys at the 64 keyboard-matrix positions, in the order the KERNAL scans them and its
    // decode tables are laid out. null marks a modifier key (SHIFT, CTRL, C=): pressed alone it
    // types nothing, so its table entries are modifier flags, not PETSCII codes.
    private static readonly string?[] _keyNames =
    [
        "INST/DEL", "RETURN", "CRSR RIGHT", "F7", "F1", "F3", "F5", "CRSR DOWN",
        "3", "W", "A", "4", "Z", "S", "E", null,
        "5", "R", "D", "6", "C", "F", "T", "X",
        "7", "Y", "G", "8", "B", "H", "U", "V",
        "9", "I", "J", "0", "M", "K", "O", "N",
        "+", "P", "L", "-", ".", ":", "@", ",",
        "£", "*", ";", "CLR/HOME", null, "=", "↑", "/",
        "1", "←", null, "2", "SPACE", null, "Q", "RUN/STOP",
    ];

    // The KERNAL's decode tables (C64 KERNAL 901227-03), one byte per matrix position; $FF means
    // that key types nothing with that modifier.

    // $EB81: no modifier.
    private static readonly byte[] _unshiftedTable =
    [
        0x14, 0x0D, 0x1D, 0x88, 0x85, 0x86, 0x87, 0x11,
        0x33, 0x57, 0x41, 0x34, 0x5A, 0x53, 0x45, 0x01,
        0x35, 0x52, 0x44, 0x36, 0x43, 0x46, 0x54, 0x58,
        0x37, 0x59, 0x47, 0x38, 0x42, 0x48, 0x55, 0x56,
        0x39, 0x49, 0x4A, 0x30, 0x4D, 0x4B, 0x4F, 0x4E,
        0x2B, 0x50, 0x4C, 0x2D, 0x2E, 0x3A, 0x40, 0x2C,
        0x5C, 0x2A, 0x3B, 0x13, 0x01, 0x3D, 0x5E, 0x2F,
        0x31, 0x5F, 0x04, 0x32, 0x20, 0x02, 0x51, 0x03,
    ];

    // $EBC2: SHIFT.
    private static readonly byte[] _shiftTable =
    [
        0x94, 0x8D, 0x9D, 0x8C, 0x89, 0x8A, 0x8B, 0x91,
        0x23, 0xD7, 0xC1, 0x24, 0xDA, 0xD3, 0xC5, 0x01,
        0x25, 0xD2, 0xC4, 0x26, 0xC3, 0xC6, 0xD4, 0xD8,
        0x27, 0xD9, 0xC7, 0x28, 0xC2, 0xC8, 0xD5, 0xD6,
        0x29, 0xC9, 0xCA, 0x30, 0xCD, 0xCB, 0xCF, 0xCE,
        0xDB, 0xD0, 0xCC, 0xDD, 0x3E, 0x5B, 0xBA, 0x3C,
        0xA9, 0xC0, 0x5D, 0x93, 0x01, 0x3D, 0xDE, 0x3F,
        0x21, 0x5F, 0x04, 0x22, 0xA0, 0x02, 0xD1, 0x83,
    ];

    // $EC03: Commodore (C=).
    private static readonly byte[] _commodoreTable =
    [
        0x94, 0x8D, 0x9D, 0x8C, 0x89, 0x8A, 0x8B, 0x91,
        0x96, 0xB3, 0xB0, 0x97, 0xAD, 0xAE, 0xB1, 0x01,
        0x98, 0xB2, 0xAC, 0x99, 0xBC, 0xBB, 0xA3, 0xBD,
        0x9A, 0xB7, 0xA5, 0x9B, 0xBF, 0xB4, 0xB8, 0xBE,
        0x29, 0xA2, 0xB5, 0x30, 0xA7, 0xA1, 0xB9, 0xAA,
        0xA6, 0xAF, 0xB6, 0xDC, 0x3E, 0x5B, 0xA4, 0x3C,
        0xA8, 0xDF, 0x5D, 0x93, 0x01, 0x3D, 0xDE, 0x3F,
        0x81, 0x5F, 0x04, 0x95, 0xA0, 0x02, 0xAB, 0x83,
    ];

    // $EC78: CTRL.
    private static readonly byte[] _ctrlTable =
    [
        0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
        0x1C, 0x17, 0x01, 0x9F, 0x1A, 0x13, 0x05, 0xFF,
        0x9C, 0x12, 0x04, 0x1E, 0x03, 0x06, 0x14, 0x18,
        0x1F, 0x19, 0x07, 0x9E, 0x02, 0x08, 0x15, 0x16,
        0x12, 0x09, 0x0A, 0x92, 0x0D, 0x0B, 0x0F, 0x0E,
        0xFF, 0x10, 0x0C, 0xFF, 0xFF, 0x1B, 0x00, 0xFF,
        0x1C, 0xFF, 0x1D, 0xFF, 0xFF, 0x1F, 0x1E, 0xFF,
        0x90, 0x06, 0xFF, 0x05, 0xFF, 0xFF, 0x11, 0xFF,
    ];

    // Built on first use, then shared: index = PETSCII code.
    private static readonly Lazy<IReadOnlyList<string>[]> _combinations = new(Build);

    #endregion

    #region Public Methods

    /// <summary>
    /// Returns the key combinations that type a PETSCII code, such as "A", "SHIFT+A", "C=+1" or
    /// "CTRL+3". Combinations without a modifier come first, then SHIFT, C= and CTRL; within a
    /// modifier, number keys come first, since their keycaps carry the color names.
    /// </summary>
    /// <param name="code">The PETSCII code (0-255).</param>
    /// <returns>The combinations, or an empty list if no key types this code.</returns>
    public static IReadOnlyList<string> GetKeyCombinations(byte code) => _combinations.Value[code];

    /// <summary>
    /// Returns the PETSCII Reference panel's tooltip for a code: "Keys: " and its key
    /// combinations separated by " or ", or how to get it with CHR$() if no key types it.
    /// </summary>
    /// <param name="code">The PETSCII code (0-255).</param>
    /// <returns>The tooltip text.</returns>
    public static string GetTooltipText(byte code)
    {
        var combinations = GetKeyCombinations(code);
        return combinations.Count == 0
            ? $"No key combination - use CHR$({code})"
            : "Keys: " + string.Join(" or ", combinations);
    }

    #endregion

    #region Private Methods

    private static IReadOnlyList<string>[] Build()
    {
        var found = new List<string>[256];
        for (int i = 0; i < found.Length; i++) found[i] = [];

        (byte[] Table, string Prefix)[] modifiers =
        [
            (_unshiftedTable, ""),
            (_shiftTable, "SHIFT+"),
            (_commodoreTable, "C=+"),
            (_ctrlTable, "CTRL+"),
        ];

        foreach (var (table, prefix) in modifiers)
        {
            var positions = Enumerable.Range(0, _keyNames.Length)
                .Where(p => _keyNames[p] != null)
                .OrderBy(p => _keyNames[p]!.Length == 1 && char.IsDigit(_keyNames[p]![0]) ? 0 : 1)
                .ThenBy(p => p);

            foreach (int position in positions)
            {
                byte code = table[position];

                // $FF: the key types nothing. $00 (CTRL+@) does go into the keyboard buffer,
                // but GETIN returns 0 to mean "no key", so GET and INPUT never see it.
                if (code is 0xFF or 0x00) continue;

                found[code].Add(prefix + _keyNames[position]);
            }
        }

        return found;
    }

    #endregion
}
