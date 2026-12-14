// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace ReadyCode.Shortcuts;

/// <summary>
/// The shortcut text that menus and tooltips show, for the active profile. Bind to its indexer
/// with a command ID (see <see cref="ShortcutExtension"/>); every binding updates when the
/// profile changes.
/// </summary>
public sealed class ShortcutDisplay : INotifyPropertyChanged
{
    #region Constructors

    private ShortcutDisplay() { }

    #endregion

    #region Events

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    #endregion

    #region Public Properties

    /// <summary>Gets the one instance that every binding uses.</summary>
    public static ShortcutDisplay Current { get; } = new();

    /// <summary>Gets the shortcuts in effect.</summary>
    public ShortcutMap Map { get; private set; } = ShortcutMap.Default;

    /// <summary>
    /// Gets a command's shortcut as shown in menus, or "" if it has none.
    /// </summary>
    /// <param name="id">The command's ID.</param>
    /// <returns>The shortcut text.</returns>
    public string this[string id] => Map.GetDisplayText(id);

    #endregion

    #region Public Methods

    /// <summary>
    /// Switches to a new set of shortcuts and updates everything bound to them.
    /// </summary>
    /// <param name="map">The shortcuts now in effect.</param>
    public void SetMap(ShortcutMap map)
    {
        Map = map;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Binding.IndexerName));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Map)));
    }

    /// <summary>
    /// Returns a label followed by a command's shortcut in parentheses, as tooltips show it -
    /// "Search (Ctrl+Shift+F)" - or just the label if the command has no shortcut.
    /// </summary>
    /// <param name="label">The text before the shortcut.</param>
    /// <param name="id">The command's ID.</param>
    /// <returns>The tooltip text.</returns>
    public string ToolTipFor(string label, string id) => WithLabel(label, this[id]);

    /// <summary>
    /// Returns a label followed by shortcut text in parentheses, or just the label if the text
    /// is empty.
    /// </summary>
    /// <param name="label">The text before the shortcut.</param>
    /// <param name="shortcutText">The shortcut text.</param>
    /// <returns>The combined text.</returns>
    public static string WithLabel(string label, string? shortcutText) =>
        string.IsNullOrEmpty(shortcutText) ? label : $"{label} ({shortcutText})";

    /// <summary>
    /// Creates a binding to a command's shortcut text, for menu items built in code.
    /// </summary>
    /// <param name="id">The command's ID.</param>
    /// <param name="label">If given, the binding produces "label (shortcut)", as a tooltip.</param>
    /// <returns>The binding.</returns>
    public static Binding CreateBinding(string id, string? label = null) => new($"[{id}]")
    {
        Source = Current,
        Mode = BindingMode.OneWay,
        Converter = label == null ? null : LabelConverter.Instance,
        ConverterParameter = label,
    };

    #endregion

    #region Private Classes

    private sealed class LabelConverter : IValueConverter
    {
        public static LabelConverter Instance { get; } = new();

        public object Convert(object value, Type targetType, object? parameter, CultureInfo culture) =>
            WithLabel((string?)parameter ?? "", value as string);

        public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    #endregion
}

/// <summary>
/// XAML shorthand for a command's current shortcut text:
/// <c>InputGestureText="{sc:Shortcut File.Save}"</c>, or for a tooltip with the shortcut after a
/// label, <c>ToolTip="{sc:Shortcut Edit.FindInFiles, Label=Search}"</c>.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class ShortcutExtension : MarkupExtension
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ShortcutExtension"/> class.
    /// </summary>
    public ShortcutExtension() { }

    /// <summary>
    /// Initializes a new instance of the <see cref="ShortcutExtension"/> class.
    /// </summary>
    /// <param name="id">The command's ID.</param>
    public ShortcutExtension(string id) => Id = id;

    /// <summary>Gets or sets the command's ID, e.g. "File.Save".</summary>
    [ConstructorArgument("id")]
    public string Id { get; set; } = "";

    /// <summary>Gets or sets the text shown before the shortcut, for a tooltip; null for just the shortcut.</summary>
    public string? Label { get; set; }

    /// <inheritdoc/>
    public override object ProvideValue(IServiceProvider serviceProvider) =>
        ShortcutDisplay.CreateBinding(Id, Label).ProvideValue(serviceProvider);
}
