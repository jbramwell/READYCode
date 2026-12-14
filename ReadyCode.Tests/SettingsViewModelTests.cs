// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using ReadyCode.Settings;
using ReadyCode.ViewModels;
using Xunit;

namespace ReadyCode.Tests;

public class SettingsViewModelTests
{
    [Fact]
    public void Validate_NewInstallsSettings_AreValid()
    {
        // A new install's C64 Ultimate URL is a placeholder, not a URL; it mustn't stop the
        // Settings dialog's OK button from saving.
        var vm = new SettingsViewModel(new AppSettings());

        Assert.Null(vm.Validate());
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://192.168.50.123/")]
    public void Validate_AcceptsAnEmptyOrValidC64UUrl(string url)
    {
        var vm = new SettingsViewModel(new AppSettings()) { C64UUrl = url };

        Assert.Null(vm.Validate());
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("http://{edited-placeholder}/")]
    public void Validate_RejectsAnInvalidC64UUrl(string url)
    {
        var vm = new SettingsViewModel(new AppSettings()) { C64UUrl = url };

        Assert.Contains("C64 Ultimate", vm.Validate());
    }
}
