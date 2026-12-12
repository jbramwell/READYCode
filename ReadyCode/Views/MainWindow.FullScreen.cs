// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Windows;
using System.Windows.Controls.Primitives;

namespace ReadyCode.Views;

// View > Full Screen (Shift+Alt+Enter): maximizes the window over the taskbar with no title bar
// and hides the side bars and bottom panel; toggling again puts everything back the way it was.
public partial class MainWindow
{
    #region Fields

    private WindowState _preFullScreenWindowState;
    private WindowStyle _preFullScreenWindowStyle;
    private ResizeMode _preFullScreenResizeMode;
    private ToggleButton? _preFullScreenLeftToggle;
    private ToggleButton? _preFullScreenRightToggle;
    private string? _preFullScreenBottomTab;

    #endregion

    #region Full Screen

    private void ToggleFullScreen()
    {
        if (ViewModel.IsFullScreen)
            ExitFullScreen();
        else
            EnterFullScreen();
    }

    private void EnterFullScreen()
    {
        if (ViewModel.IsFullScreen) return;

        _preFullScreenWindowState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
        _preFullScreenWindowStyle = WindowStyle;
        _preFullScreenResizeMode  = ResizeMode;

        // Remember which panels were open, then hide them through the same paths the user's own
        // toggles use, so widths are saved and menu check states stay in sync.
        var left = LeftPanelToggles.FirstOrDefault(t => t.Toggle.IsChecked == true);
        _preFullScreenLeftToggle = left.Toggle;
        if (left.Toggle != null)
        {
            left.Toggle.IsChecked = false;
            ActivateLeftPanel(left.Toggle, left.Panel, left.SettingsKey);
        }

        var right = RightPanelToggles.FirstOrDefault(t => t.Toggle.IsChecked == true);
        _preFullScreenRightToggle = right.Toggle;
        if (right.Toggle != null)
        {
            right.Toggle.IsChecked = false;
            ActivateRightPanel(right.Toggle, right.Panel);
        }

        _preFullScreenBottomTab = null;
        if (ViewModel.IsDebugPanelActive)
        {
            _preFullScreenBottomTab = "Debug";
            ViewModel.IsDebugPanelActive = false;
        }
        else if (ViewModel.IsErrorsPanelActive)
        {
            _preFullScreenBottomTab = "Errors";
            ViewModel.IsErrorsPanelActive = false;
        }

        // A window that's already maximized must be restored first - changing WindowStyle alone
        // while maximized leaves it sized to the work area rather than covering the taskbar.
        if (WindowState != WindowState.Normal)
            WindowState = WindowState.Normal;
        WindowStyle = WindowStyle.None;
        ResizeMode  = ResizeMode.NoResize;
        WindowState = WindowState.Maximized;

        ViewModel.IsFullScreen = true;
    }

    private void ExitFullScreen()
    {
        if (!ViewModel.IsFullScreen) return;

        // Back to Normal first so the window returns to its pre-full-screen bounds (or, if it
        // was maximized before, re-maximizes to the work area now that the title bar is back).
        WindowState = WindowState.Normal;
        WindowStyle = _preFullScreenWindowStyle;
        ResizeMode  = _preFullScreenResizeMode;
        WindowState = _preFullScreenWindowState;

        ViewModel.IsFullScreen = false;

        var left = LeftPanelToggles.FirstOrDefault(t => ReferenceEquals(t.Toggle, _preFullScreenLeftToggle));
        if (left.Toggle != null && left.Toggle.IsChecked != true)
        {
            left.Toggle.IsChecked = true;
            ActivateLeftPanel(left.Toggle, left.Panel, left.SettingsKey);
        }

        // Skip a language-specific panel (BASIC Keywords / ASM Mnemonics) whose toggle was hidden
        // because the active tab changed language while in full screen.
        var right = RightPanelToggles.FirstOrDefault(t => ReferenceEquals(t.Toggle, _preFullScreenRightToggle));
        if (right.Toggle != null && right.Toggle.IsChecked != true && right.Toggle.Visibility == Visibility.Visible)
        {
            right.Toggle.IsChecked = true;
            ActivateRightPanel(right.Toggle, right.Panel);
        }

        if (_preFullScreenBottomTab == "Debug")
            ViewModel.IsDebugPanelActive = true;
        else if (_preFullScreenBottomTab == "Errors")
            ViewModel.IsErrorsPanelActive = true;
        if (_preFullScreenBottomTab != null)
            ActivateBottomPanelTab(_preFullScreenBottomTab);

        _preFullScreenLeftToggle  = null;
        _preFullScreenRightToggle = null;
        _preFullScreenBottomTab   = null;
    }

    #endregion
}
