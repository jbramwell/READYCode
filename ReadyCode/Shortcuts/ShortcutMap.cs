// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace ReadyCode.Shortcuts;

/// <summary>
/// The shortcuts in effect for a profile: each command's changed shortcuts if the profile has
/// any, otherwise its defaults.
/// </summary>
public sealed class ShortcutMap
{
    #region Private Fields

    private readonly Dictionary<string, IReadOnlyList<KeySequence>> _shortcuts = new(StringComparer.Ordinal);

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="ShortcutMap"/> class.
    /// </summary>
    /// <param name="profile">The profile, or null for the Default profile.</param>
    public ShortcutMap(ShortcutProfile? profile)
    {
        foreach (var definition in ShortcutCatalog.All)
        {
            _shortcuts[definition.Id] = profile != null && profile.Overrides.TryGetValue(definition.Id, out var changed)
                ? ParseAll(changed)
                : definition.Defaults;
        }
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the Default profile's shortcuts.</summary>
    public static ShortcutMap Default { get; } = new(null);

    #endregion

    #region Public Methods

    /// <summary>
    /// Returns the shortcuts for a command.
    /// </summary>
    /// <param name="id">The command's ID.</param>
    /// <returns>Its shortcuts, or an empty list if it has none or the ID is unknown.</returns>
    public IReadOnlyList<KeySequence> Get(string id) => _shortcuts.GetValueOrDefault(id) ?? [];

    /// <summary>
    /// Returns a command's shortcut as shown in menus: its first shortcut, or "" if it has none.
    /// </summary>
    /// <param name="id">The command's ID.</param>
    /// <returns>The display text.</returns>
    public string GetDisplayText(string id) => Get(id) is [var first, ..] ? first.ToString() : "";

    /// <summary>
    /// Returns every command and shortcut pair, in catalog order.
    /// </summary>
    /// <returns>The pairs.</returns>
    public IEnumerable<(ShortcutDefinition Definition, KeySequence Shortcut)> GetBindings() =>
        ShortcutCatalog.All.SelectMany(d => Get(d.Id).Select(s => (d, s)));

    /// <summary>
    /// Returns the commands whose shortcuts clash with a shortcut: the same keys, or one is the
    /// first step of the other (see <see cref="KeySequence.ClashesWith"/>).
    /// </summary>
    /// <param name="shortcut">The shortcut to check.</param>
    /// <param name="exceptId">A command to leave out, usually the one being given the shortcut.</param>
    /// <returns>The clashing commands, in catalog order.</returns>
    public IReadOnlyList<ShortcutDefinition> FindClashes(KeySequence shortcut, string? exceptId = null) =>
        GetBindings()
            .Where(b => b.Definition.Id != exceptId && b.Shortcut.ClashesWith(shortcut))
            .Select(b => b.Definition)
            .Distinct()
            .ToList();

    /// <summary>
    /// Parses saved shortcut text, skipping anything that isn't a valid shortcut.
    /// </summary>
    /// <param name="texts">The shortcuts as text.</param>
    /// <returns>The valid shortcuts.</returns>
    public static IReadOnlyList<KeySequence> ParseAll(IEnumerable<string> texts) =>
        texts.Select(t => KeySequence.TryParse(t, out var s) ? s : null).OfType<KeySequence>().ToList();

    #endregion
}
