using Nova.Core;
using Xunit;

namespace Nova.Core.Tests;

/// <summary>The C# client talks to the C# host over real TLS 1.3 on this machine.</summary>
public class LoopbackTests
{
    private static async Task<(LinkHost host, Pairing pairing)> StartHost()
    {
        var host = new LinkHost
        {
            Chat = async (prompt, onText, cancel) => { await Task.Delay(300, cancel); onText("Reply to " + prompt); },
            Automate = async (prompt, onText, cancel) => { onText("✓ Opened " + prompt); await Task.Delay(200, cancel); onText("✓ Opened " + prompt + "\n\nDone"); },
            Search = async (prompt, cancel) => { await Task.Delay(100, cancel); return "result for " + prompt; },
        };
        await host.StartAsync();
        return (host, Pairing.FromCode(host.PairingCode)!);
    }

    private static Task<Reply> Call(LinkHost host, Pairing pairing, Operation op, string? id = null, LinkAction? action = null, string? prompt = null) =>
        LinkClient.ExchangeAsync(new Request { Token = pairing.Token, Operation = op, Id = id, Action = action, Prompt = prompt },
                                 "127.0.0.1", host.Port, pairing);

    private static async Task<Reply> WaitFor(LinkHost host, Pairing pairing, Func<Reply, bool> done)
    {
        Reply last = await Call(host, pairing, Operation.Status);
        for (var i = 0; i < 40 && !done(last); i++) { await Task.Delay(100); last = await Call(host, pairing, Operation.Status); }
        return last;
    }

    [Fact]
    public async Task ChatSearchAndClear()
    {
        var (host, pairing) = await StartHost();
        using var _ = host;
        var id = Guid.NewGuid().ToString().ToUpperInvariant();
        Reply started;
        try { started = await Call(host, pairing, Operation.Submit, id, LinkAction.Chat, "hello"); }
        catch (LinkException e) { await Task.Delay(500); throw new Xunit.Sdk.XunitException("Client said: " + e.Message + " Server said: " + host.LastConnectionError); }
        Assert.Single(started.Jobs);
        var done = await WaitFor(host, pairing, r => r.Jobs.All(j => !j.Active));
        Assert.Equal(JobState.Complete, done.Jobs.Single().State);
        Assert.Equal("Reply to hello", done.Jobs.Single().Result);
        // The same id does not create a second job.
        Assert.Single((await Call(host, pairing, Operation.Submit, id, LinkAction.Chat, "hello")).Jobs);
        var search = Guid.NewGuid().ToString();
        await Call(host, pairing, Operation.Submit, search, LinkAction.Search, "cats");
        done = await WaitFor(host, pairing, r => r.Jobs.All(j => !j.Active));
        Assert.Equal("result for cats", done.Jobs.Single(j => j.Id == search).Result);
        Assert.Single((await Call(host, pairing, Operation.RemoveJob, id)).Jobs);
        Assert.Empty((await Call(host, pairing, Operation.ClearJobs, prompt: "finished")).Jobs);
    }

    [Fact]
    public async Task ControlIsGatedAndCancelWorks()
    {
        var (host, pairing) = await StartHost();
        using var _ = host;
        var denied = await Call(host, pairing, Operation.Submit, Guid.NewGuid().ToString(), LinkAction.Automate, "Notes");
        Assert.NotNull(denied.Error);
        Assert.False((await Call(host, pairing, Operation.Status)).AllowsControl);
        host.AllowControl = true;
        var id = Guid.NewGuid().ToString();
        await Call(host, pairing, Operation.Submit, id, LinkAction.Automate, "Notes");
        var done = await WaitFor(host, pairing, r => r.Jobs.All(j => !j.Active));
        Assert.EndsWith("Done", done.Jobs.Single().Result);
        Assert.True(done.AllowsControl);

        var chat = Guid.NewGuid().ToString();
        await Call(host, pairing, Operation.Submit, chat, LinkAction.Chat, "slow");
        var cancelled = await Call(host, pairing, Operation.Cancel, chat);
        Assert.Equal(JobState.Cancelled, cancelled.Jobs.Single(j => j.Id == chat).State);
        Assert.Empty((await Call(host, pairing, Operation.ClearJobs, prompt: "all")).Jobs);
    }

    [Fact]
    public async Task WrongCertificateAndTokenAreRejected()
    {
        var (host, pairing) = await StartHost();
        using var _ = host;
        var wrongPin = new Pairing(new byte[32], pairing.Token);
        await Assert.ThrowsAsync<LinkException>(() => Call(host, wrongPin, Operation.Status));
        var wrongToken = new Pairing(pairing.Fingerprint, new byte[32]);
        await Assert.ThrowsAsync<LinkException>(() => Call(host, wrongToken, Operation.Status));
        Assert.Empty((await Call(host, pairing, Operation.Status)).Jobs);
    }

    [Fact]
    public async Task ReportsCapabilitiesAndHintsInTheLink()
    {
        var (host, pairing) = await StartHost();
        using var _ = host;
        var status = await Call(host, pairing, Operation.Status);
        Assert.Contains("chat", status.Capabilities!);
        Assert.Contains("agent", status.Capabilities!);
        Assert.DoesNotContain("models", status.Capabilities!);
        var scanned = PairingLink.Parse(host.PairingLink)!;
        Assert.Equal(host.Port, scanned.Port ?? host.Port);
        Assert.Equal(pairing.Code, scanned.Pairing.Code);
    }
}
