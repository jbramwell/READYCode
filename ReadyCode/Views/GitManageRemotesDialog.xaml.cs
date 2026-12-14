// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ReadyCode.Git;

namespace ReadyCode.Views;

/// <summary>
/// What <see cref="GitManageRemotesDialog"/> asks the main window to do. Each action runs
/// through the main window, so it's reported (and refreshes everything) like any other Git
/// command; the window passed is the one to show further dialogs over.
/// </summary>
/// <param name="LoadRemotes">Reads the remotes, or null if they couldn't be read.</param>
/// <param name="Add">Asks for and adds a remote; returns its name, or null if none was added.</param>
/// <param name="Edit">Asks for and saves a remote's new name and URL; returns its name afterwards, or null if unchanged.</param>
/// <param name="Fetch">Fetches from a remote.</param>
/// <param name="Remove">Asks, then removes a remote.</param>
public sealed record GitRemoteActions(
    Func<Task<IReadOnlyList<GitRemote>?>> LoadRemotes,
    Func<Window, Task<string?>> Add,
    Func<Window, GitRemote, Task<string?>> Edit,
    Func<Window, GitRemote, Task> Fetch,
    Func<Window, GitRemote, Task> Remove);

/// <summary>
/// Lists the repository's remotes with buttons to add, edit, fetch from and remove them -
/// Git › Manage Remotes.
/// </summary>
public partial class GitManageRemotesDialog : Window
{
    #region Private Fields

    private readonly GitRemoteActions _actions;
    private bool _busy;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitManageRemotesDialog"/> class.
    /// </summary>
    /// <param name="actions">What the buttons do.</param>
    public GitManageRemotesDialog(GitRemoteActions actions)
    {
        _actions = actions;
        Opacity = 0;
        InitializeComponent();
        ContentRendered += (_, _) => Opacity = 1;
        Loaded += async (_, _) =>
        {
            await ReloadAsync(null);
            if (RemoteList.Items.Count == 0) AddButton.Focus();
            else (RemoteList.ItemContainerGenerator.ContainerFromItem(RemoteList.SelectedItem) as ListBoxItem)?.Focus();
        };
    }

    #endregion

    #region Private Methods

    // One row: the name, then where it fetches from (and pushes to, if that's different).
    private sealed record Row(GitRemote Remote, string Detail, string ToolTip);

    private async Task ReloadAsync(string? select)
    {
        string? keep = select ?? (RemoteList.SelectedItem as Row)?.Remote.Name;
        var remotes = await _actions.LoadRemotes() ?? [];
        var rows = remotes
            .Select(r => r.HasSeparatePushUrl
                ? new Row(r, $"{r.FetchUrl}  •  pushes to {r.PushUrl}", $"Fetches from {r.FetchUrl}\nPushes to {r.PushUrl}")
                : new Row(r, r.FetchUrl, r.FetchUrl))
            .ToList();
        RemoteList.ItemsSource = rows;
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RemoteList.SelectedItem = rows.FirstOrDefault(r => r.Remote.Name == keep) ?? rows.FirstOrDefault();
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        bool selected = RemoteList.SelectedItem is Row && !_busy;
        AddButton.IsEnabled    = !_busy;
        EditButton.IsEnabled   = selected;
        FetchButton.IsEnabled  = selected;
        RemoveButton.IsEnabled = selected;
    }

    // Runs one action with the buttons off, then shows the list as it now is.
    private async Task RunAsync(Func<Task<string?>> action)
    {
        if (_busy) return;
        _busy = true;
        UpdateButtons();
        string? select = null;
        try
        {
            select = await action();
        }
        finally
        {
            _busy = false;
            await ReloadAsync(select);
            Activate();
        }
    }

    private Task RunOnSelectedAsync(Func<Window, GitRemote, Task> action) =>
        RemoteList.SelectedItem is Row row
            ? RunAsync(async () => { await action(this, row.Remote); return null; })
            : Task.CompletedTask;

    private void RemoteList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private async void RemoteList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (EditButton.IsEnabled) await EditSelectedAsync();
    }

    private async void Add_Click(object sender, RoutedEventArgs e) => await RunAsync(() => _actions.Add(this));

    private async void Edit_Click(object sender, RoutedEventArgs e) => await EditSelectedAsync();

    private Task EditSelectedAsync() =>
        RemoteList.SelectedItem is Row row ? RunAsync(() => _actions.Edit(this, row.Remote)) : Task.CompletedTask;

    private async void Fetch_Click(object sender, RoutedEventArgs e) => await RunOnSelectedAsync(_actions.Fetch);

    private async void Remove_Click(object sender, RoutedEventArgs e) => await RunOnSelectedAsync(_actions.Remove);

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    #endregion
}
