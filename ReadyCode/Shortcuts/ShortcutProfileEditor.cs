// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows.Input;

namespace ReadyCode.Shortcuts;

/// <summary>
/// The result of checking a new shortcut for a command (see <see cref="ShortcutProfileEditor.Check"/>).
/// </summary>
/// <param name="Error">Why the shortcut can't be used at all, or null if it can.</param>
/// <param name="Clashes">
/// Commands that already use the shortcut (or the first step of it). Assigning it takes the
/// shortcut away from them, so the user is asked first.
/// </param>
public sealed record ShortcutCheck(string? Error, IReadOnlyList<ShortcutDefinition> Clashes);

/// <summary>
/// Edits keyboard shortcut profiles for Settings › Keyboard Shortcuts. It works on copies of the
/// profiles, so nothing changes until the caller saves <see cref="Profiles"/> and
/// <see cref="ActiveName"/> back to the settings (OK), or discards them (Cancel).
/// </summary>
public sealed class ShortcutProfileEditor
{
    #region Private Fields

    private readonly List<ShortcutProfile> _profiles;
    private readonly IReadOnlyDictionary<KeyChord, string> _fixedShortcuts;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="ShortcutProfileEditor"/> class.
    /// </summary>
    /// <param name="profiles">The saved profiles; they're copied, not changed.</param>
    /// <param name="activeName">The active profile's name, or <see cref="ShortcutProfile.DefaultName"/>.</param>
    /// <param name="fixedShortcuts">
    /// Keys that can't be given to a command, and what they do (Cut, Copy, Paste, the Quick Keys,
    /// the menus' Alt keys).
    /// </param>
    public ShortcutProfileEditor(IEnumerable<ShortcutProfile> profiles, string activeName, IReadOnlyDictionary<KeyChord, string> fixedShortcuts)
    {
        _profiles = profiles.Select(p => p.Clone(p.Name)).ToList();
        _fixedShortcuts = fixedShortcuts;
        SelectProfile(activeName);
    }

    #endregion

    #region Public Properties

    /// <summary>
    /// How a fixed shortcut that inserts a Quick Keys character is described; Find Previous may
    /// share these keys (see <see cref="Check"/>).
    /// </summary>
    public const string QuickKeysUse = "the Quick Keys";

    /// <summary>Gets the user's profiles, as edited so far. Default isn't one of them.</summary>
    public IReadOnlyList<ShortcutProfile> Profiles => _profiles;

    /// <summary>Gets the active profile's name: <see cref="ShortcutProfile.DefaultName"/> or one of <see cref="Profiles"/>.</summary>
    public string ActiveName => Active?.Name ?? ShortcutProfile.DefaultName;

    /// <summary>Gets the active profile, or null when it's Default.</summary>
    public ShortcutProfile? Active { get; private set; }

    /// <summary>Gets whether the Default profile is active. Default can't be changed.</summary>
    public bool IsDefaultActive => Active == null;

    /// <summary>Gets the active profile's shortcuts.</summary>
    public ShortcutMap Map => new(Active);

    #endregion

    #region Public Methods

    /// <summary>
    /// Makes a profile the active one. An unknown name selects Default.
    /// </summary>
    /// <param name="name">The profile's name.</param>
    public void SelectProfile(string name) => Active = Find(name);

    /// <summary>
    /// Returns why a name can't be used for a profile, or null if it can.
    /// </summary>
    /// <param name="name">The proposed name.</param>
    /// <param name="renaming">The profile being renamed, which may keep its own name; null for a new profile.</param>
    /// <returns>The problem, or null.</returns>
    public string? ValidateProfileName(string name, ShortcutProfile? renaming = null)
    {
        name = name.Trim();
        if (name.Length == 0) return "Enter a name for the profile.";
        if (string.Equals(name, ShortcutProfile.DefaultName, StringComparison.OrdinalIgnoreCase))
            return $"\"{ShortcutProfile.DefaultName}\" is the built-in profile's name.";
        if (Find(name) is { } existing && !ReferenceEquals(existing, renaming))
            return $"There's already a profile called \"{existing.Name}\".";
        return null;
    }

    /// <summary>
    /// Suggests a name for a new profile that isn't taken: "My Shortcuts", then "My Shortcuts 2"...
    /// </summary>
    /// <returns>The name.</returns>
    public string SuggestProfileName()
    {
        const string baseName = "My Shortcuts";
        string name = baseName;
        for (int n = 2; Find(name) != null; n++) name = $"{baseName} {n}";
        return name;
    }

    /// <summary>
    /// Creates a profile with the active profile's shortcuts, and makes it active.
    /// </summary>
    /// <param name="name">The new profile's name, already checked with <see cref="ValidateProfileName"/>.</param>
    /// <returns>The new profile.</returns>
    public ShortcutProfile CreateProfile(string name)
    {
        var profile = Active?.Clone(name.Trim()) ?? new ShortcutProfile { Name = name.Trim() };
        _profiles.Add(profile);
        Active = profile;
        return profile;
    }

    /// <summary>
    /// Renames the active profile. Default can't be renamed.
    /// </summary>
    /// <param name="name">The new name, already checked with <see cref="ValidateProfileName"/>.</param>
    public void RenameActive(string name) => RequireEditable().Name = name.Trim();

    /// <summary>
    /// Deletes the active profile and makes Default active. Default can't be deleted.
    /// </summary>
    public void DeleteActive()
    {
        _profiles.Remove(RequireEditable());
        Active = null;
    }

    /// <summary>
    /// Checks whether a shortcut can be given to a command in the active profile.
    /// </summary>
    /// <param name="id">The command's ID.</param>
    /// <param name="shortcut">The shortcut.</param>
    /// <returns>Whether it can be used, and which commands already use it.</returns>
    public ShortcutCheck Check(string id, KeySequence shortcut)
    {
        string? error = CheckKeys(id, shortcut);
        return error != null
            ? new ShortcutCheck(error, [])
            : new ShortcutCheck(null, Map.FindClashes(shortcut, id));
    }

    /// <summary>
    /// Gives a command a shortcut in the active profile, replacing the shortcuts it had, and takes
    /// the shortcut away from any other command that used it (see <see cref="Check"/>).
    /// </summary>
    /// <param name="id">The command's ID.</param>
    /// <param name="shortcut">The shortcut, already checked with <see cref="Check"/>.</param>
    public void SetShortcut(string id, KeySequence shortcut)
    {
        RequireEditable();
        var map = Map;
        foreach (var other in map.FindClashes(shortcut, id))
            SetShortcuts(other.Id, map.Get(other.Id).Where(s => !s.ClashesWith(shortcut)));
        SetShortcuts(id, [shortcut]);
    }

    /// <summary>
    /// Takes away all of a command's shortcuts in the active profile.
    /// </summary>
    /// <param name="id">The command's ID.</param>
    public void RemoveShortcuts(string id) => SetShortcuts(id, []);

    /// <summary>
    /// Gives a command its default shortcuts again in the active profile. If another command has
    /// since been given one of them, that command loses it.
    /// </summary>
    /// <param name="id">The command's ID.</param>
    public void ResetToDefault(string id)
    {
        var profile = RequireEditable();
        var map = Map;
        foreach (var shortcut in ShortcutCatalog.Find(id)?.Defaults ?? [])
        {
            foreach (var other in map.FindClashes(shortcut, id))
                SetShortcuts(other.Id, map.Get(other.Id).Where(s => !s.ClashesWith(shortcut)));
        }
        profile.Overrides.Remove(id);
    }

    /// <summary>
    /// Gives every command its default shortcuts again in the active profile.
    /// </summary>
    public void ResetAll() => RequireEditable().Overrides.Clear();

    /// <summary>
    /// Returns whether a command's shortcuts in the active profile differ from its defaults.
    /// </summary>
    /// <param name="id">The command's ID.</param>
    /// <returns>Whether they differ.</returns>
    public bool IsChanged(string id) =>
        !Map.Get(id).SequenceEqual(ShortcutMap.Default.Get(id));

    #endregion

    #region Private Methods

    private ShortcutProfile? Find(string name) =>
        _profiles.FirstOrDefault(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    private ShortcutProfile RequireEditable() =>
        Active ?? throw new InvalidOperationException("The Default profile can't be changed.");

    // Stores a command's shortcuts, leaving no entry when they're just its defaults.
    private void SetShortcuts(string id, IEnumerable<KeySequence> shortcuts)
    {
        var profile = RequireEditable();
        var list = shortcuts.ToList();
        if (list.SequenceEqual(ShortcutMap.Default.Get(id)))
            profile.Overrides.Remove(id);
        else
            profile.Overrides[id] = list.Select(s => s.ToString()).ToList();
    }

    // Why these keys can't be a shortcut for this command, or null if they can.
    private string? CheckKeys(string id, KeySequence shortcut)
    {
        var first = shortcut.First;

        if (first.Modifiers.HasFlag(ModifierKeys.Windows))
            return "Shortcuts with the Windows key belong to Windows.";

        // The editor handles these itself - moving the caret, selecting, deleting, overtype - so
        // a shortcut on them wouldn't work while typing. Alt+Enter is free (Alt+Shift+Enter is
        // Full Screen), and so is Delete on its own or with Alt.
        bool hasAlt = first.Modifiers.HasFlag(ModifierKeys.Alt);
        bool isEditingKey = first.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End
                or Key.PageUp or Key.PageDown or Key.Back or Key.Tab or Key.Space or Key.Escape or Key.Insert
            || first.Key == Key.Enter && !hasAlt
            || first.Key == Key.Delete && (first.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;
        if (isEditingKey)
            return $"{first} is used for moving around and editing text, so it can't start a shortcut.";

        // Without Ctrl or Alt, only keys that don't type text can be shortcuts on their own. A
        // two-step shortcut's second key can be anything, since the first step has already
        // been pressed.
        bool hasCtrlOrAlt = (first.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0;
        if (!hasCtrlOrAlt && !IsStandaloneKey(first.Key))
            return $"{first} is needed for typing and editing, so it can't start a shortcut. Add Ctrl or Alt, or use a function key.";

        if (_fixedShortcuts.TryGetValue(first, out string? fixedUse))
        {
            // Find Previous only acts while the Find bar is open, and otherwise leaves its keys
            // to the Quick Keys - which is how its default, Shift+F3, works.
            bool sharesWithQuickKeys = id == "Edit.FindPrevious" && !shortcut.IsChord && fixedUse == QuickKeysUse;
            if (!sharesWithQuickKeys)
                return $"{first} is used for {fixedUse} and can't be changed.";
        }

        return null;
    }

    // Keys that can be a shortcut with no Ctrl or Alt: the function keys and Delete.
    private static bool IsStandaloneKey(Key key) =>
        key is >= Key.F1 and <= Key.F24 or Key.Delete;

    #endregion
}
