// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using ReadyCode.Settings;
using ReadyCode.Shortcuts;

namespace ReadyCode.ViewModels;

/// <summary>
/// Settings › Keyboard Shortcuts: choosing a shortcut profile and changing the shortcuts in it.
/// Changes are made to copies of the profiles and saved by <see cref="ApplyTo"/> when Settings
/// closes with OK.
/// </summary>
public sealed class KeyboardShortcutsViewModel : INotifyPropertyChanged
{
    #region Private Fields

    // How long after one key press another one makes a two-step shortcut, in the capture box.
    private static readonly TimeSpan _secondStepWindow = TimeSpan.FromSeconds(2);

    private readonly ShortcutProfileEditor _editor;
    private string _searchText = "";
    private ShortcutRow? _selectedRow;
    private KeySequence? _capturedShortcut;
    private DateTime _capturedAt;
    private string _message = "";
    private bool _isMessageError;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="KeyboardShortcutsViewModel"/> class.
    /// </summary>
    /// <param name="settings">The settings holding the saved profiles; not changed until <see cref="ApplyTo"/>.</param>
    /// <param name="fixedShortcuts">Keys that can't be given to a command, and what they do.</param>
    public KeyboardShortcutsViewModel(AppSettings settings, IReadOnlyDictionary<KeyChord, string> fixedShortcuts)
    {
        _editor = new ShortcutProfileEditor(settings.ShortcutProfiles, settings.ActiveShortcutProfile, fixedShortcuts);
        Rows = new ObservableCollection<ShortcutRow>(ShortcutCatalog.All.Select(d => new ShortcutRow(d)));
        RowsView = new ListCollectionView(Rows) { Filter = MatchesSearch };
        RowsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ShortcutRow.Category)));
        RefreshProfiles();
        RefreshRows();
    }

    #endregion

    #region Events

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    #endregion

    #region Public Properties

    /// <summary>Gets the profiles to choose from, Default first.</summary>
    public ObservableCollection<ShortcutProfileOption> ProfileOptions { get; } = [];

    /// <summary>Gets whether the active profile can be renamed, deleted or reset (anything but Default).</summary>
    public bool CanEditProfile => !_editor.IsDefaultActive;

    /// <summary>Gets whether the Default profile is active.</summary>
    public bool IsDefaultActive => _editor.IsDefaultActive;

    /// <summary>Gets the active profile's name.</summary>
    public string ActiveProfileName => _editor.ActiveName;

    /// <summary>Gets one row per command, in menu order.</summary>
    public ObservableCollection<ShortcutRow> Rows { get; }

    /// <summary>Gets the rows grouped by menu and filtered by <see cref="SearchText"/>, for the list.</summary>
    public ListCollectionView RowsView { get; }

    /// <summary>
    /// Gets or sets the search text: rows whose command, menu or shortcut contains it are shown.
    /// </summary>
    public string SearchText
    {
        get => _searchText;
        set { if (_searchText == value) return; _searchText = value; OnPropertyChanged(); RowsView.Refresh(); }
    }

    /// <summary>Gets or sets the command being changed.</summary>
    public ShortcutRow? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (_selectedRow == value) return;
            _selectedRow = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedTitle));
            OnPropertyChanged(nameof(HasSelection));
            ClearCapture();
            OnCaptureBoxChanged();
            SetMessage("");
        }
    }

    /// <summary>Gets whether a command is selected.</summary>
    public bool HasSelection => _selectedRow != null;

    /// <summary>Gets the selected command's menu and name, e.g. "File › Save".</summary>
    public string SelectedTitle => _selectedRow == null ? "Select a command in the list." : $"{_selectedRow.Category} › {_selectedRow.Name}";

    /// <summary>Gets the keys pressed in the capture box, or null if none yet.</summary>
    public KeySequence? CapturedShortcut
    {
        get => _capturedShortcut;
        private set
        {
            _capturedShortcut = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CapturedText));
            OnPropertyChanged(nameof(HasCapturedShortcut));
            OnCaptureBoxChanged();
        }
    }

    /// <summary>Gets the keys pressed in the capture box, as text.</summary>
    public string CapturedText => _capturedShortcut?.ToString() ?? "";

    /// <summary>Gets whether keys have been pressed in the capture box.</summary>
    public bool HasCapturedShortcut => _capturedShortcut != null;

    /// <summary>
    /// Gets the text in the capture box: the keys pressed in it or, until some are, the selected
    /// command's current shortcut (see <see cref="IsShowingCurrentShortcut"/>).
    /// </summary>
    public string CaptureBoxText => _capturedShortcut?.ToString() ?? _selectedRow?.ShortcutText ?? "";

    /// <summary>
    /// Gets whether the capture box shows the selected command's current shortcut rather than
    /// keys pressed in it, so it can be shown dimmed.
    /// </summary>
    public bool IsShowingCurrentShortcut => _capturedShortcut == null && CaptureBoxText.Length > 0;

    /// <summary>Gets the result of the last change, or why it couldn't be made.</summary>
    public string Message => _message;

    /// <summary>Gets whether <see cref="Message"/> is an error.</summary>
    public bool IsMessageError => _isMessageError;

    #endregion

    #region Public Methods

    /// <summary>
    /// Records a key press in the capture box. A second press within two seconds of the first
    /// makes a two-step shortcut (Ctrl+K Ctrl+O); after that, or after a pause, a press starts over.
    /// </summary>
    /// <param name="chord">The key and modifiers pressed.</param>
    /// <param name="now">The time of the press.</param>
    public void CaptureKey(KeyChord chord, DateTime now)
    {
        if (chord.IsModifierOnly) return;
        bool isSecondStep = _capturedShortcut is { IsChord: false } && now - _capturedAt <= _secondStepWindow;
        CapturedShortcut = isSecondStep ? new KeySequence(_capturedShortcut!.First, chord) : new KeySequence(chord);
        _capturedAt = now;
        SetMessage("");
    }

    /// <summary>Clears the capture box.</summary>
    public void ClearCapture() => CapturedShortcut = null;

    /// <summary>
    /// Checks the captured keys for the selected command (see <see cref="ShortcutProfileEditor.Check"/>).
    /// </summary>
    /// <returns>The result, or null if there's no command selected or no keys captured.</returns>
    public ShortcutCheck? CheckCaptured() =>
        _selectedRow == null || _capturedShortcut == null ? null : _editor.Check(_selectedRow.Id, _capturedShortcut);

    /// <summary>
    /// Gives the selected command the captured keys, taking them from any other command. The
    /// active profile must not be Default; see <see cref="CreateProfile"/>.
    /// </summary>
    public void AssignCaptured()
    {
        if (_selectedRow == null || _capturedShortcut == null) return;
        var check = _editor.Check(_selectedRow.Id, _capturedShortcut);
        if (check.Error != null) { SetMessage(check.Error, isError: true); return; }

        _editor.SetShortcut(_selectedRow.Id, _capturedShortcut);
        string taken = check.Clashes.Count == 0 ? "" : $" It was taken from {string.Join(", ", check.Clashes.Select(Describe))}.";
        SetMessage($"{_selectedRow.Name} is now {_capturedShortcut}.{taken}");
        ClearCapture();
        RefreshRows();
    }

    /// <summary>Takes away the selected command's shortcuts in the active profile.</summary>
    public void RemoveSelected()
    {
        if (_selectedRow == null) return;
        _editor.RemoveShortcuts(_selectedRow.Id);
        SetMessage($"{_selectedRow.Name} has no shortcut now.");
        RefreshRows();
    }

    /// <summary>Gives the selected command its default shortcuts again in the active profile.</summary>
    public void ResetSelected()
    {
        if (_selectedRow == null) return;
        _editor.ResetToDefault(_selectedRow.Id);
        SetMessage($"{_selectedRow.Name} has its default shortcut again.");
        RefreshRows();
    }

    /// <summary>Gives every command its default shortcuts again in the active profile.</summary>
    public void ResetAll()
    {
        _editor.ResetAll();
        SetMessage($"Every shortcut in \"{_editor.ActiveName}\" is back to its default.");
        RefreshRows();
    }

    /// <summary>Makes a profile the active one.</summary>
    /// <param name="name">The profile's name.</param>
    public void SelectProfile(string name)
    {
        if (string.Equals(name, _editor.ActiveName, StringComparison.OrdinalIgnoreCase)) return;
        _editor.SelectProfile(name);
        SetMessage("");
        RefreshProfiles();
        RefreshRows();
    }

    /// <summary>Returns why a name can't be used for a profile, or null if it can.</summary>
    /// <param name="name">The proposed name.</param>
    /// <param name="renaming">Whether the active profile is being renamed (and may keep its name).</param>
    /// <returns>The problem, or null.</returns>
    public string? ValidateProfileName(string name, bool renaming) =>
        _editor.ValidateProfileName(name, renaming ? _editor.Active : null);

    /// <summary>Suggests an unused name for a new profile.</summary>
    /// <returns>The name.</returns>
    public string SuggestProfileName() => _editor.SuggestProfileName();

    /// <summary>Creates a profile with the active profile's shortcuts and makes it active.</summary>
    /// <param name="name">The new profile's name, already checked.</param>
    public void CreateProfile(string name)
    {
        _editor.CreateProfile(name);
        SetMessage($"Created \"{_editor.ActiveName}\".");
        RefreshProfiles();
        RefreshRows();
    }

    /// <summary>Renames the active profile.</summary>
    /// <param name="name">The new name, already checked.</param>
    public void RenameProfile(string name)
    {
        _editor.RenameActive(name);
        RefreshProfiles();
    }

    /// <summary>Deletes the active profile and makes Default active.</summary>
    public void DeleteProfile()
    {
        string name = _editor.ActiveName;
        _editor.DeleteActive();
        SetMessage($"Deleted \"{name}\".");
        RefreshProfiles();
        RefreshRows();
    }

    /// <summary>
    /// Copies the profiles, and which one is active, into <paramref name="settings"/>.
    /// </summary>
    /// <param name="settings">The settings to update.</param>
    public void ApplyTo(AppSettings settings)
    {
        settings.ShortcutProfiles = _editor.Profiles.Select(p => p.Clone(p.Name)).ToList();
        settings.ActiveShortcutProfile = _editor.ActiveName;
    }

    /// <summary>Describes a command for messages, e.g. "File › Save".</summary>
    /// <param name="definition">The command.</param>
    /// <returns>The description.</returns>
    public static string Describe(ShortcutDefinition definition) => $"{definition.Category} › {definition.Name}";

    #endregion

    #region Private Methods

    private bool MatchesSearch(object item)
    {
        if (string.IsNullOrWhiteSpace(_searchText) || item is not ShortcutRow row) return true;
        string text = _searchText.Trim();
        return row.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
            || row.Category.Contains(text, StringComparison.OrdinalIgnoreCase)
            || row.ShortcutText.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshRows()
    {
        var map = _editor.Map;
        foreach (var row in Rows)
            row.Update(string.Join(", ", map.Get(row.Id)), _editor.IsChanged(row.Id));
        RowsView.Refresh();
        OnCaptureBoxChanged();
    }

    private void OnCaptureBoxChanged()
    {
        OnPropertyChanged(nameof(CaptureBoxText));
        OnPropertyChanged(nameof(IsShowingCurrentShortcut));
    }

    private void RefreshProfiles()
    {
        ProfileOptions.Clear();
        ProfileOptions.Add(new ShortcutProfileOption(ShortcutProfile.DefaultName, _editor.IsDefaultActive, SelectProfile));
        foreach (var profile in _editor.Profiles.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
            ProfileOptions.Add(new ShortcutProfileOption(profile.Name, ReferenceEquals(profile, _editor.Active), SelectProfile));
        OnPropertyChanged(nameof(CanEditProfile));
        OnPropertyChanged(nameof(IsDefaultActive));
        OnPropertyChanged(nameof(ActiveProfileName));
    }

    private void SetMessage(string message, bool isError = false)
    {
        _message = message;
        _isMessageError = isError;
        OnPropertyChanged(nameof(Message));
        OnPropertyChanged(nameof(IsMessageError));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    #endregion
}

/// <summary>
/// One command in Settings › Keyboard Shortcuts' list.
/// </summary>
public sealed class ShortcutRow : INotifyPropertyChanged
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ShortcutRow"/> class.
    /// </summary>
    /// <param name="definition">The command.</param>
    public ShortcutRow(ShortcutDefinition definition) => Definition = definition;

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Gets the command.</summary>
    public ShortcutDefinition Definition { get; }

    /// <summary>Gets the command's ID.</summary>
    public string Id => Definition.Id;

    /// <summary>Gets the menu it's in.</summary>
    public string Category => Definition.Category;

    /// <summary>Gets its name within the menu.</summary>
    public string Name => Definition.Name;

    /// <summary>Gets its shortcuts in the active profile, e.g. "Ctrl+S"; "" if none.</summary>
    public string ShortcutText { get; private set; } = "";

    /// <summary>Gets whether its shortcuts differ from the Default profile's.</summary>
    public bool IsChanged { get; private set; }

    /// <summary>
    /// Gets the text shown in the list: <see cref="ShortcutText"/>, or "None" when the profile
    /// has taken away a default shortcut, so the change is visible.
    /// </summary>
    public string DisplayText => ShortcutText.Length == 0 && IsChanged ? "None" : ShortcutText;

    /// <summary>
    /// Updates the row for the active profile.
    /// </summary>
    /// <param name="shortcutText">The command's shortcuts as text.</param>
    /// <param name="isChanged">Whether they differ from the defaults.</param>
    public void Update(string shortcutText, bool isChanged)
    {
        ShortcutText = shortcutText;
        IsChanged = isChanged;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShortcutText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChanged)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayText)));
    }
}

/// <summary>
/// A shortcut profile to choose in Settings › Keyboard Shortcuts, shown as a radio button.
/// </summary>
public sealed class ShortcutProfileOption
{
    private readonly Action<string> _select;
    private bool _isActive;

    /// <summary>
    /// Initializes a new instance of the <see cref="ShortcutProfileOption"/> class.
    /// </summary>
    /// <param name="name">The profile's name.</param>
    /// <param name="isActive">Whether it's the active profile.</param>
    /// <param name="select">Makes the profile active when its radio button is checked.</param>
    public ShortcutProfileOption(string name, bool isActive, Action<string> select)
    {
        Name = name;
        _isActive = isActive;
        _select = select;
    }

    /// <summary>Gets the profile's name.</summary>
    public string Name { get; }

    /// <summary>Gets or sets whether it's the active profile; checking it makes it active.</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            if (value) _select(Name);
        }
    }
}
