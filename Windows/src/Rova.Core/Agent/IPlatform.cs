using System.Text.Json.Nodes;

namespace Rova.Core.Agent;

/// <summary>What the agent needs from the operating system. Windows implements it; tests use a fake.</summary>
public interface IPlatform
{
    string Name { get; }
    Task OpenUrlAsync(string url);
    Task<string> OpenAppAsync(string name);
    void Notify(string title, string text);
    /// <summary>Native Allow/Deny. Every outward-facing action goes through this.</summary>
    bool Confirm(string question);
    /// <summary>Secure box for a password or code. Returns null when skipped. The value never reaches a model.</summary>
    string? AskCredential(string hint);
    string? Ask(string question);
    string? ClipboardText();
    void SetClipboard(string text);
    /// <summary>The front window's app name and its text, read on this computer.</summary>
    (string App, string Text) FrontWindowText();
    /// <summary>volume N, mute, unmute, dark, light, battery, wifi, lock, disk.</summary>
    string SystemAction(string action, string? value);
    void Speak(string text);
    /// <summary>Runs a shell command in <paramref name="folder"/>, returning combined output and the exit code.</summary>
    (string Output, int Code) RunShell(string command, string folder, TimeSpan timeout);
    /// <summary>Screen and input tools for the step-by-step agent (ui, press, click, type, key, screenshot, ocr, …).</summary>
    IReadOnlyList<string> ScreenTools { get; }
    string ScreenToolManual { get; }
    JsonObject RunScreenTool(string name, IReadOnlyList<string> args);
}
