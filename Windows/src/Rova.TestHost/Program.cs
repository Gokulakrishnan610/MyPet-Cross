using Rova.Core;

// A tiny Windows-side host for interoperability tests. Prints "PORT <n>" and "CODE <pairing code>", then serves until killed.
var host = new LinkHost
{
    AllowControl = args.Contains("--allow-control"),
    Chat = async (prompt, onText, cancel) => { await Task.Delay(400, cancel); onText("Reply to " + prompt); },
    Automate = async (prompt, onText, cancel) => { onText("✓ Opened " + prompt); await Task.Delay(300, cancel); onText("✓ Opened " + prompt + "\n\nDone"); },
    Search = async (prompt, cancel) => { await Task.Delay(100, cancel); return "result for " + prompt; },
};
await host.StartAsync();
Console.WriteLine($"PORT {host.Port}");
Console.WriteLine($"CODE {host.PairingCode}");
Console.Out.Flush();
await Task.Delay(Timeout.Infinite);
