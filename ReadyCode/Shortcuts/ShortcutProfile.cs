// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace ReadyCode.Shortcuts;

/// <summary>
/// A named set of keyboard shortcut changes, saved in the settings file. It holds only the
/// commands whose shortcuts differ from the Default profile, so a command added in a later
/// version of READYCode gets its default shortcut in every profile.
/// </summary>
public sealed class ShortcutProfile
{
    /// <summary>
    /// The name of the built-in profile, which has every command's default shortcuts. It isn't
    /// saved; it's always built from <see cref="ShortcutCatalog"/>.
    /// </summary>
    public const string DefaultName = "Default";

    /// <summary>Gets or sets the profile's name.</summary>
    public string Name { get; set; } = "";

    /// <summary>
    /// Gets or sets the changed shortcuts: command ID (see <see cref="ShortcutDefinition.Id"/>)
    /// to its shortcuts as text, e.g. "Ctrl+Alt+S" or "Ctrl+K Ctrl+O". An empty list means the
    /// command has no shortcut. A command not listed keeps its default. An ID that isn't in the
    /// catalog (a command a newer version has, or one since removed) is kept but ignored.
    /// </summary>
    public Dictionary<string, List<string>> Overrides { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns a copy of this profile with a new name, for "New profile from this one".
    /// </summary>
    /// <param name="name">The copy's name.</param>
    /// <returns>The copy.</returns>
    public ShortcutProfile Clone(string name) => new()
    {
        Name = name,
        Overrides = Overrides.ToDictionary(p => p.Key, p => p.Value.ToList(), StringComparer.Ordinal),
    };
}
