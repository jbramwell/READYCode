// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;
using ReadyCode.Git;

namespace ReadyCode.Views;

/// <summary>
/// Asks for a remote's name and URL: for a new remote, or to change an existing one. Both are
/// checked before the dialog closes.
/// </summary>
public partial class GitRemoteDialog : Window
{
    #region Private Fields

    private readonly Func<string, Task<string?>> _validateName;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitRemoteDialog"/> class for adding a remote.
    /// </summary>
    /// <param name="initialName">The name to start with: "origin" when there are no remotes yet.</param>
    /// <param name="initialUrl">The URL to start with, such as one on the clipboard.</param>
    /// <param name="validateName">Returns why a name can't be used, or null if it can.</param>
    public GitRemoteDialog(string initialName, string initialUrl, Func<string, Task<string?>> validateName)
        : this(validateName)
    {
        Title = "Add Remote";
        NameBox.Text = initialName;
        UrlBox.Text = initialUrl;
        Loaded += (_, _) =>
        {
            // Straight to whichever box still needs filling in.
            var box = initialName.Length > 0 && initialUrl.Length == 0 ? UrlBox : NameBox;
            box.Focus();
            box.SelectAll();
        };
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="GitRemoteDialog"/> class for editing a remote.
    /// </summary>
    /// <param name="remote">The remote.</param>
    /// <param name="validateName">Returns why a name can't be used, or null if it can.</param>
    public GitRemoteDialog(GitRemote remote, Func<string, Task<string?>> validateName)
        : this(validateName)
    {
        Title = $"Edit Remote \"{remote.Name}\"";
        NameBox.Text = remote.Name;
        UrlBox.Text = remote.FetchUrl;
        OkButton.Content = "Save";
        FetchCheckBox.Visibility = Visibility.Collapsed;
        if (remote.HasSeparatePushUrl)
            UrlHint.Text = $"This changes where Git fetches from. Pushes keep going to {remote.PushUrl}.";
        Loaded += (_, _) => { UrlBox.Focus(); UrlBox.SelectAll(); };
    }

    private GitRemoteDialog(Func<string, Task<string?>> validateName)
    {
        _validateName = validateName;
        Opacity = 0;
        InitializeComponent();
        ContentRendered += (_, _) => Opacity = 1;
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the name entered.</summary>
    public string RemoteName => NameBox.Text.Trim();

    /// <summary>Gets the URL entered.</summary>
    public string Url => UrlBox.Text.Trim();

    /// <summary>Gets whether to fetch from a newly added remote.</summary>
    public bool FetchAfterAdding => FetchCheckBox.Visibility == Visibility.Visible && FetchCheckBox.IsChecked == true;

    #endregion

    #region Private Methods

    private async void Ok_Click(object sender, RoutedEventArgs e)
    {
        OkButton.IsEnabled = false;
        try
        {
            string? problem = await _validateName(RemoteName);
            var focus = NameBox;
            if (problem == null && Url.Length == 0)
            {
                problem = "Enter the remote's URL. GitHub shows it under Code on the repository's page.";
                focus = UrlBox;
            }

            if (problem != null)
            {
                ErrorText.Text = problem;
                ErrorText.Visibility = Visibility.Visible;
                focus.Focus();
                return;
            }
            DialogResult = true;
        }
        finally
        {
            OkButton.IsEnabled = true;
        }
    }

    #endregion
}
