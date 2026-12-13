// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ReadyCode.Git;
using ReadyCode.Models;

namespace ReadyCode.Views;

/// <summary>
/// What the user chose in a <see cref="GitBranchPicker"/>.
/// </summary>
public enum GitBranchPickerChoice
{
    /// <summary>Nothing: the picker was dismissed.</summary>
    None,

    /// <summary>A branch, in <see cref="GitBranchPickerResult.Branch"/>.</summary>
    Branch,

    /// <summary>"Create new branch", with any name typed in <see cref="GitBranchPickerResult.Text"/>.</summary>
    Create,

    /// <summary>"Create new branch from...", with any name typed in <see cref="GitBranchPickerResult.Text"/>.</summary>
    CreateFrom,
}

/// <summary>
/// The outcome of a <see cref="GitBranchPicker"/>.
/// </summary>
/// <param name="Choice">What was chosen.</param>
/// <param name="Branch">The branch, when <paramref name="Choice"/> is <see cref="GitBranchPickerChoice.Branch"/>.</param>
/// <param name="Text">What was typed in the filter box.</param>
public sealed record GitBranchPickerResult(GitBranchPickerChoice Choice, GitBranch? Branch, string Text);

/// <summary>
/// A VS Code-style quick pick for branches, shown at the top of the main window: type to filter,
/// arrow keys and Enter to choose. It closes when it loses focus, like VS Code's.
/// </summary>
public partial class GitBranchPicker : Window
{
    #region Private Fields

    private readonly IReadOnlyList<GitBranch> _branches;
    private readonly bool _offerCreate;
    private readonly TaskCompletionSource<GitBranchPickerResult> _result = new();
    private bool _closing;

    // Losing focus closes the picker only once it's fully up: a menu that's closing as the picker
    // opens hands focus back to the main window for a moment.
    private bool _armed;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="GitBranchPicker"/> class.
    /// </summary>
    /// <param name="branches">The branches to list, local ones first.</param>
    /// <param name="placeholder">The hint shown in the empty filter box.</param>
    /// <param name="offerCreate">Whether to offer "Create new branch" entries at the top.</param>
    public GitBranchPicker(IReadOnlyList<GitBranch> branches, string placeholder, bool offerCreate)
    {
        _branches = branches;
        _offerCreate = offerCreate;
        InitializeComponent();
        PlaceholderText.Text = placeholder;
        Loaded += (_, _) => FilterBox.Focus();
        ContentRendered += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            _armed = true;
            if (!IsActive) Activate();
            FilterBox.Focus();
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Deactivated += (_, _) => { if (_armed) Finish(null); };
        Rebuild();
    }

    #endregion

    #region Public Methods

    /// <summary>
    /// Shows the picker near the top of <paramref name="owner"/> and waits for a choice. The
    /// owner stays usable; clicking it dismisses the picker.
    /// </summary>
    /// <param name="owner">The window to show it over.</param>
    public Task<GitBranchPickerResult> PickAsync(Window owner)
    {
        Owner = owner;
        var topLeft = owner.WindowState == WindowState.Maximized
            ? owner.PointToScreen(new Point(0, 0))
            : new Point(owner.Left, owner.Top);
        var source = PresentationSource.FromVisual(owner);
        double scaleX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1;
        double scaleY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1;
        if (owner.WindowState == WindowState.Maximized)
            topLeft = new Point(topLeft.X * scaleX, topLeft.Y * scaleY);

        Left = topLeft.X + Math.Max(0, (owner.ActualWidth - Width) / 2);
        Top  = topLeft.Y + 60;
        // After whatever opened it (a menu, a click) has finished with the focus.
        Dispatcher.BeginInvoke(Show, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        return _result.Task;
    }

    #endregion

    #region Private Methods

    // One row: a section heading, a "create" action, or a branch.
    private sealed record Entry(string Label, string Detail, string Icon, bool IsHeader, bool IsCurrent,
        GitBranchPickerChoice Choice, GitBranch? Branch);

    private void Rebuild()
    {
        string text = FilterBox.Text.Trim();
        PlaceholderText.Visibility = FilterBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var entries = new List<Entry>();
        if (_offerCreate)
        {
            entries.Add(new Entry(text.Length == 0 ? "Create new branch..." : $"Create new branch \"{text}\"",
                string.Empty, "", false, false, GitBranchPickerChoice.Create, null));
            entries.Add(new Entry(text.Length == 0 ? "Create new branch from..." : $"Create new branch \"{text}\" from...",
                string.Empty, "", false, false, GitBranchPickerChoice.CreateFrom, null));
        }

        var matches = _branches.Where(b => text.Length == 0 || b.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        AddSection(entries, "Branches", matches.Where(b => !b.IsRemote));
        AddSection(entries, "Remote branches", matches.Where(b => b.IsRemote));

        EntryList.ItemsSource = entries;
        EmptyText.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EntryList.Visibility = entries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        // Typing a name usually means "that branch", so a match goes first over "create".
        var first = entries.FirstOrDefault(e => e.Branch != null && text.Length > 0)
            ?? entries.FirstOrDefault(e => !e.IsHeader);
        EntryList.SelectedItem = first;
        if (first != null) EntryList.ScrollIntoView(first);
    }

    private static void AddSection(List<Entry> entries, string heading, IEnumerable<GitBranch> branches)
    {
        var list = branches.ToList();
        if (list.Count == 0) return;
        entries.Add(new Entry(heading, string.Empty, string.Empty, true, false, GitBranchPickerChoice.None, null));
        var now = DateTimeOffset.Now;
        foreach (var branch in list)
        {
            string age = branch.Committed == DateTimeOffset.MinValue ? string.Empty : $" • {GitStashItem.Age(branch.Committed, now)}";
            string detail = $"{branch.CommitId} {branch.Subject}{age}";
            string icon = branch.IsCurrent ? "" : branch.IsRemote ? "" : string.Empty;
            entries.Add(new Entry(branch.Name, detail, icon, false, branch.IsCurrent, GitBranchPickerChoice.Branch, branch));
        }
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e) => Rebuild();

    private void FilterBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
            case Key.Up:
            case Key.PageDown:
            case Key.PageUp:
                Move(e.Key switch { Key.Down => 1, Key.Up => -1, Key.PageDown => 10, _ => -10 });
                e.Handled = true;
                break;
            case Key.Enter:
                Accept(EntryList.SelectedItem as Entry);
                e.Handled = true;
                break;
            case Key.Escape:
                Finish(null);
                e.Handled = true;
                break;
        }
    }

    // Moves the selection, skipping headings.
    private void Move(int delta)
    {
        if (EntryList.ItemsSource is not List<Entry> entries || entries.Count == 0) return;
        int index = EntryList.SelectedIndex < 0 ? 0 : EntryList.SelectedIndex;
        int step = Math.Sign(delta);
        int target = Math.Clamp(index + delta, 0, entries.Count - 1);
        while (target >= 0 && target < entries.Count && entries[target].IsHeader) target += step;
        if (target < 0 || target >= entries.Count) return;
        EntryList.SelectedIndex = target;
        EntryList.ScrollIntoView(entries[target]);
    }

    private void EntryList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is Entry entry && !entry.IsHeader)
            Accept(entry);
    }

    private void Accept(Entry? entry)
    {
        if (entry == null || entry.IsHeader) return;
        Finish(new GitBranchPickerResult(entry.Choice, entry.Branch, FilterBox.Text.Trim()));
    }

    private void Finish(GitBranchPickerResult? result)
    {
        if (_closing) return;
        _closing = true;
        _result.TrySetResult(result ?? new GitBranchPickerResult(GitBranchPickerChoice.None, null, FilterBox.Text.Trim()));
        Close();
        Owner?.Activate();
    }

    #endregion
}
