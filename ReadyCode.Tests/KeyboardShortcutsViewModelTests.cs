// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows.Input;
using ReadyCode.Settings;
using ReadyCode.Shortcuts;
using ReadyCode.ViewModels;
using Xunit;

namespace ReadyCode.Tests;

public class KeyboardShortcutsViewModelTests
{
    private static readonly DateTime _t0 = new(2026, 1, 1, 12, 0, 0);

    [Fact]
    public void CaptureKey_SecondPressSoonAfter_MakesATwoStepShortcut()
    {
        var vm = ViewModel();

        vm.CaptureKey(Chord(Key.K, ModifierKeys.Control), _t0);
        vm.CaptureKey(Chord(Key.O, ModifierKeys.Control), _t0.AddSeconds(1));

        Assert.Equal("Ctrl+K Ctrl+O", vm.CapturedText);
    }

    [Fact]
    public void CaptureKey_AfterAPause_StartsOver()
    {
        var vm = ViewModel();

        vm.CaptureKey(Chord(Key.K, ModifierKeys.Control), _t0);
        vm.CaptureKey(Chord(Key.O, ModifierKeys.Control), _t0.AddSeconds(3));

        Assert.Equal("Ctrl+O", vm.CapturedText);
    }

    [Fact]
    public void CaptureKey_ThirdPress_StartsOver()
    {
        var vm = ViewModel();

        vm.CaptureKey(Chord(Key.K, ModifierKeys.Control), _t0);
        vm.CaptureKey(Chord(Key.O, ModifierKeys.Control), _t0.AddSeconds(1));
        vm.CaptureKey(Chord(Key.P, ModifierKeys.Control), _t0.AddSeconds(1.5));

        Assert.Equal("Ctrl+P", vm.CapturedText);
    }

    [Fact]
    public void CaptureKey_IgnoresModifiersOnTheirOwn()
    {
        var vm = ViewModel();

        vm.CaptureKey(Chord(Key.LeftCtrl, ModifierKeys.Control), _t0);

        Assert.False(vm.HasCapturedShortcut);
    }

    [Fact]
    public void CaptureBox_ShowsSelectedCommandsCurrentShortcut_UntilKeysArePressed()
    {
        var vm = ViewModel();
        vm.SelectedRow = vm.Rows.Single(r => r.Id == "File.NewProgram");

        Assert.Equal("Ctrl+N", vm.CaptureBoxText);
        Assert.True(vm.IsShowingCurrentShortcut);
        Assert.False(vm.HasCapturedShortcut);

        vm.CaptureKey(Chord(Key.J, ModifierKeys.Control | ModifierKeys.Alt), _t0);

        Assert.Equal("Ctrl+Alt+J", vm.CaptureBoxText);
        Assert.False(vm.IsShowingCurrentShortcut);
    }

    [Fact]
    public void CaptureBox_IsEmpty_ForACommandWithNoShortcut()
    {
        var vm = ViewModel();
        vm.SelectedRow = vm.Rows.Single(r => r.Id == "Git.Fetch");

        Assert.Equal("", vm.CaptureBoxText);
        Assert.False(vm.IsShowingCurrentShortcut);
    }

    [Fact]
    public void CaptureBox_ShowsTheNewShortcut_AfterAssigning()
    {
        var vm = ViewModel();
        vm.CreateProfile("Mine");
        vm.SelectedRow = vm.Rows.Single(r => r.Id == "File.NewProgram");
        vm.CaptureKey(Chord(Key.J, ModifierKeys.Control | ModifierKeys.Alt), _t0);

        vm.AssignCaptured();

        Assert.Equal("Ctrl+Alt+J", vm.CaptureBoxText);
        Assert.True(vm.IsShowingCurrentShortcut);

        vm.RemoveSelected();

        Assert.Equal("", vm.CaptureBoxText);
    }

    [Fact]
    public void AssignCaptured_ChangesTheRow_AndApplyToSavesTheProfile()
    {
        var settings = new AppSettings();
        var vm = new KeyboardShortcutsViewModel(settings, new Dictionary<KeyChord, string>());
        vm.CreateProfile("Mine");
        vm.SelectedRow = vm.Rows.Single(r => r.Id == "Git.Fetch");
        vm.CaptureKey(Chord(Key.F12, ModifierKeys.Control | ModifierKeys.Shift), _t0);

        vm.AssignCaptured();

        Assert.Equal("Ctrl+Shift+F12", vm.SelectedRow.ShortcutText);
        Assert.True(vm.SelectedRow.IsChanged);
        Assert.Empty(settings.ShortcutProfiles); // nothing saved until OK

        vm.ApplyTo(settings);

        Assert.Equal("Mine", settings.ActiveShortcutProfile);
        Assert.Equal(["Ctrl+Shift+F12"], settings.GetActiveShortcutProfile()!.Overrides["Git.Fetch"]);
    }

    [Fact]
    public void AssignCaptured_WithAnError_ShowsItAndChangesNothing()
    {
        var vm = ViewModel();
        vm.CreateProfile("Mine");
        vm.SelectedRow = vm.Rows.Single(r => r.Id == "Git.Fetch");
        vm.CaptureKey(Chord(Key.A, ModifierKeys.None), _t0);

        vm.AssignCaptured();

        Assert.True(vm.IsMessageError);
        Assert.Contains("typing", vm.Message);
        Assert.Equal("", vm.SelectedRow.ShortcutText);
    }

    [Fact]
    public void RemoveSelected_ShowsNoneSoTheChangeIsVisible()
    {
        var vm = ViewModel();
        vm.CreateProfile("Mine");
        vm.SelectedRow = vm.Rows.Single(r => r.Id == "File.Save");

        vm.RemoveSelected();

        Assert.Equal("", vm.SelectedRow.ShortcutText);
        Assert.Equal("None", vm.SelectedRow.DisplayText);
        Assert.Equal("", vm.Rows.Single(r => r.Id == "Git.Fetch").DisplayText); // never had one
    }

    [Fact]
    public void ProfileOptions_DefaultFirst_CheckingOneSelectsIt()
    {
        var settings = new AppSettings { ShortcutProfiles = [new ShortcutProfile { Name = "Mine", Overrides = { ["File.Save"] = ["Ctrl+Alt+S"] } }] };
        var vm = new KeyboardShortcutsViewModel(settings, new Dictionary<KeyChord, string>());

        Assert.Equal(["Default", "Mine"], vm.ProfileOptions.Select(o => o.Name));
        Assert.True(vm.ProfileOptions[0].IsActive);

        vm.ProfileOptions[1].IsActive = true;

        Assert.Equal("Mine", vm.ActiveProfileName);
        Assert.Equal("Ctrl+Alt+S", vm.Rows.Single(r => r.Id == "File.Save").ShortcutText);
    }

    [Fact]
    public void SearchText_FiltersByCommandOrShortcut()
    {
        var vm = ViewModel();

        vm.SearchText = "ctrl+shift+g";
        Assert.Equal(["Git.CommitOrStash"], vm.RowsView.Cast<ShortcutRow>().Select(r => r.Id));

        vm.SearchText = "breakpoint";
        Assert.All(vm.RowsView.Cast<ShortcutRow>(), r => Assert.Contains("Breakpoint", r.Name));
    }

    private static KeyboardShortcutsViewModel ViewModel() => new(new AppSettings(), new Dictionary<KeyChord, string>());

    private static KeyChord Chord(Key key, ModifierKeys modifiers) => new(key, modifiers);
}
