// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO;
using System.Text.Json;
using System.Windows.Automation;
using Xunit;

namespace ReadyCode.UITests;

/// <summary>
/// Smoke tests for customizable keyboard shortcuts. They check that:
/// <list type="bullet">
///   <item>a profile's shortcut runs its command, and the default it replaced no longer does</item>
///   <item>the menus show the profile's shortcuts</item>
///   <item>two-step shortcuts work, both default and custom</item>
///   <item>F3 and Shift+F3 step through Find matches</item>
///   <item>Settings › Keyboard Shortcuts records a shortcut, creates a profile and applies it</item>
///   <item>Settings asks before taking a shortcut from another command</item>
/// </list>
/// The tests use File › New › Program File (Ctrl+N by default), since a new tab is easy to see.
/// </summary>
public class KeyboardShortcutsTests
{
    #region Private Fields

    private const string NewProgramId = "File.NewProgram";
    private const string NewProgramName = "New › Program File (.prg)";
    private const string NewBasicName = "New › BASIC File (.bas)";

    // Long enough for a key the app ignores to have shown its effect, if it had one.
    private static readonly TimeSpan NoEffectDelay = TimeSpan.FromSeconds(1);

    #endregion

    #region Public Methods

    [UIFact]
    public void CustomShortcut_RunsCommand_AndReplacedDefaultDoesNothing()
    {
        using var app = LaunchWithProfile(NewProgramId, "Ctrl+Alt+J");

        app.SendKeys("^n");
        Thread.Sleep(NoEffectDelay);
        Assert.Equal(0, TabCount(app));

        app.SendKeys("^%j");
        WaitForTabCount(app, 1);
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void Menu_ShowsProfileShortcut()
    {
        using var app = LaunchWithProfile(NewProgramId, "Ctrl+Alt+J");

        var file = Expand(FindByName(app.Window, ControlType.MenuItem, "File"));
        var newMenu = Expand(FindByName(file, ControlType.MenuItem, "New"));
        var program = FindByName(newMenu, ControlType.MenuItem, "Program File (.prg)");

        Assert.Equal("Ctrl+Alt+J", program.Current.AcceleratorKey);
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void DefaultTwoStepShortcut_CtrlKW_ClosesAllEditors()
    {
        using var app = AppSession.Launch();
        app.SendKeys("^n");
        app.SendKeys("^n");
        WaitForTabCount(app, 2);

        app.SendKeys("^k");
        app.SendKeys("w");

        WaitForTabCount(app, 0);
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void CustomTwoStepShortcut_RunsCommand()
    {
        using var app = LaunchWithProfile(NewProgramId, "Ctrl+K Ctrl+J");

        app.SendKeys("^k");
        app.SendKeys("^j");

        WaitForTabCount(app, 1);
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void F3AndShiftF3_StepThroughFindMatches()
    {
        using var app = AppSession.Launch();
        app.NewTabWithText("AB AB AB");
        app.SendKeys("^f");
        app.SetText("SearchBox", "AB");
        int start = CurrentMatch(app.WaitForText("MatchCountText", t => t.EndsWith(" of 3"), "the Find bar to count three matches"));
        int next = start % 3 + 1;

        app.SendKeys("{F3}");
        app.WaitForText("MatchCountText", t => t == $"{next} of 3", "F3 to go to the next match");

        app.SendKeys("+{F3}");
        app.WaitForText("MatchCountText", t => t == $"{start} of 3", "Shift+F3 to go back to the previous match");
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void SettingsPage_AssignShortcut_CreatesProfileAndAppliesIt()
    {
        using var app = AppSession.Launch();
        var settings = OpenKeyboardShortcutsPage(app);
        SelectCommand(settings, NewProgramName);

        CaptureKeys(app, settings, "^%j", "Ctrl+Alt+J");
        AppSession.Invoke(FindById(settings, "AssignShortcutButton"));

        // Default can't be changed, so assigning asks for a new profile's name first.
        var nameDialog = WaitForDialogOf(settings, "New Shortcut Profile");
        AppSession.Invoke(FindById(nameDialog, "OkButton"));
        AppSession.WaitUntil(() => FindDialogOf(settings, "New Shortcut Profile") == null,
            TimeSpan.FromSeconds(5), "the profile name dialog to close");
        app.AnswerDialog(settings, "OK");

        app.SendKeys("^%j");
        WaitForTabCount(app, 1);
        AppSession.WaitUntil(() => SavedShortcuts(app, "My Shortcuts", NewProgramId) == "Ctrl+Alt+J",
            TimeSpan.FromSeconds(5), "the new profile to be saved");
        Assert.Null(app.ErrorLogText);
    }

    [UIFact]
    public void SettingsPage_ShortcutInUse_AnsweredNo_ChangesNothing()
    {
        using var app = AppSession.Launch();
        var settings = OpenKeyboardShortcutsPage(app);
        SelectCommand(settings, NewBasicName);

        CaptureKeys(app, settings, "^n", "Ctrl+N");
        AppSession.Invoke(FindById(settings, "AssignShortcutButton"));
        AnswerDialogOf(settings, "Keyboard Shortcuts", "No");
        Assert.Null(FindDialogOf(settings, "New Shortcut Profile"));
        app.AnswerDialog(settings, "Cancel");

        // Ctrl+N still belongs to New › Program File.
        app.SendKeys("^n");
        WaitForTabCount(app, 1);
        Assert.Null(app.ErrorLogText);
    }

    #endregion

    #region Private Methods

    // Launches the app with one custom profile, active, that gives a single command new keys.
    private static AppSession LaunchWithProfile(string id, string keys) => AppSession.Launch(new Dictionary<string, object?>
    {
        ["ActiveShortcutProfile"] = "UI Test",
        ["ShortcutProfiles"] = new[]
        {
            new { Name = "UI Test", Overrides = new Dictionary<string, string[]> { [id] = [keys] } },
        },
    });

    // Opens Settings with Ctrl+, and goes to Application › Keyboard Shortcuts.
    private static AutomationElement OpenKeyboardShortcutsPage(AppSession app)
    {
        app.SendKeys("^,");
        var settings = app.WaitForDialog("Settings");
        var node = WaitForId(settings, "TreeKeyboardShortcuts");
        ((SelectionItemPattern)node.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        WaitForId(settings, "ShortcutSearchBox");
        return settings;
    }

    // Narrows the list to one command and selects it.
    private static void SelectCommand(AutomationElement settings, string name)
    {
        var search = FindById(settings, "ShortcutSearchBox");
        ((ValuePattern)search.GetCurrentPattern(ValuePattern.Pattern)).SetValue(name);
        AutomationElement? row = null;
        AppSession.WaitUntil(() => (row = FindByName(settings, ControlType.ListItem, name, required: false)) != null,
            TimeSpan.FromSeconds(5), $"\"{name}\" to appear in the command list");
        ((SelectionItemPattern)row!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        AppSession.WaitUntil(() => FindById(settings, "ShortcutCaptureBox").Current.IsEnabled,
            TimeSpan.FromSeconds(5), "the shortcut box to be enabled");
    }

    // Presses keys in the shortcut box and waits for it to show them.
    private static void CaptureKeys(AppSession app, AutomationElement settings, string keys, string expected)
    {
        FindById(settings, "ShortcutCaptureBox").SetFocus();
        app.SendKeys(keys);
        AppSession.WaitUntil(() => GetCaptureText(settings) == expected, TimeSpan.FromSeconds(5),
            $"the shortcut box to show {expected} (it shows \"{GetCaptureText(settings)}\")");
    }

    private static string GetCaptureText(AutomationElement settings) =>
        ((ValuePattern)FindById(settings, "ShortcutCaptureBox").GetCurrentPattern(ValuePattern.Pattern)).Current.Value;

    // A command's shortcuts in a profile saved in settings.json, joined with ", ", or null if
    // the profile or command isn't there (yet). Parsed rather than searched as text, since the
    // file escapes "+" as +.
    private static string? SavedShortcuts(AppSession app, string profileName, string id)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(app.DataDirectory, "settings.json")));
            if (!json.RootElement.TryGetProperty("ShortcutProfiles", out var profiles) || profiles.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var profile in profiles.EnumerateArray())
            {
                if (profile.GetProperty("Name").GetString() == profileName
                    && profile.GetProperty("Overrides").TryGetProperty(id, out var keys))
                    return string.Join(", ", keys.EnumerateArray().Select(k => k.GetString()));
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;   // Not written yet, or caught mid-save.
        }
    }

    // The editor tabs are the items of the TabBar list.
    private static int TabCount(AppSession app) =>
        app.Find("TabBar")?.FindAll(TreeScope.Children,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Count ?? 0;

    private static void WaitForTabCount(AppSession app, int count) =>
        AppSession.WaitUntil(() => TabCount(app) == count, TimeSpan.FromSeconds(10),
            $"{count} editor tab(s) to be open (there are {TabCount(app)})");

    // The "2" in "2 of 3".
    private static int CurrentMatch(string matchCount) => int.Parse(matchCount.Split(' ')[0]);

    private static AutomationElement Expand(AutomationElement menuItem)
    {
        ((ExpandCollapsePattern)menuItem.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        return menuItem;
    }

    private static AutomationElement FindById(AutomationElement parent, string automationId) =>
        parent.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId))
            ?? throw new InvalidOperationException($"Control '{automationId}' wasn't found.");

    private static AutomationElement WaitForId(AutomationElement parent, string automationId)
    {
        AutomationElement? element = null;
        AppSession.WaitUntil(() => (element = parent.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, automationId))) != null,
            TimeSpan.FromSeconds(10), $"control '{automationId}' to appear");
        return element!;
    }

    private static AutomationElement FindByName(AutomationElement parent, ControlType type, string name) =>
        FindByName(parent, type, name, required: true)!;

    private static AutomationElement? FindByName(AutomationElement parent, ControlType type, string name, bool required)
    {
        AutomationElement? element = null;
        var condition = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, type),
            new PropertyCondition(AutomationElement.NameProperty, name));
        if (!required)
            return parent.FindFirst(TreeScope.Descendants, condition);
        AppSession.WaitUntil(() => (element = parent.FindFirst(TreeScope.Descendants, condition)) != null,
            TimeSpan.FromSeconds(5), $"{type.ProgrammaticName} \"{name}\" to appear");
        return element;
    }

    // A dialog opened by the Settings window. UI Automation lists it under its owner, the
    // Settings window, or at the top level - not under the main window, where
    // AppSession.WaitForDialog looks.
    private static AutomationElement? FindDialogOf(AutomationElement owner, string title)
    {
        var condition = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window),
            new PropertyCondition(AutomationElement.NameProperty, title));
        return owner.FindFirst(TreeScope.Children, condition)
            ?? AutomationElement.RootElement.FindFirst(TreeScope.Children, condition);
    }

    private static AutomationElement WaitForDialogOf(AutomationElement owner, string title)
    {
        AutomationElement? dialog = null;
        AppSession.WaitUntil(() => (dialog = FindDialogOf(owner, title)) != null, TimeSpan.FromSeconds(15),
            $"the \"{title}\" dialog to open");
        return dialog!;
    }

    // Clicks a button in a dialog opened by the Settings window, then waits for it to close.
    private static void AnswerDialogOf(AutomationElement owner, string title, string buttonName)
    {
        var dialog = WaitForDialogOf(owner, title);
        AppSession.Invoke(FindByName(dialog, ControlType.Button, buttonName));
        AppSession.WaitUntil(() => FindDialogOf(owner, title) == null, TimeSpan.FromSeconds(15),
            $"the \"{title}\" dialog to close");
    }

    #endregion
}
