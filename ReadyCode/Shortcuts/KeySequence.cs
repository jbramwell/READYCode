// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows.Input;

namespace ReadyCode.Shortcuts;

/// <summary>
/// One key press with its modifiers, such as Ctrl+S or F5.
/// </summary>
/// <param name="Key">The key.</param>
/// <param name="Modifiers">The modifier keys held with it.</param>
public readonly record struct KeyChord(Key Key, ModifierKeys Modifiers)
{
    #region Private Fields

    // Keys whose enum name isn't what's printed on the key, or that share a value with another
    // name (Return/Enter, Next/PageDown), so Enum.ToString can't be relied on.
    private static readonly Dictionary<Key, string> _displayNames = new()
    {
        [Key.Enter] = "Enter",
        [Key.PageUp] = "PageUp",
        [Key.PageDown] = "PageDown",
        [Key.CapsLock] = "CapsLock",
        [Key.Back] = "Backspace",
        [Key.Escape] = "Esc",
        [Key.OemComma] = ",",
        [Key.OemPeriod] = ".",
        [Key.OemMinus] = "-",
        [Key.OemPlus] = "=",
        [Key.OemQuestion] = "/",
        [Key.OemSemicolon] = ";",
        [Key.OemQuotes] = "'",
        [Key.OemTilde] = "`",
        [Key.OemOpenBrackets] = "[",
        [Key.OemCloseBrackets] = "]",
        [Key.OemPipe] = "\\",
        [Key.Add] = "Num +",
        [Key.Subtract] = "Num -",
        [Key.Multiply] = "Num *",
        [Key.Divide] = "Num /",
        [Key.Decimal] = "Num .",
    };

    private static readonly Dictionary<string, Key> _keysByName = BuildKeysByName();

    #endregion

    #region Public Properties

    /// <summary>
    /// Gets whether this is only a modifier key (Ctrl, Shift, Alt or Windows) pressed on its own,
    /// which can't be a shortcut by itself.
    /// </summary>
    public bool IsModifierOnly => Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
        or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.System or Key.None;

    #endregion

    #region Public Methods

    /// <summary>
    /// Formats the chord as shown in menus, modifiers first in the order Ctrl, Alt, Shift, Win:
    /// "Ctrl+Alt+F5", "Ctrl+,", "F12".
    /// </summary>
    /// <returns>The chord's display text.</returns>
    public override string ToString()
    {
        string prefix = "";
        if (Modifiers.HasFlag(ModifierKeys.Control)) prefix += "Ctrl+";
        if (Modifiers.HasFlag(ModifierKeys.Alt)) prefix += "Alt+";
        if (Modifiers.HasFlag(ModifierKeys.Shift)) prefix += "Shift+";
        if (Modifiers.HasFlag(ModifierKeys.Windows)) prefix += "Win+";
        return prefix + KeyName(Key);
    }

    /// <summary>
    /// Parses a chord written as in menus, such as "Ctrl+Shift+S", "Shift+Alt+Enter" or "Ctrl+,".
    /// Modifiers may come in any order and are matched ignoring case.
    /// </summary>
    /// <param name="text">The text to parse.</param>
    /// <param name="chord">The parsed chord.</param>
    /// <returns>Whether <paramref name="text"/> is a valid chord.</returns>
    public static bool TryParse(string text, out KeyChord chord)
    {
        chord = default;
        text = text.Trim();
        if (text.Length == 0) return false;

        var modifiers = ModifierKeys.None;
        while (true)
        {
            // The key itself can be "+" (Num +) or end in "+", so only split at a "+" that
            // follows a modifier name.
            if (text.Length < 2) break;
            int plus = text.IndexOf('+', 1);
            if (plus < 0) break;
            ModifierKeys? modifier = text[..plus].Trim().ToLowerInvariant() switch
            {
                "ctrl" or "control" => ModifierKeys.Control,
                "alt" => ModifierKeys.Alt,
                "shift" => ModifierKeys.Shift,
                "win" or "windows" => ModifierKeys.Windows,
                _ => null,
            };
            if (modifier == null) break;
            modifiers |= modifier.Value;
            text = text[(plus + 1)..].Trim();
        }

        if (!_keysByName.TryGetValue(text, out Key key)) return false;
        chord = new KeyChord(key, modifiers);
        return !chord.IsModifierOnly;
    }

    #endregion

    #region Private Methods

    private static string KeyName(Key key)
    {
        if (_displayNames.TryGetValue(key, out string? name)) return name;
        if (key is >= Key.D0 and <= Key.D9) return ((char)('0' + (key - Key.D0))).ToString();
        if (key is >= Key.NumPad0 and <= Key.NumPad9) return "Num " + (char)('0' + (key - Key.NumPad0));
        return key.ToString();
    }

    private static Dictionary<string, Key> BuildKeysByName()
    {
        var map = new Dictionary<string, Key>(StringComparer.OrdinalIgnoreCase);
        foreach (Key key in Enum.GetValues<Key>())
        {
            map.TryAdd(key.ToString(), key);
            map[KeyName(key)] = key; // the display name wins, e.g. "Enter" and "," parse back
        }
        map["Return"] = Key.Enter;
        map["Escape"] = Key.Escape;
        map["Del"] = Key.Delete;
        map["Ins"] = Key.Insert;
        return map;
    }

    #endregion
}

/// <summary>
/// A shortcut: one key chord (Ctrl+S), or two pressed one after the other (Ctrl+K Ctrl+O).
/// </summary>
public sealed class KeySequence : IEquatable<KeySequence>
{
    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="KeySequence"/> class.
    /// </summary>
    /// <param name="first">The first (or only) chord.</param>
    /// <param name="second">The chord pressed after <paramref name="first"/>, or null for a single chord.</param>
    public KeySequence(KeyChord first, KeyChord? second = null)
    {
        First = first;
        Second = second;
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the first (or only) chord.</summary>
    public KeyChord First { get; }

    /// <summary>Gets the second chord of a two-step shortcut, or null.</summary>
    public KeyChord? Second { get; }

    /// <summary>Gets whether this is a two-step shortcut.</summary>
    public bool IsChord => Second.HasValue;

    #endregion

    #region Public Methods

    /// <summary>
    /// Parses a shortcut as written in menus: "Ctrl+S", or two chords separated by a space,
    /// "Ctrl+K Ctrl+O".
    /// </summary>
    /// <param name="text">The text to parse.</param>
    /// <param name="sequence">The parsed shortcut.</param>
    /// <returns>Whether <paramref name="text"/> is a valid shortcut.</returns>
    public static bool TryParse(string? text, out KeySequence? sequence)
    {
        sequence = null;
        if (string.IsNullOrWhiteSpace(text)) return false;

        // A space separates the two chords, but "Num +" holds a space of its own, so try each
        // space as the separator and keep the split where both halves parse.
        string trimmed = text.Trim();
        if (KeyChord.TryParse(trimmed, out KeyChord single))
        {
            sequence = new KeySequence(single);
            return true;
        }
        for (int i = trimmed.IndexOf(' '); i > 0; i = trimmed.IndexOf(' ', i + 1))
        {
            if (KeyChord.TryParse(trimmed[..i], out KeyChord first) && KeyChord.TryParse(trimmed[(i + 1)..], out KeyChord second))
            {
                sequence = new KeySequence(first, second);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Parses a shortcut, throwing if it isn't valid. For shortcuts written in code.
    /// </summary>
    /// <param name="text">The text to parse.</param>
    /// <returns>The parsed shortcut.</returns>
    public static KeySequence Parse(string text) =>
        TryParse(text, out var sequence) ? sequence! : throw new FormatException($"\"{text}\" isn't a valid shortcut.");

    /// <summary>
    /// Returns whether this shortcut and another can't both be used: they're the same, or one is
    /// the first step of the other (Ctrl+K alone would stop Ctrl+K Ctrl+O from ever being typed).
    /// </summary>
    /// <param name="other">The other shortcut.</param>
    /// <returns>Whether the two shortcuts clash.</returns>
    public bool ClashesWith(KeySequence other) =>
        First == other.First && (Second == other.Second || !IsChord || !other.IsChord);

    /// <summary>Formats the shortcut as shown in menus, e.g. "Ctrl+K Ctrl+O".</summary>
    /// <returns>The shortcut's display text.</returns>
    public override string ToString() => Second is { } second ? $"{First} {second}" : First.ToString();

    /// <inheritdoc/>
    public bool Equals(KeySequence? other) => other != null && First == other.First && Second == other.Second;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as KeySequence);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(First, Second);

    #endregion
}
