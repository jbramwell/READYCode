// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using ReadyCode.Git;

namespace ReadyCode.Views;

// Git › Local Repositories: the repositories among the recently opened folders, as in Visual
// Studio's menu of the same name, plus Open Local Repository... to open any other.
public partial class MainWindow
{
    #region Private Methods

    // Rebuilt each time the submenu opens, so it reflects the folder open now and any repository
    // created or deleted since.
    private void GitLocalRepositoriesMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != GitLocalRepositoriesMenu) return;

        var menu = GitLocalRepositoriesMenu;
        menu.Items.Clear();

        string? openRoot = _gitRepository == null ? null : Path.TrimEndingDirectorySeparator(_gitRepository.Root);
        var repositories = GitLocalRepositories.FromRecentFolders(ViewModel.Settings.RecentFolders, GitRepository.FindWorkTreeRoot);
        foreach (var repository in repositories)
            menu.Items.Add(LocalRepositoryMenuItem(repository, isOpen: string.Equals(repository.Root, openRoot, StringComparison.OrdinalIgnoreCase)));

        if (repositories.Count == 0)
            menu.Items.Add(new MenuItem { Header = "No recent repositories", IsEnabled = false });

        menu.Items.Add(new Separator());
        var open = new MenuItem { Header = "_Open Local Repository..." };
        open.Click += (_, _) => OpenFolderDialog();
        menu.Items.Add(open);
    }

    // The repository's name, with the folder it opens shown dimmed on the right (where a menu
    // shows shortcut keys), as Visual Studio does. The open repository is checked.
    private MenuItem LocalRepositoryMenuItem(GitLocalRepository repository, bool isOpen)
    {
        var item = new MenuItem
        {
            Header = repository.Name.Replace("_", "__"),
            InputGestureText = repository.Folder,
            ToolTip = isOpen ? $"{repository.Folder} (open now)" : repository.Folder,
            IsCheckable = false,
            IsChecked = isOpen,
        };
        if (!isOpen)
            item.Click += (_, _) => OpenRecentFolder(repository.Folder);
        return item;
    }

    #endregion
}
