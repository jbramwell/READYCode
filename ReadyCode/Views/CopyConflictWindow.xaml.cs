// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;
using ReadyCode.Transfer;

namespace ReadyCode.Views;

/// <summary>
/// Asks whether to replace or skip a file that already exists where another is being copied.
/// </summary>
public partial class CopyConflictWindow : Window
{
    #region Private Fields

    private ConflictChoice _choice = ConflictChoice.Cancel;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="CopyConflictWindow"/> class.
    /// </summary>
    /// <param name="conflict">The two files with the same name.</param>
    /// <param name="isOnlyFile">Whether this is the only file being copied, so there can't be more questions.</param>
    /// <param name="hasUnsavedEdits">Whether the existing file is open in a tab with unsaved edits.</param>
    public CopyConflictWindow(CopyConflict conflict, bool isOnlyFile = false, bool hasUnsavedEdits = false)
    {
        InitializeComponent();
        PromptText.Text = $"The destination already has a file named \"{conflict.Existing.Name}\".";
        SizesText.Text = $"Existing file: {conflict.Existing.Size:N0} bytes\nFile being copied: {conflict.Source.Size:N0} bytes";
        if (hasUnsavedEdits) SizesText.Text += "\n\nThe existing file is open with unsaved edits. They'll stay in its tab.";
        if (isOnlyFile) AllCheckBox.Visibility = Visibility.Collapsed;
        Loaded += (_, _) => SkipButton.Focus();
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the answer. Closing the window counts as Cancel.</summary>
    public ConflictAnswer Answer => new(_choice, AllCheckBox.IsChecked == true);

    #endregion

    #region Private Methods

    private void Replace_Click(object sender, RoutedEventArgs e) => Choose(ConflictChoice.Replace);

    private void Skip_Click(object sender, RoutedEventArgs e) => Choose(ConflictChoice.Skip);

    private void Choose(ConflictChoice choice)
    {
        _choice = choice;
        DialogResult = true;
    }

    #endregion
}
