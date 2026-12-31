// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ReadyCode.Shortcuts;
using Xunit;

namespace ReadyCode.Tests;

public class ShortcutCatalogTests
{
    [Fact]
    public void Ids_AreUnique()
    {
        var duplicates = ShortcutCatalog.All.GroupBy(d => d.Id).Where(g => g.Count() > 1).Select(g => g.Key);

        Assert.Empty(duplicates);
    }

    [Fact]
    public void Find_ReturnsTheCommand()
    {
        var save = ShortcutCatalog.Find("File.Save");

        Assert.NotNull(save);
        Assert.Equal("File", save.Category);
        Assert.Equal("Save", save.Name);
        Assert.Equal([KeySequence.Parse("Ctrl+S")], save.Defaults);
        Assert.Null(ShortcutCatalog.Find("File.Bogus"));
    }

    [Fact]
    public void Defaults_DontClashWithEachOther()
    {
        var map = ShortcutMap.Default;
        foreach (var (definition, shortcut) in map.GetBindings())
            Assert.Empty(map.FindClashes(shortcut, definition.Id));
    }

    [Fact]
    public void CutCopyAndPaste_AreNotCustomizable()
    {
        Assert.DoesNotContain(ShortcutCatalog.All, d => d.Name is "Cut" or "Copy" or "Paste");
    }

    [Fact]
    public void ViceDebuggingShortcuts_AreTheC64UOnesWithAlt()
    {
        foreach (var vice in ShortcutCatalog.All.Where(d => d.Category == "VICE" && d.Defaults.Count > 0))
        {
            var c64u = ShortcutCatalog.Find(vice.Id.Replace("VICE.", "C64U."))!;
            var expected = c64u.Defaults.Single().First;

            Assert.Equal(new KeyChord(expected.Key, expected.Modifiers | System.Windows.Input.ModifierKeys.Alt), vice.Defaults.Single().First);
        }
    }

    [Fact]
    public void BreakpointNavigation_UsesCtrlF8()
    {
        Assert.Equal("Ctrl+F8", ShortcutMap.Default.GetDisplayText("Edit.GoToNextBreakpoint"));
        Assert.Equal("Ctrl+Shift+F8", ShortcutMap.Default.GetDisplayText("Edit.GoToPreviousBreakpoint"));
    }

    [Fact]
    public void EveryMainMenuCommand_IsInTheCatalog()
    {
        string xaml = ReadMainWindowXaml();
        int menuStart = xaml.IndexOf("<Menu ", StringComparison.Ordinal);
        int menuEnd = xaml.IndexOf("</Menu>", menuStart, StringComparison.Ordinal);
        string menu = xaml[menuStart..menuEnd];

        var missing = new List<string>();
        foreach (Match item in Regex.Matches(menu, @"<MenuItem(?=[\s>/])[^>]*?/?>", RegexOptions.Singleline))
        {
            string tag = item.Value;
            bool runsSomething = tag.Contains("Command=") || tag.Contains("Click=") || tag.Contains("IsCheckable=\"True\"");
            bool isCutCopyPaste = Regex.IsMatch(tag, @"Edit(Cut|Copy|Paste)Command");
            if (runsSomething && !isCutCopyPaste && !tag.Contains("{sc:Shortcut "))
                missing.Add(Regex.Match(tag, "Header=\"([^\"]*)\"").Groups[1].Value);
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void EveryShortcutInXaml_NamesACatalogCommand_AndEveryCatalogCommandIsShown()
    {
        string xaml = ReadMainWindowXaml();
        var used = Regex.Matches(xaml, @"\{sc:Shortcut ([\w.]+)").Select(m => m.Groups[1].Value).ToHashSet();

        Assert.DoesNotContain(used, id => ShortcutCatalog.Find(id) == null);

        // Find Next and Find Previous have no menu item; everything else is shown somewhere.
        var notShown = ShortcutCatalog.All.Select(d => d.Id)
            .Where(id => !used.Contains(id) && id is not ("Edit.FindNext" or "Edit.FindPrevious"));
        Assert.Empty(notShown);
    }

    // The test file's own path leads to the repository, wherever the build output is.
    private static string ReadMainWindowXaml([CallerFilePath] string testFile = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(testFile)!, "..", "ReadyCode", "Views", "MainWindow.xaml"));
}
