// Copyright (c) 2026 Moonspace Labs, LLC
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Automation;

namespace ReadyCode.UITests;

/// <summary>
/// One running instance of the app under test, driven through UI Automation. Each session gets
/// its own throwaway data folder (via the app's READYCODE_DATA_DIR override), so tests never read
/// or change the developer's real settings, and anything the app writes to error.log is visible
/// to the test through <see cref="ErrorLogText"/>. Disposing closes the app and deletes the folder.
/// </summary>
public sealed class AppSession : IDisposable
{
    #region Private Fields

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private readonly Process _process;
    private readonly string _dataDirectory;

    #endregion

    #region Constructors

    private AppSession(Process process, string dataDirectory, AutomationElement window)
    {
        _process = process;
        _dataDirectory = dataDirectory;
        Window = window;
    }

    #endregion

    #region Public Properties

    /// <summary>Gets the app's main window.</summary>
    public AutomationElement Window { get; }

    /// <summary>Gets the session's throwaway data folder (the app's settings / error log folder).</summary>
    public string DataDirectory => _dataDirectory;

    /// <summary>Gets the contents of the session's error.log, or null if nothing was logged.</summary>
    public string? ErrorLogText
    {
        get
        {
            string path = Path.Combine(_dataDirectory, "error.log");
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
    }

    #endregion

    #region Public Methods

    /// <summary>
    /// Launches the app with a fresh data folder, optionally pre-seeded with settings.
    /// </summary>
    /// <param name="settings">
    /// Settings to write to settings.json before launch (property name to value, as in
    /// AppSettings) - e.g. LastFolderPath to open a project folder. Anything not given keeps
    /// its default.
    /// </param>
    /// <param name="dataFiles">
    /// Other files to put in the data folder before launch (file name to content) - e.g. a
    /// pre-existing error.log.
    /// </param>
    public static AppSession Launch(IReadOnlyDictionary<string, object?>? settings = null, IReadOnlyDictionary<string, string>? dataFiles = null)
    {
        string dataDirectory = Path.Combine(Path.GetTempPath(), "ReadyCodeUITests_" + Guid.NewGuid());
        Directory.CreateDirectory(dataDirectory);
        if (settings != null)
            File.WriteAllText(Path.Combine(dataDirectory, "settings.json"), JsonSerializer.Serialize(settings));
        foreach (var (name, content) in dataFiles ?? new Dictionary<string, string>())
            File.WriteAllText(Path.Combine(dataDirectory, name), content);

        var startInfo = new ProcessStartInfo(FindAppExecutable()) { UseShellExecute = false };
        startInfo.Environment["READYCODE_DATA_DIR"] = dataDirectory;
        var process = Process.Start(startInfo) ?? throw new InvalidOperationException("The app failed to start.");

        try
        {
            WaitUntil(() => { process.Refresh(); return process.HasExited || process.MainWindowHandle != IntPtr.Zero; },
                TimeSpan.FromSeconds(30), "the app's main window to appear");
            if (process.HasExited)
                throw new InvalidOperationException($"The app exited during startup (exit code {process.ExitCode}).");
            process.WaitForInputIdle(10_000);
            return new AppSession(process, dataDirectory, AutomationElement.FromHandle(process.MainWindowHandle));
        }
        catch
        {
            if (!process.HasExited) process.Kill();
            TryDeleteDirectory(dataDirectory);
            throw;
        }
    }

    /// <summary>Finds a control by its x:Name (automation id), or null if it isn't present.</summary>
    public AutomationElement? Find(string automationId) =>
        Window.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));

    /// <summary>Finds a control by its x:Name, waiting for it to appear.</summary>
    public AutomationElement Get(string automationId)
    {
        AutomationElement? element = null;
        WaitUntil(() => (element = Find(automationId)) != null, DefaultTimeout, $"control '{automationId}' to appear");
        return element!;
    }

    /// <summary>Gets a text-displaying control's current text (e.g. a TextBlock).</summary>
    public string GetText(string automationId) => Get(automationId).Current.Name;

    /// <summary>Gets a value-bearing control's value (e.g. a text box's or the editor's text).</summary>
    public string GetValue(string automationId) =>
        ((ValuePattern)Get(automationId).GetCurrentPattern(ValuePattern.Pattern)).Current.Value;

    /// <summary>Gets a control's tooltip text.</summary>
    public string GetToolTip(string automationId) => Get(automationId).Current.HelpText;

    /// <summary>Gets whether a control is enabled.</summary>
    public bool IsEnabled(string automationId) => Get(automationId).Current.IsEnabled;

    /// <summary>Replaces a text box's content.</summary>
    public void SetText(string automationId, string text) =>
        ((ValuePattern)Get(automationId).GetCurrentPattern(ValuePattern.Pattern)).SetValue(text);

    /// <summary>Sets a toggle button / check box to the given state.</summary>
    public void SetToggle(string automationId, bool on)
    {
        var toggle = (TogglePattern)Get(automationId).GetCurrentPattern(TogglePattern.Pattern);
        var target = on ? ToggleState.On : ToggleState.Off;
        for (int i = 0; i < 3 && toggle.Current.ToggleState != target; i++)
            toggle.Toggle();
    }

    /// <summary>
    /// Sends keystrokes (System.Windows.Forms.SendKeys syntax, e.g. "^n" for Ctrl+N) to the app.
    /// Throws, without sending anything, if the app can't be brought to the foreground - so a
    /// stolen focus never sends keystrokes into some other window.
    /// </summary>
    public void SendKeys(string keys)
    {
        EnsureForeground();
        System.Windows.Forms.SendKeys.SendWait(keys);
    }

    /// <summary>
    /// Opens a new editor tab (Ctrl+N) and types <paramref name="text"/> into it, waiting until
    /// it appears. Compared case-insensitively: the case typed letters come out in depends on
    /// the editor's C64 case mode and Caps Lock, neither of which a test should rely on.
    /// </summary>
    public void NewTabWithText(string text)
    {
        SendKeys("^n");
        Get("Editor");
        SendKeys(text);
        WaitUntil(() => GetValue("Editor").Contains(text, StringComparison.OrdinalIgnoreCase),
            TimeSpan.FromSeconds(5), $"\"{text}\" to appear in the editor");
    }

    /// <summary>
    /// Clicks a button (or other invokable control) through UI Automation. WPF runs the click
    /// asynchronously, so this returns even if the click opens a modal dialog.
    /// </summary>
    public static void Invoke(AutomationElement element) =>
        ((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    /// <summary>
    /// Waits for one of the app's dialogs (a message box, for one) titled <paramref name="title"/>
    /// to open, and returns it.
    /// </summary>
    public AutomationElement WaitForDialog(string title)
    {
        AutomationElement? dialog = null;
        WaitUntil(() => (dialog = FindDialog(title)) != null, DefaultTimeout, $"the \"{title}\" dialog to open");
        return dialog!;
    }

    /// <summary>Clicks the button named <paramref name="buttonName"/> (e.g. "Yes") in a dialog, then waits for it to close.</summary>
    public void AnswerDialog(AutomationElement dialog, string buttonName)
    {
        string title = dialog.Current.Name;
        var button = dialog.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.NameProperty, buttonName)))
            ?? throw new InvalidOperationException($"The \"{title}\" dialog has no \"{buttonName}\" button.");
        Invoke(button);
        WaitUntil(() => FindDialog(title) == null, DefaultTimeout, $"the \"{title}\" dialog to close");
    }

    /// <summary>Focuses a control and presses Enter in it.</summary>
    public void PressEnterIn(string automationId)
    {
        Get(automationId).SetFocus();
        SendKeys("{ENTER}");
    }

    /// <summary>Gets the clipboard's text (empty if it holds no text).</summary>
    public static string GetClipboardText() =>
        RunOnStaThread(() => System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : "");

    /// <summary>Replaces the clipboard's content with <paramref name="text"/> (or clears it, if empty).</summary>
    public static void SetClipboardText(string text) => RunOnStaThread(() =>
    {
        if (text.Length == 0) System.Windows.Clipboard.Clear();
        else System.Windows.Clipboard.SetText(text);
        return true;
    });

    /// <summary>Waits until <paramref name="condition"/> holds, failing with a message if it times out.</summary>
    public static void WaitUntil(Func<bool> condition, TimeSpan timeout, string description)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.Elapsed > timeout)
                throw new TimeoutException($"Timed out after {timeout.TotalSeconds:0}s waiting for {description}.");
            Thread.Sleep(50);
        }
    }

    /// <summary>Waits until a control's text satisfies <paramref name="condition"/>, then returns it.</summary>
    public string WaitForText(string automationId, Func<string, bool> condition, string description, TimeSpan? timeout = null)
    {
        string text = "";
        WaitUntil(() => condition(text = GetText(automationId)), timeout ?? DefaultTimeout,
            $"{description} (last text of '{automationId}': \"{text}\")");
        return text;
    }

    /// <summary>Closes the app and deletes the session's data folder.</summary>
    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
            _process.WaitForExit(10_000);
        }
        _process.Dispose();
        TryDeleteDirectory(_dataDirectory);
    }

    #endregion

    #region Private Methods

    // The Debug build of the app, located from the repo root (found by walking up to
    // ReadyCode.sln) - or READYCODE_EXE, to test some other build.
    private static string FindAppExecutable()
    {
        if (Environment.GetEnvironmentVariable("READYCODE_EXE") is { Length: > 0 } exe)
            return exe;

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ReadyCode.sln")))
            {
                string path = Path.Combine(dir.FullName, "ReadyCode", "bin", "Debug", "net10.0-windows", "ReadyCode.exe");
                return File.Exists(path) ? path : throw new FileNotFoundException($"Build the app first (Debug): {path}");
            }
        }
        throw new DirectoryNotFoundException("Couldn't find the repo root (ReadyCode.sln) above " + AppContext.BaseDirectory);
    }

    // An owned dialog can show up in UI Automation as a child of its owner or as a top-level
    // window, so look in both places.
    private AutomationElement? FindDialog(string title)
    {
        var condition = new AndCondition(
            new PropertyCondition(AutomationElement.ProcessIdProperty, _process.Id),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window),
            new PropertyCondition(AutomationElement.NameProperty, title));
        return Window.FindFirst(TreeScope.Children, condition)
            ?? AutomationElement.RootElement.FindFirst(TreeScope.Children, condition);
    }

    private void EnsureForeground()
    {
        // Already in front - possibly one of the app's own dialogs, such as Settings. Leave it
        // there: switching to the main window would take the keys away from the dialog.
        if (IsAppInForeground())
            return;

        IntPtr hwnd = _process.MainWindowHandle;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (attempt == 0) SetForegroundWindow(hwnd);
            else ForceForeground(hwnd);
            Thread.Sleep(100);
            if (IsAppInForeground()) return;
        }
        throw new InvalidOperationException(
            "Couldn't bring the app to the foreground, so no keystrokes were sent. Don't use the keyboard or mouse while UI tests run.");
    }

    private bool IsAppInForeground()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint foregroundPid);
        return foregroundPid == (uint)_process.Id;
    }

    // Windows only lets the process that owns the foreground window, or that received the last
    // input, take the foreground - and the test host is neither (it's started in the background
    // by dotnet test, typically from a terminal in another app). Two standard ways round that:
    // a mouse "move" of zero distance, which counts as this process's input without moving the
    // pointer, and attaching to the foreground window's input queue while switching.
    private static void ForceForeground(IntPtr hwnd)
    {
        var input = new INPUT { type = InputMouse, mi = new MOUSEINPUT { dwFlags = MouseEventMove } };
        SendInput(1, [input], Marshal.SizeOf<INPUT>());

        if (IsIconic(hwnd)) ShowWindow(hwnd, ShowWindowRestore);

        uint foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        uint thisThread = GetCurrentThreadId();
        bool attached = foregroundThread != 0 && foregroundThread != thisThread
            && AttachThreadInput(thisThread, foregroundThread, true);
        try
        {
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(thisThread, foregroundThread, false);
        }
    }

    // The clipboard API needs an STA thread (test threads are MTA), and the clipboard can be
    // briefly locked by another app - so run on a fresh STA thread, retrying a few times.
    private static T RunOnStaThread<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            for (int attempt = 0; ; attempt++)
            {
                try { result = action(); error = null; return; }
                catch (ExternalException ex) when (attempt < 10) { error = ex; Thread.Sleep(100); }
                catch (Exception ex) { error = ex; return; }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return error == null ? result : throw new InvalidOperationException("Clipboard access failed.", error);
    }

    private static void TryDeleteDirectory(string path)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); return; }
            catch (IOException) { Thread.Sleep(200); }
            catch (UnauthorizedAccessException) { Thread.Sleep(200); }
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private const int ShowWindowRestore = 9;   // SW_RESTORE
    private const uint InputMouse = 0;         // INPUT_MOUSE
    private const uint MouseEventMove = 0x1;   // MOUSEEVENTF_MOVE (relative: 0, 0 doesn't move it)

    // INPUT's union is sized by its largest member, MOUSEINPUT, so declaring only that member
    // gives the right size on both x64 and ARM64.
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    #endregion
}
