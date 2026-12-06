using System.Diagnostics;
using Rova.Core;
using Xunit;

namespace Rova.Core.Tests;

/// <summary>The C# client against the real Swift host from Mac Rova. Set ROVA_MAC_HOST to the binary built by tools/run-mac-host.sh.</summary>
public class MacInteropTests
{
    private static (Process process, int port, Pairing pairing)? Start(bool allowControl)
    {
        var path = Environment.GetEnvironmentVariable("ROVA_MAC_HOST");
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        var info = new ProcessStartInfo(path, allowControl ? "--allow-control" : "") { RedirectStandardOutput = true };
        var process = Process.Start(info)!;
        int port = 0; string code = "";
        for (var i = 0; i < 2; i++)
        {
            var line = process.StandardOutput.ReadLine() ?? throw new InvalidOperationException("Host exited early");
            if (line.StartsWith("PORT ")) port = int.Parse(line[5..]);
            if (line.StartsWith("CODE ")) code = line[5..].Trim();
        }
        return (process, port, Pairing.FromCode(code)!);
    }

    private static Task<Reply> Call((Process process, int port, Pairing pairing) h, Operation op, string? id = null, LinkAction? action = null, string? prompt = null) =>
        LinkClient.ExchangeAsync(new Request { Token = h.pairing.Token, Operation = op, Id = id, Action = action, Prompt = prompt }, "127.0.0.1", h.port, h.pairing);

    [Fact]
    public async Task ChatAgainstSwiftHost()
    {
        if (Start(false) is not { } h) return;
        try
        {
            var id = Guid.NewGuid().ToString().ToUpperInvariant();
            await Call(h, Operation.Submit, id, LinkAction.Chat, "hello from c#");
            Reply last = await Call(h, Operation.Status);
            for (var i = 0; i < 100 && last.Jobs.Any(j => j.Active); i++) { await Task.Delay(150); last = await Call(h, Operation.Status); }
            Assert.Equal(JobState.Complete, last.Jobs.Single().State);
            Assert.Equal("Reply to hello from c#", last.Jobs.Single().Result);
            Assert.NotNull((await Call(h, Operation.Submit, Guid.NewGuid().ToString(), LinkAction.Automate, "Notes")).Error);
            var wrong = new Pairing(new byte[32], h.pairing.Token);
            await Assert.ThrowsAsync<LinkException>(() => LinkClient.ExchangeAsync(
                new Request { Token = wrong.Token, Operation = Operation.Status }, "127.0.0.1", h.port, wrong));
        }
        finally { h.process.Kill(); }
    }
}
