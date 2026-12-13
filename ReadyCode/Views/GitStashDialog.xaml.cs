// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;

namespace ReadyCode.Views;

/// <summary>
/// Asks for an optional message before stashing, so the stash is easy to recognize in the list.
/// </summary>
public partial class GitStashDialog : Window
{
    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitStashDialog"/> class.
    /// </summary>
    /// <param name="title">The window title, such as "Stash All Changes".</param>
    /// <param name="prompt">What will be stashed.</param>
    public GitStashDialog(string title, string prompt)
    {
        Opacity = 0;
        InitializeComponent();
        Title = title;
        PromptText.Text = prompt;
        ContentRendered += (_, _) => Opacity = 1;
        Loaded += (_, _) => MessageTextBox.Focus();
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the message entered, or an empty string for Git's own.</summary>
    public string StashMessage => MessageTextBox.Text.Trim();

    #endregion

    #region Private Methods

    private void Stash_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    #endregion
}
