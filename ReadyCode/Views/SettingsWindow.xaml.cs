// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using ReadyCode.Settings;
using ReadyCode.Shortcuts;
using ReadyCode.ViewModels;

namespace ReadyCode.Views;

/// <summary>
/// Preferences dialog, with a tree of setting categories on the left and the corresponding
/// editable fields on the right.
/// </summary>
public partial class SettingsWindow : Window
{
    #region Private Fields

    private readonly AppSettings _settings;

    #endregion

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsWindow"/> class.
    /// </summary>
    /// <param name="settings">The application settings to edit.</param>
    /// <param name="initialSection">
    /// The tag of the tree node to select when the dialog opens (see the <c>Tag</c> values in
    /// SettingsWindow.xaml), or null for the default "Application &gt; General" node.
    /// </param>
    /// <param name="fixedShortcuts">
    /// Keys that can't be given to a command in Keyboard Shortcuts, and what they do; null for none.
    /// </param>
    public SettingsWindow(AppSettings settings, string? initialSection = null, IReadOnlyDictionary<KeyChord, string>? fixedShortcuts = null)
    {
        _settings = settings;

        // Window is transparent (AllowsTransparency=True) so the DWM surface
        // starts at alpha=0 — no white flash from swap-chain initialization.
        // Keep it invisible until WPF's first render is complete.
        Opacity = 0;

        InitializeComponent();

        // The window can be resized, so a saved size could be larger than the screen it opens
        // on now. Keep it within the work area and no smaller than the minimum size.
        Rect workArea = SystemParameters.WorkArea;
        Width  = Math.Clamp(settings.SettingsWindowWidth,  MinWidth,  Math.Max(MinWidth,  workArea.Width));
        Height = Math.Clamp(settings.SettingsWindowHeight, MinHeight, Math.Max(MinHeight, workArea.Height));

        ViewModel = new SettingsViewModel(settings, fixedShortcuts);
        DataContext = ViewModel;

        ContentRendered += (_, _) => Opacity = 1;

        Loaded += (_, _) => SelectInitialSection(initialSection);
    }

    #endregion

    #region Public Properties

    /// <summary>
    /// Gets the view model backing this dialog's controls.
    /// </summary>
    public SettingsViewModel ViewModel { get; }

    #endregion

    #region Public Methods

    /// <summary>
    /// Persists the window size to settings when the dialog closes.
    /// </summary>
    /// <param name="e">The event data.</param>
    protected override void OnClosed(EventArgs e)
    {
        _settings.SettingsWindowWidth  = ActualWidth;
        _settings.SettingsWindowHeight = ActualHeight;
        _settings.Save();
        base.OnClosed(e);
    }

    #endregion

    #region Private Methods

    // ── Custom title bar ─────────────────────────────────────────────────────

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    // ── Resizing ─────────────────────────────────────────────────────────────

    // The smallest height the shortcut list shrinks to; below that the page scrolls instead.
    private const double MinShortcutListHeight = 160;

    private void SettingsPanelScroller_SizeChanged(object sender, SizeChangedEventArgs e) =>
        FitShortcutListToWindow();

    private void PanelKeyboardShortcuts_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (PanelKeyboardShortcuts.IsVisible)
            Dispatcher.BeginInvoke(FitShortcutListToWindow, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // The page's height also changes on its own: when the list's new height hides or shows the
    // page's scroll bar, the descriptions wrap differently. Fit again once that layout is done.
    private void PanelKeyboardShortcuts_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged)
            Dispatcher.BeginInvoke(FitShortcutListToWindow, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // Grows or shrinks the shortcut list so the Keyboard Shortcuts page fills the height of the
    // window, giving the list the room a resize adds.
    private void FitShortcutListToWindow()
    {
        if (!PanelKeyboardShortcuts.IsVisible)
            return;

        // The page is stretched to fill the window when it's shorter, so use the height it asks
        // for (which includes its margin) rather than the height it's given.
        PanelKeyboardShortcuts.UpdateLayout();
        double pageHeight = PanelKeyboardShortcuts.DesiredSize.Height;
        double spare = SettingsPanelScroller.ViewportHeight - pageHeight;
        double height = Math.Max(MinShortcutListHeight, Math.Floor(ShortcutList.ActualHeight + spare));
        if (Math.Abs(height - ShortcutList.Height) >= 1)
            ShortcutList.Height = height;
    }

    // ── Tree navigation ──────────────────────────────────────────────────────

    // Selects the tree node matching the given tag (see the Tag values in SettingsWindow.xaml),
    // or "Application > General" if the tag is null or unrecognized.
    private void SelectInitialSection(string? tag)
    {
        TreeViewItem item = tag switch
        {
            "general"            => TreeGeneral,
            "basic-formatting"   => TreeBasicFormatting,
            "basic-code-analysis" => TreeBasicCodeAnalysis,
            "basic-minify"       => TreeBasicMinify,
            "asm-formatting"     => TreeAsmFormatting,
            "asm-code-analysis"  => TreeAsmCodeAnalysis,
            "asm-assembler"      => TreeAsmAssembler,
            "c64u"               => TreeC64U,
            "vice"               => TreeVice,
            "git"                => TreeGit,
            "keyboard-shortcuts" => TreeKeyboardShortcuts,
            _                    => TreeAppGeneral,
        };
        item.IsSelected = true;
    }

    private void SettingsTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not TreeViewItem item) return;

        string tag = item.Tag?.ToString() ?? "";
        PanelAppGeneral.Visibility        = tag == "app-general"        ? Visibility.Visible : Visibility.Collapsed;
        PanelGeneral.Visibility           = tag == "general"            ? Visibility.Visible : Visibility.Collapsed;
        PanelBasicFormatting.Visibility   = tag == "basic-formatting"   ? Visibility.Visible : Visibility.Collapsed;
        PanelBasicCodeAnalysis.Visibility = tag == "basic-code-analysis" ? Visibility.Visible : Visibility.Collapsed;
        PanelBasicMinify.Visibility       = tag == "basic-minify"       ? Visibility.Visible : Visibility.Collapsed;
        PanelAsmFormatting.Visibility     = tag == "asm-formatting"     ? Visibility.Visible : Visibility.Collapsed;
        PanelAsmCodeAnalysis.Visibility   = tag == "asm-code-analysis"  ? Visibility.Visible : Visibility.Collapsed;
        PanelAsmAssembler.Visibility      = tag == "asm-assembler"      ? Visibility.Visible : Visibility.Collapsed;
        PanelC64U.Visibility              = tag == "c64u"               ? Visibility.Visible : Visibility.Collapsed;
        PanelVice.Visibility              = tag == "vice"               ? Visibility.Visible : Visibility.Collapsed;
        PanelGit.Visibility               = tag == "git"                ? Visibility.Visible : Visibility.Collapsed;
        PanelKeyboardShortcuts.Visibility = tag == "keyboard-shortcuts" ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── Source Control ───────────────────────────────────────────────────────

    private void GitBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "git.exe|git.exe|Executable Files (*.exe)|*.exe",
            Title = "Select git.exe"
        };
        if (dialog.ShowDialog() == true)
            ViewModel.GitExecutablePath = dialog.FileName;
    }

    // ── VICE Emulator ────────────────────────────────────────────────────────

    private void ViceBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Executable Files (*.exe)|*.exe|All Files (*.*)|*.*",
            Title = "Select VICE Emulator Executable"
        };
        if (dialog.ShowDialog() == true)
            ViewModel.ViceEmulatorPath = dialog.FileName;
    }

    // ── Keyboard Shortcuts ───────────────────────────────────────────────────

    // Records the keys pressed in the capture box. Tab and Esc on their own still move focus
    // and close the dialog, since they can't be shortcuts anyway.
    private void ShortcutCapture_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Tab or Key.Escape && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0)
            return;
        e.Handled = true;
        ViewModel.KeyboardShortcuts.CaptureKey(new KeyChord(key, Keyboard.Modifiers), DateTime.Now);
    }

    private void AssignShortcut_Click(object sender, RoutedEventArgs e)
    {
        var shortcuts = ViewModel.KeyboardShortcuts;
        if (shortcuts.CheckCaptured() is not { } check || shortcuts.SelectedRow is not { } row) return;

        if (check.Error == null && check.Clashes.Count > 0)
        {
            string others = string.Join(", ", check.Clashes.Select(KeyboardShortcutsViewModel.Describe));
            var answer = MessageBox.Show(this,
                $"{shortcuts.CapturedText} is already the shortcut for {others}.\n\nUse it for {row.Category} › {row.Name} instead? {others} will lose it.",
                "Keyboard Shortcuts", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
        }

        // An error is shown by AssignCaptured itself, and needs no profile of its own.
        if (check.Error == null && !EnsureEditableShortcutProfile()) return;
        shortcuts.AssignCaptured();
    }

    private void RemoveShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.KeyboardShortcuts.SelectedRow == null || !EnsureEditableShortcutProfile()) return;
        ViewModel.KeyboardShortcuts.RemoveSelected();
    }

    private void ResetShortcut_Click(object sender, RoutedEventArgs e) => ViewModel.KeyboardShortcuts.ResetSelected();

    private void ResetAllShortcuts_Click(object sender, RoutedEventArgs e)
    {
        var shortcuts = ViewModel.KeyboardShortcuts;
        var answer = MessageBox.Show(this,
            $"Give every command in \"{shortcuts.ActiveProfileName}\" its default shortcut again?",
            "Keyboard Shortcuts", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes) shortcuts.ResetAll();
    }

    private void NewShortcutProfile_Click(object sender, RoutedEventArgs e) => PromptForNewShortcutProfile(null);

    private void RenameShortcutProfile_Click(object sender, RoutedEventArgs e)
    {
        var shortcuts = ViewModel.KeyboardShortcuts;
        var dialog = new ShortcutProfileNameDialog("Rename Shortcut Profile", shortcuts.ActiveProfileName, "Rename",
            name => shortcuts.ValidateProfileName(name, renaming: true)) { Owner = this };
        if (dialog.ShowDialog() == true) shortcuts.RenameProfile(dialog.ProfileName);
    }

    private void DeleteShortcutProfile_Click(object sender, RoutedEventArgs e)
    {
        var shortcuts = ViewModel.KeyboardShortcuts;
        var answer = MessageBox.Show(this,
            $"Delete the shortcut profile \"{shortcuts.ActiveProfileName}\"? READYCode will use the Default profile.",
            "Keyboard Shortcuts", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes) shortcuts.DeleteProfile();
    }

    // The Default profile can't be changed, so a change made while it's selected goes into a new
    // profile, named by the user. Returns whether there's a profile that can be changed now.
    private bool EnsureEditableShortcutProfile() =>
        !ViewModel.KeyboardShortcuts.IsDefaultActive
        || PromptForNewShortcutProfile("The Default profile can't be changed. Your changes will go into a new profile, starting with the Default shortcuts.");

    private bool PromptForNewShortcutProfile(string? prompt)
    {
        var shortcuts = ViewModel.KeyboardShortcuts;
        var dialog = new ShortcutProfileNameDialog("New Shortcut Profile", shortcuts.SuggestProfileName(), "Create",
            name => shortcuts.ValidateProfileName(name, renaming: false), prompt) { Owner = this };
        if (dialog.ShowDialog() != true) return false;
        shortcuts.CreateProfile(dialog.ProfileName);
        return true;
    }

    // ── Preset buttons ───────────────────────────────────────────────────────

    private void C64Preset_Click(object sender, RoutedEventArgs e)   => ViewModel.BasicColumnGuideText = "40";
    private void Vic20Preset_Click(object sender, RoutedEventArgs e) => ViewModel.BasicColumnGuideText = "22";

    // ── OK / Close ───────────────────────────────────────────────────────────

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        string? error = ViewModel.Validate();

        if (error != null)
        {
            MessageBox.Show(error, "Settings Error", MessageBoxButton.OK, MessageBoxImage.Warning);

            return;
        }

        DialogResult = true;
    }

    #endregion
}
