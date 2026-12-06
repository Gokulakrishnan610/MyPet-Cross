using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Speech.Synthesis;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using Rova.Core;
using Rova.Core.Agent;

namespace Rova.Windows;

/// <summary>Rova's agent tools on Windows: UI Automation, input, OCR, audio, dialogs and the shell.</summary>
public sealed class WindowsPlatform : IPlatform
{
    private readonly Window _owner;
    private SpeechSynthesizer? _speech;
    public WindowsPlatform(Window owner) { _owner = owner; }

    public string Name => "Windows";

    private T OnUi<T>(Func<T> work) => _owner.Dispatcher.CheckAccess() ? work() : _owner.Dispatcher.Invoke(work);

    public Task OpenUrlAsync(string url)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        return Task.CompletedTask;
    }

    private static readonly Dictionary<string, string> KnownApps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["notepad"] = "notepad.exe", ["calculator"] = "calc.exe", ["calc"] = "calc.exe", ["paint"] = "mspaint.exe",
        ["explorer"] = "explorer.exe", ["file explorer"] = "explorer.exe", ["files"] = "explorer.exe", ["settings"] = "ms-settings:",
        ["terminal"] = "wt.exe", ["command prompt"] = "cmd.exe", ["powershell"] = "powershell.exe", ["task manager"] = "taskmgr.exe",
        ["edge"] = "msedge.exe", ["microsoft edge"] = "msedge.exe", ["chrome"] = "chrome.exe", ["google chrome"] = "chrome.exe",
        ["word"] = "winword.exe", ["excel"] = "excel.exe", ["powerpoint"] = "powerpnt.exe", ["outlook"] = "outlook.exe",
        ["teams"] = "msteams:", ["mail"] = "outlookmail:", ["calendar"] = "outlookcal:", ["photos"] = "ms-photos:", ["store"] = "ms-windows-store:",
        ["vs code"] = "code", ["vscode"] = "code", ["visual studio code"] = "code", ["spotify"] = "spotify:", ["whatsapp"] = "whatsapp:",
        ["camera"] = "microsoft.windows.camera:", ["clock"] = "ms-clock:", ["maps"] = "bingmaps:",
    };

    public Task<string> OpenAppAsync(string name)
    {
        if (KnownApps.TryGetValue(name.Trim(), out var target))
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return Task.FromResult(name);
        }
        // Start menu shortcuts cover almost every installed app.
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        };
        var shortcut = roots.Where(Directory.Exists)
            .SelectMany(r => Directory.EnumerateFiles(r, "*.lnk", SearchOption.AllDirectories))
            .Select(f => (File: f, Name: Path.GetFileNameWithoutExtension(f)))
            .OrderBy(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ? 0 : s.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .FirstOrDefault(s => s.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        if (shortcut.File is null) throw new LinkException($"“{name}” isn’t installed, or Windows can’t find it in the Start menu.");
        Process.Start(new ProcessStartInfo(shortcut.File) { UseShellExecute = true });
        return Task.FromResult(shortcut.Name);
    }

    public void Notify(string title, string text) => OnUi(() => { Toast.Show(title, text); return 0; });

    public bool Confirm(string question) => OnUi(() =>
        MessageBox.Show(_owner.IsVisible ? _owner : null!, question, "Rova wants to act", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);

    public string? AskCredential(string hint) => OnUi(() => Prompt.Ask("Rova needs you to enter a credential",
        "Type the password, code or card number. Rova fills it without seeing, saving or sending it." + (hint.Length > 0 ? "\n" + hint : ""), secret: true));

    public string? Ask(string question) => OnUi(() => Prompt.Ask("Rova has a question", question, secret: false));

    public string? ClipboardText() => OnUi(() => Clipboard.ContainsText() ? Clipboard.GetText() : null);
    public void SetClipboard(string text) => OnUi(() => { Clipboard.SetText(text); return 0; });

    public void Speak(string text)
    {
        try { _speech ??= new SpeechSynthesizer(); _speech.SpeakAsyncCancelAll(); _speech.SpeakAsync(text); } catch { }
    }

    public (string Output, int Code) RunShell(string command, string folder, TimeSpan timeout)
    {
        var info = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = folder };
        info.ArgumentList.Add("-NoProfile"); info.ArgumentList.Add("-NonInteractive"); info.ArgumentList.Add("-Command"); info.ArgumentList.Add(command);
        using var process = Process.Start(info)!;
        var output = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
        process.BeginOutputReadLine(); process.BeginErrorReadLine();
        if (!process.WaitForExit(timeout)) { process.Kill(true); throw new LinkException($"The command ran longer than {timeout.TotalSeconds:0} seconds and was stopped."); }
        process.WaitForExit();
        return (output.ToString(), process.ExitCode);
    }

    // ---- System controls ----

    public string SystemAction(string action, string? value)
    {
        switch (action)
        {
            case "volume":
                if (value is not null && int.TryParse(value.TrimEnd('%'), out var level)) { Audio.Volume = Math.Clamp(level, 0, 100) / 100f; return $"Volume is {Math.Clamp(level, 0, 100)}."; }
                return $"Volume is {Math.Round(Audio.Volume * 100)}.";
            case "mute": Audio.Muted = true; return "Muted.";
            case "unmute": Audio.Muted = false; return "Sound is on.";
            case "dark":
            case "light":
                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    key.SetValue("AppsUseLightTheme", action == "light" ? 1 : 0, RegistryValueKind.DWord);
                    key.SetValue("SystemUsesLightTheme", action == "light" ? 1 : 0, RegistryValueKind.DWord);
                }
                return action == "dark" ? "Dark mode is on." : "Light mode is on.";
            case "battery":
                if (!Native.GetSystemPowerStatus(out var power)) return "Battery status is not available.";
                if (power.BatteryFlag == 128) return "This computer has no battery; it runs on mains power.";
                var minutes = power.BatteryLifeTime > 0 ? $"; about {power.BatteryLifeTime / 3600}:{power.BatteryLifeTime % 3600 / 60:00} left" : "";
                return $"Battery: {power.BatteryLifePercent}%; {(power.ACLineStatus == 1 ? "charging" : "on battery")}{minutes}.";
            case "wifi":
                var (text, _) = RunShell("netsh wlan show interfaces", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), TimeSpan.FromSeconds(10));
                var ssid = text.Split('\n').FirstOrDefault(l => l.TrimStart().StartsWith("SSID", StringComparison.OrdinalIgnoreCase) && !l.Contains("BSSID"));
                return ssid is null ? "Wi-Fi is not connected." : "Wi-Fi: " + ssid.Split(':', 2)[1].Trim();
            case "lock": Native.LockWorkStation(); return "Locked.";
            case "disk":
                var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
                return $"{drive.Name} {drive.AvailableFreeSpace / 1_073_741_824} GB free of {drive.TotalSize / 1_073_741_824} GB.";
        }
        throw new LinkException("Unknown action. Use volume, mute, unmute, dark, light, battery, wifi, lock or disk.");
    }

    // ---- Screen help ----

    /// <summary>The window you were looking at (not Rova's), rendered even if covered, then read with Windows OCR.</summary>
    public (string App, string Text) FrontWindowText()
    {
        var own = Environment.ProcessId;
        var hwnd = Native.TopWindows().FirstOrDefault(h => Native.ProcessOf(h) != own) ;
        if (hwnd == IntPtr.Zero) throw new LinkException("No window to read.");
        var app = Process.GetProcessById(Native.ProcessOf(hwnd)).ProcessName;
        var automationText = AutomationText(hwnd);
        using var bitmap = Native.RenderWindow(hwnd);
        var ocr = bitmap is null ? "" : Ocr.Read(bitmap);
        return (app, ocr.Length >= automationText.Length ? ocr : automationText);
    }

    private static string AutomationText(IntPtr hwnd)
    {
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            var names = root.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition).Cast<AutomationElement>().Take(400)
                .Select(e => e.Current.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct();
            return string.Join("\n", names);
        }
        catch { return ""; }
    }

    // ---- Screen tools for the step-by-step agent ----

    public IReadOnlyList<string> ScreenTools { get; } = ["screenshot", "ocr", "ui", "press", "click", "type", "key", "scroll", "apps", "frontmost", "wait"];

    public string ScreenToolManual => """
        SCREEN AND INPUT  (clicks, typing and key presses ask the user first)
          ui ["App name"]                  List controls of the front or named window with labels and positions.
          press "label" ["App name"]       Press a named control.
          click X Y [right|double]         Click a screen point.   scroll up|down [amount]
          type "text"                      Type into the focused field. For passwords Rova shows a secure box instead.
          key "ctrl+l"                     Press a key combination (ctrl alt shift win + a key, enter, tab, esc, f1-f12).
          screenshot   ocr ["text"]        Capture the screen, or read its text with coordinates.
          apps   frontmost   wait SECONDS
        """;

    public JsonObject RunScreenTool(string name, IReadOnlyList<string> args)
    {
        string Arg(int i, string what) => i < args.Count && args[i].Length > 0 ? args[i] : throw new LinkException($"Missing argument: {what}.");
        switch (name)
        {
            case "apps":
                return new JsonObject { ["apps"] = new JsonArray(Process.GetProcesses().Where(p => p.MainWindowHandle != IntPtr.Zero && p.MainWindowTitle.Length > 0)
                    .Select(p => (JsonNode)$"{p.ProcessName} — {p.MainWindowTitle}").ToArray()) };
            case "frontmost":
            {
                var hwnd = Native.TopWindows().FirstOrDefault(h => Native.ProcessOf(h) != Environment.ProcessId);
                return new JsonObject { ["app"] = Process.GetProcessById(Native.ProcessOf(hwnd)).ProcessName, ["window"] = Native.Title(hwnd) };
            }
            case "wait":
                Thread.Sleep(TimeSpan.FromSeconds(Math.Clamp(double.Parse(Arg(0, "seconds")), 0, 30)));
                return new JsonObject { ["waited"] = args[0] };
            case "screenshot":
            {
                var folder = AgentHome.Ensure(AgentHome.Path2("agent", "shots"));
                var file = Path.Combine(folder, $"shot-{DateTime.Now.Ticks}.png");
                using var bitmap = Native.CaptureScreen();
                bitmap.Save(file, ImageFormat.Png);
                return new JsonObject { ["path"] = file, ["width"] = bitmap.Width, ["height"] = bitmap.Height };
            }
            case "ocr":
            {
                using var bitmap = Native.CaptureScreen();
                var lines = Ocr.Lines(bitmap).Where(l => args.Count == 0 || l.Text.Contains(args[0], StringComparison.OrdinalIgnoreCase)).Take(150);
                return new JsonObject { ["items"] = new JsonArray(lines.Select(l => (JsonNode)new JsonObject { ["text"] = l.Text, ["x"] = l.X, ["y"] = l.Y }).ToArray()) };
            }
            case "ui":
            {
                var window = args.Count > 0 ? FindWindow(args[0]) : Native.TopWindows().FirstOrDefault(h => Native.ProcessOf(h) != Environment.ProcessId);
                var root = AutomationElement.FromHandle(window);
                var items = root.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition).Cast<AutomationElement>().Take(300)
                    .Where(e => !string.IsNullOrWhiteSpace(e.Current.Name) && !e.Current.IsOffscreen)
                    .Select(e => (JsonNode)new JsonObject
                    {
                        ["role"] = e.Current.ControlType.ProgrammaticName.Replace("ControlType.", ""), ["label"] = LongMemory.Truncate(e.Current.Name, 120),
                        ["x"] = (int)(e.Current.BoundingRectangle.X + e.Current.BoundingRectangle.Width / 2), ["y"] = (int)(e.Current.BoundingRectangle.Y + e.Current.BoundingRectangle.Height / 2),
                    }).ToArray();
                return new JsonObject { ["app"] = Native.Title(window), ["count"] = items.Length, ["items"] = new JsonArray(items) };
            }
            case "press":
            {
                var label = Arg(0, "label");
                var window = args.Count > 1 ? FindWindow(args[1]) : Native.TopWindows().FirstOrDefault(h => Native.ProcessOf(h) != Environment.ProcessId);
                var element = AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition).Cast<AutomationElement>()
                    .Where(e => !e.Current.IsOffscreen && e.Current.Name.Length > 0)
                    .OrderBy(e => e.Current.Name.Equals(label, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .FirstOrDefault(e => e.Current.Name.Contains(label, StringComparison.OrdinalIgnoreCase))
                    ?? throw new LinkException($"“{label}” was not found in that window.");
                if (!Confirm($"Allow Rova to press “{element.Current.Name}” in {Native.Title(window)}?")) throw new LinkException("The user denied this action.");
                if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke)) ((InvokePattern)invoke).Invoke();
                else if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle)) ((TogglePattern)toggle).Toggle();
                else if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select)) ((SelectionItemPattern)select).Select();
                else Input.Click((int)(element.Current.BoundingRectangle.X + element.Current.BoundingRectangle.Width / 2), (int)(element.Current.BoundingRectangle.Y + element.Current.BoundingRectangle.Height / 2), false, false);
                return new JsonObject { ["pressed"] = element.Current.Name };
            }
            case "click":
            {
                var x = int.Parse(Arg(0, "x")); var y = int.Parse(Arg(1, "y"));
                var right = args.Skip(2).Contains("right"); var twice = args.Skip(2).Contains("double");
                if (!Confirm($"Allow Rova to {(right ? "right-" : twice ? "double-" : "")}click at ({x}, {y})?")) throw new LinkException("The user denied this action.");
                Input.Click(x, y, right, twice);
                return new JsonObject { ["clicked"] = $"{x},{y}" };
            }
            case "type":
            {
                var text = Arg(0, "text");
                var secureField = false;
                try { secureField = AutomationElement.FocusedElement?.Current.IsPassword == true; } catch { }
                if (secureField || Credentials.ContainsSecret(text))
                {
                    var value = AskCredential(secureField ? "A password field is focused." : "This looks like a password, code or card number.");
                    if (value is null) return new JsonObject { ["typed"] = 0, ["note"] = "The user chose not to enter the credential. Continue with the next step." };
                    Input.Type(value);
                    return new JsonObject { ["typed"] = 0, ["credential_filled"] = true };
                }
                if (!Confirm($"Allow Rova to type into the focused field?\n\n{LongMemory.Truncate(text, 400)}")) throw new LinkException("The user denied this action.");
                Input.Type(text);
                return new JsonObject { ["typed"] = text.Length };
            }
            case "key":
            {
                var combo = Arg(0, "key");
                if (!Confirm($"Allow Rova to press {combo}?")) throw new LinkException("The user denied this action.");
                Input.Key(combo);
                return new JsonObject { ["pressed"] = combo };
            }
            case "scroll":
                Input.Scroll(Arg(0, "direction") == "up" ? 1 : -1, args.Count > 1 && int.TryParse(args[1], out var n) ? n : 5);
                return new JsonObject { ["scrolled"] = args[0] };
        }
        throw new LinkException($"Unknown tool “{name}”.");
    }

    private static IntPtr FindWindow(string name)
    {
        var match = Process.GetProcesses().Where(p => p.MainWindowHandle != IntPtr.Zero)
            .FirstOrDefault(p => p.ProcessName.Contains(name, StringComparison.OrdinalIgnoreCase) || p.MainWindowTitle.Contains(name, StringComparison.OrdinalIgnoreCase));
        return match?.MainWindowHandle ?? throw new LinkException($"No open window for “{name}”. Open it first with open_app.");
    }
}

/// <summary>A small notification card in the corner of the screen.</summary>
internal static class Toast
{
    public static void Show(string title, string text)
    {
        var area = SystemParameters.WorkArea;
        var window = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent, Topmost = true,
            ShowInTaskbar = false, Width = 340, SizeToContent = SizeToContent.Height, ShowActivated = false,
            Content = new Border
            {
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x21, 0x1E, 0x33)), CornerRadius = new CornerRadius(12), Padding = new Thickness(14),
                BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x6E, 0x57)), BorderThickness = new Thickness(1),
                Child = new StackPanel { Children =
                {
                    new TextBlock { Text = title, FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.White },
                    new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE0, 0xDB, 0xF5)), Margin = new Thickness(0, 4, 0, 0) },
                } },
            },
        };
        window.Loaded += (_, _) => { window.Left = area.Right - window.ActualWidth - 16; window.Top = area.Bottom - window.ActualHeight - 16; };
        window.Show();
        System.Media.SystemSounds.Asterisk.Play();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        timer.Tick += (_, _) => { timer.Stop(); window.Close(); };
        timer.Start();
    }
}

/// <summary>Modal text or password prompt. The password box value is returned once and never logged.</summary>
internal static class Prompt
{
    public static string? Ask(string title, string message, bool secret)
    {
        var window = new Window { Title = title, Width = 420, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, ResizeMode = ResizeMode.NoResize };
        var box = new TextBox { Margin = new Thickness(0, 10, 0, 0) };
        var password = new PasswordBox { Margin = new Thickness(0, 10, 0, 0) };
        string? result = null;
        var ok = new Button { Content = secret ? "Fill it" : "Answer", IsDefault = true, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 8, 0) };
        var skip = new Button { Content = "Skip", IsCancel = true, Padding = new Thickness(14, 4, 14, 4) };
        ok.Click += (_, _) => { result = secret ? password.Password : box.Text.Trim(); password.Clear(); window.DialogResult = true; };
        window.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, secret ? password : box,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { ok, skip } } },
        };
        window.Loaded += (_, _) => { if (secret) password.Focus(); else box.Focus(); };
        return window.ShowDialog() == true && !string.IsNullOrEmpty(result) ? result : null;
    }
}

/// <summary>Windows' built-in OCR (Windows.Media.Ocr), on this computer.</summary>
internal static class Ocr
{
    public sealed record Line(string Text, int X, int Y);

    public static List<Line> Lines(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return Task.Run(async () =>
        {
            using var random = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            await random.WriteAsync(global::System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(stream.ToArray()));
            random.Seek(0);
            var decoder = await global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(random);
            using var software = await decoder.GetSoftwareBitmapAsync(global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
            var engine = global::Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages() ?? throw new LinkException("Windows OCR is not available for your language.");
            var result = await engine.RecognizeAsync(software);
            return result.Lines.Select(l =>
            {
                var first = l.Words.FirstOrDefault()?.BoundingRect;
                return new Line(l.Text, (int)(first?.X ?? 0), (int)(first?.Y ?? 0));
            }).ToList();
        }).GetAwaiter().GetResult();
    }

    public static string Read(Bitmap bitmap) => string.Join("\n", Lines(bitmap).Select(l => l.Text));
}

/// <summary>Mouse and keyboard through SendInput.</summary>
internal static class Input
{
    public static void Click(int x, int y, bool right, bool twice)
    {
        Native.SetCursorPos(x, y);
        for (var i = 0; i < (twice ? 2 : 1); i++)
        {
            Native.mouse_event(right ? 0x0008u : 0x0002u, 0, 0, 0, 0);
            Native.mouse_event(right ? 0x0010u : 0x0004u, 0, 0, 0, 0);
            Thread.Sleep(60);
        }
    }

    public static void Scroll(int direction, int notches) => Native.mouse_event(0x0800, 0, 0, (uint)(direction * 120 * notches), 0);

    public static void Type(string text)
    {
        var inputs = new List<Native.INPUT>();
        foreach (var ch in text.Replace("\r\n", "\n"))
        {
            if (ch == '\n') { inputs.Add(Native.Key(0x0D, false)); inputs.Add(Native.Key(0x0D, true)); continue; }
            inputs.Add(Native.Unicode(ch, false)); inputs.Add(Native.Unicode(ch, true));
        }
        Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Native.INPUT>());
    }

    private static readonly Dictionary<string, ushort> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = 0x11, ["control"] = 0x11, ["alt"] = 0x12, ["shift"] = 0x10, ["win"] = 0x5B, ["enter"] = 0x0D, ["return"] = 0x0D, ["tab"] = 0x09,
        ["esc"] = 0x1B, ["escape"] = 0x1B, ["space"] = 0x20, ["backspace"] = 0x08, ["delete"] = 0x2E, ["up"] = 0x26, ["down"] = 0x28,
        ["left"] = 0x25, ["right"] = 0x27, ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pagedown"] = 0x22,
    };

    public static void Key(string combo)
    {
        var codes = combo.Split('+').Select(k => k.Trim()).Select(k =>
            Keys.TryGetValue(k, out var v) ? v
            : k.Length == 1 ? (ushort)char.ToUpperInvariant(k[0])
            : k.StartsWith('f') && int.TryParse(k[1..], out var f) && f is >= 1 and <= 12 ? (ushort)(0x6F + f)
            : throw new LinkException($"Unknown key “{k}”.")).ToList();
        var inputs = codes.Select(c => Native.Key(c, false)).Concat(Enumerable.Reverse(codes).Select(c => Native.Key(c, true))).ToArray();
        Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>());
    }
}

/// <summary>Master volume through Core Audio.</summary>
internal static class Audio
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumerator { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator { int NotImpl1(); [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object endpoint); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr p); int UnregisterControlChangeNotify(IntPtr p); int GetChannelCount(out int c);
        int SetMasterVolumeLevel(float level, Guid ctx); int SetMasterVolumeLevelScalar(float level, Guid ctx);
        int GetMasterVolumeLevel(out float level); int GetMasterVolumeLevelScalar(out float level);
        int SetChannelVolumeLevel(uint ch, float level, Guid ctx); int SetChannelVolumeLevelScalar(uint ch, float level, Guid ctx);
        int GetChannelVolumeLevel(uint ch, out float level); int GetChannelVolumeLevelScalar(uint ch, out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, Guid ctx); int GetMute(out bool mute);
    }

    private static IAudioEndpointVolume Endpoint()
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(0, 1, out var device));
        var iid = typeof(IAudioEndpointVolume).GUID;
        Marshal.ThrowExceptionForHR(device.Activate(ref iid, 23, IntPtr.Zero, out var endpoint));
        return (IAudioEndpointVolume)endpoint;
    }

    public static float Volume
    {
        get { Endpoint().GetMasterVolumeLevelScalar(out var v); return v; }
        set { var e = Endpoint(); e.SetMute(false, Guid.Empty); e.SetMasterVolumeLevelScalar(value, Guid.Empty); }
    }

    public static bool Muted { set => Endpoint().SetMute(value, Guid.Empty); }
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, Reserved1; public int BatteryLifeTime, BatteryFullLifeTime; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public InputUnion u; }

    [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, int extra);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetTopWindow(IntPtr parent);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);

    public static INPUT Key(ushort vk, bool up) => new() { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? 2u : 0u } } };
    public static INPUT Unicode(char ch, bool up) => new() { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = 4u | (up ? 2u : 0u) } } };

    public static int ProcessOf(IntPtr hwnd) { GetWindowThreadProcessId(hwnd, out var pid); return pid; }
    public static string Title(IntPtr hwnd) { var b = new StringBuilder(256); GetWindowText(hwnd, b, 256); return b.ToString(); }

    /// <summary>Visible, titled top-level windows from front to back.</summary>
    public static IEnumerable<IntPtr> TopWindows()
    {
        for (var h = GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = GetWindow(h, 2))
            if (IsWindowVisible(h) && !IsIconic(h) && Title(h).Length > 0 && GetWindowRect(h, out var r) && r.Right - r.Left > 120) yield return h;
    }

    public static Bitmap? RenderWindow(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var r) || r.Right <= r.Left) return null;
        var bitmap = new Bitmap(r.Right - r.Left, r.Bottom - r.Top, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        var hdc = g.GetHdc();
        var ok = PrintWindow(hwnd, hdc, 2);
        g.ReleaseHdc(hdc);
        if (!ok) { g.CopyFromScreen(r.Left, r.Top, 0, 0, bitmap.Size); }
        return bitmap;
    }

    public static Bitmap CaptureScreen()
    {
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        var bitmap = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bitmap);
        g.CopyFromScreen(0, 0, 0, 0, new System.Drawing.Size(w, h));
        return bitmap;
    }
}
