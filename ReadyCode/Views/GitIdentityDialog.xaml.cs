// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;

namespace ReadyCode.Views;

/// <summary>
/// Asks for the name and email Git records with each commit - shown when a commit fails because
/// neither is set up yet.
/// </summary>
public partial class GitIdentityDialog : Window
{
    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitIdentityDialog"/> class.
    /// </summary>
    public GitIdentityDialog()
    {
        Opacity = 0;
        InitializeComponent();
        ContentRendered += (_, _) => Opacity = 1;
        Loaded += (_, _) => NameBox.Focus();
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the name entered.</summary>
    public string AuthorName => NameBox.Text.Trim();

    /// <summary>Gets the email address entered.</summary>
    public string AuthorEmail => EmailBox.Text.Trim();

    /// <summary>Gets whether to save the identity for every repository rather than just this one.</summary>
    public bool IsGlobal => GlobalCheckBox.IsChecked == true;

    #endregion

    #region Private Methods

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (AuthorName.Length == 0 || AuthorEmail.Length == 0)
        {
            ErrorText.Text = "Enter both a name and an email address.";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        DialogResult = true;
    }

    #endregion
}
