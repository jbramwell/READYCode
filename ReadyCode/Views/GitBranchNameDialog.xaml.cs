// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;

namespace ReadyCode.Views;

/// <summary>
/// Asks for a branch name: for a new branch (with the branch it's based on, and whether to
/// switch to it), or a new name for an existing one. The name is checked before closing.
/// </summary>
public partial class GitBranchNameDialog : Window
{
    #region Private Fields

    private readonly Func<string, Task<string?>> _validate;
    private readonly Func<Task<string?>>? _chooseBase;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitBranchNameDialog"/> class for a new branch.
    /// </summary>
    /// <param name="initialName">The name to start with, such as one typed in the branch picker.</param>
    /// <param name="basedOn">The branch to start from at first, normally the current one.</param>
    /// <param name="chooseBase">Shows the branch picker and returns the branch chosen, or null.</param>
    /// <param name="validate">Returns why a name can't be used, or null if it can.</param>
    public GitBranchNameDialog(string initialName, string basedOn, Func<Task<string?>> chooseBase, Func<string, Task<string?>> validate)
        : this(validate)
    {
        _chooseBase = chooseBase;
        Title = "New Branch";
        NameBox.Text = initialName;
        BasedOn = basedOn;
        BasedOnText.Text = basedOn;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="GitBranchNameDialog"/> class for renaming a branch.
    /// </summary>
    /// <param name="currentName">The branch's name now.</param>
    /// <param name="validate">Returns why a name can't be used, or null if it can.</param>
    public GitBranchNameDialog(string currentName, Func<string, Task<string?>> validate)
        : this(validate)
    {
        Title = $"Rename Branch \"{currentName}\"";
        NameBox.Text = currentName;
        BasedOnPanel.Visibility = Visibility.Collapsed;
        OkButton.Content = "Rename";
        BasedOn = string.Empty;
    }

    private GitBranchNameDialog(Func<string, Task<string?>> validate)
    {
        _validate = validate;
        Opacity = 0;
        InitializeComponent();
        ContentRendered += (_, _) => Opacity = 1;
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the name entered.</summary>
    public string BranchName => NameBox.Text.Trim();

    /// <summary>Gets the branch the new branch starts from.</summary>
    public string BasedOn { get; private set; } = string.Empty;

    /// <summary>Gets whether to switch to the new branch.</summary>
    public bool SwitchToBranch => SwitchCheckBox.IsChecked == true;

    #endregion

    #region Private Methods

    private async void BasedOn_Click(object sender, RoutedEventArgs e)
    {
        if (_chooseBase == null) return;
        if (await _chooseBase() is { } chosen)
        {
            BasedOn = chosen;
            BasedOnText.Text = chosen;
        }
        Activate();
        NameBox.Focus();
    }

    private async void Ok_Click(object sender, RoutedEventArgs e)
    {
        OkButton.IsEnabled = false;
        try
        {
            if (await _validate(BranchName) is { } problem)
            {
                ErrorText.Text = problem;
                ErrorText.Visibility = Visibility.Visible;
                NameBox.Focus();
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
