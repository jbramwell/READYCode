// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;
using System.Windows;
using Microsoft.Win32;
using ReadyCode.Git;

namespace ReadyCode.Views;

/// <summary>
/// Asks for a repository URL and where to put the clone - Git › Clone Repository.
/// </summary>
public partial class GitCloneDialog : Window
{
    #region Private Fields

    // The folder name follows the URL until the user types their own.
    private bool _nameEdited;
    private bool _settingName;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitCloneDialog"/> class.
    /// </summary>
    /// <param name="initialUrl">A URL to start with, such as one on the clipboard, or empty.</param>
    /// <param name="parentFolder">The folder to clone into at first.</param>
    public GitCloneDialog(string initialUrl, string parentFolder)
    {
        Opacity = 0;
        InitializeComponent();
        ContentRendered += (_, _) => Opacity = 1;
        Loaded += (_, _) => { UrlBox.Focus(); UrlBox.SelectAll(); };
        ParentBox.Text = parentFolder;
        UrlBox.Text = initialUrl;
        UpdateTarget();
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the URL entered.</summary>
    public string Url => UrlBox.Text.Trim();

    /// <summary>Gets the folder the clone goes in (the parent folder).</summary>
    public string ParentFolder => ParentBox.Text.Trim();

    /// <summary>Gets the full path of the new folder.</summary>
    public string TargetFolder => Path.Combine(ParentFolder, NameBox.Text.Trim());

    #endregion

    #region Public Methods

    /// <summary>
    /// Gets whether text looks like a repository URL worth filling in from the clipboard.
    /// </summary>
    /// <param name="text">The text.</param>
    public static bool LooksLikeRepositoryUrl(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Contains('\n') || text.Contains(' ')) return false;
        return text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("git@", StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region Private Methods

    private void UrlBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_nameEdited)
        {
            _settingName = true;
            NameBox.Text = GitRepository.GetCloneFolderName(UrlBox.Text);
            _settingName = false;
        }
        UpdateTarget();
    }

    private void Path_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (sender == NameBox && !_settingName) _nameEdited = NameBox.Text.Length > 0;
        UpdateTarget();
    }

    private void UpdateTarget()
    {
        if (TargetText == null) return;
        TargetText.Text = ParentFolder.Length > 0 && NameBox.Text.Trim().Length > 0
            ? $"The repository will be cloned into {TargetFolder}"
            : string.Empty;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Clone Into" };
        if (Directory.Exists(ParentFolder)) dialog.InitialDirectory = ParentFolder;
        if (dialog.ShowDialog(this) == true) ParentBox.Text = dialog.FolderName;
    }

    private void Clone_Click(object sender, RoutedEventArgs e)
    {
        if (Validate() is { } problem)
        {
            ErrorText.Text = problem;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }
        DialogResult = true;
    }

    private string? Validate()
    {
        if (Url.Length == 0) return "Enter the repository's URL.";
        if (ParentFolder.Length == 0) return "Choose the folder to clone into.";
        string name = NameBox.Text.Trim();
        if (name.Length == 0) return "Enter a name for the new folder.";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return $"\"{name}\" can't be used as a folder name.";

        try
        {
            if (!Path.IsPathFullyQualified(ParentFolder)) return "Enter a full path for the folder to clone into, such as C:\\Projects.";
            string target = TargetFolder;
            if (File.Exists(target)) return $"There's already a file named \"{name}\" there.";
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
                return $"The folder \"{target}\" already exists and isn't empty. Choose another name or location.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return $"Can't use that folder: {ex.Message}";
        }
        return null;
    }

    #endregion
}
