// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;

namespace ReadyCode.Views;

/// <summary>
/// Asks for a keyboard shortcut profile's name, for a new profile or to rename one. The name is
/// checked before the dialog closes.
/// </summary>
public partial class ShortcutProfileNameDialog : Window
{
    #region Private Fields

    private readonly Func<string, string?> _validate;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="ShortcutProfileNameDialog"/> class.
    /// </summary>
    /// <param name="title">The window title, e.g. "New Shortcut Profile".</param>
    /// <param name="initialName">The name to start with.</param>
    /// <param name="okText">The OK button's text, e.g. "Create" or "Rename".</param>
    /// <param name="validate">Returns why a name can't be used, or null if it can.</param>
    /// <param name="prompt">Text shown above the name, or null for none.</param>
    public ShortcutProfileNameDialog(string title, string initialName, string okText, Func<string, string?> validate, string? prompt = null)
    {
        _validate = validate;
        Opacity = 0;
        InitializeComponent();
        Title = title;
        NameBox.Text = initialName;
        OkButton.Content = okText;
        if (prompt != null)
        {
            PromptText.Text = prompt;
            PromptText.Visibility = Visibility.Visible;
        }
        ContentRendered += (_, _) => Opacity = 1;
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the name entered.</summary>
    public string ProfileName => NameBox.Text.Trim();

    #endregion

    #region Private Methods

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (_validate(ProfileName) is { } problem)
        {
            ErrorText.Text = problem;
            ErrorText.Visibility = Visibility.Visible;
            NameBox.Focus();
            return;
        }
        DialogResult = true;
    }

    #endregion
}
