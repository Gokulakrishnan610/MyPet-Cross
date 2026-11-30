using System.Text.Json;
using System.Text.Json.Nodes;
using Nova.Core;
using Xunit;

namespace Nova.Core.Tests;

public class GoldenTests
{
    private static readonly string Dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../Protocol/golden"));
    private static string Text(string name) => File.ReadAllText(Path.Combine(Dir, name));

    [Theory]
    [InlineData("request-status.json")]
    [InlineData("request-submit-chat.json")]
    [InlineData("request-model-pull.json")]
    public void RequestsRoundTrip(string name)
    {
        var request = JsonSerializer.Deserialize<Request>(Text(name), NovaLink.Json)!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Text(name)), JsonNode.Parse(JsonSerializer.Serialize(request, NovaLink.Json))), name);
    }

    [Theory]
    [InlineData("reply-full.json")]
    [InlineData("reply-error.json")]
    public void RepliesRoundTrip(string name)
    {
        var reply = JsonSerializer.Deserialize<Reply>(Text(name), NovaLink.Json)!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Text(name)), JsonNode.Parse(JsonSerializer.Serialize(reply, NovaLink.Json))), name);
    }

    [Fact]
    public void FullReplyFields()
    {
        var reply = JsonSerializer.Deserialize<Reply>(Text("reply-full.json"), NovaLink.Json)!;
        Assert.Equal(7, reply.Revision);
        Assert.Equal(LinkAction.Automate, reply.Jobs.Single().Action);
        Assert.True(reply.Jobs.Single().Active);
        Assert.Equal(new byte[] { 1, 2, 3 }, reply.Snapshot);
        Assert.Equal("qwen2.5:1.5b", reply.Models!.Single().Name);
        Assert.True(reply.AllowsControl);
    }

    [Fact]
    public void PairingFromSwift()
    {
        var lines = Text("pairing.txt").Split('\n');
        var fromCode = Pairing.FromCode(lines[0])!;
        var scanned = PairingLink.Parse(lines[1])!;
        Assert.Equal("Nova’s MacBook Pro", scanned.ComputerName);
        Assert.Equal(fromCode.Code, scanned.Pairing.Code);
        Assert.All(fromCode.Fingerprint, b => Assert.Equal(0xAB, b));
    }

    [Fact]
    public void PlusIsNotASpaceAndOurLinksRoundTrip()
    {
        var pairing = new Pairing(Enumerable.Repeat((byte)0xF8, 32).ToArray(), Enumerable.Repeat((byte)0xF8, 32).ToArray());
        Assert.Contains('+', pairing.Code);
        var scanned = PairingLink.Parse(PairingLink.Make(pairing, "PC"))!;
        Assert.Equal(pairing.Code, scanned.Pairing.Code);
        Assert.Equal("PC", scanned.ComputerName);
        Assert.Equal(pairing.Code, PairingLink.Parse("novalink://pair?c=" + pairing.Code.Replace("=", "%3D"))!.Pairing.Code);
    }

    [Fact]
    public void AddressHintsAndCapabilities()
    {
        var lines = Text("pairing.txt").Split('\n');
        var hinted = PairingLink.Parse(lines[2])!;
        Assert.Equal(new[] { "192.168.1.20", "10.0.0.5" }, hinted.Hosts);
        Assert.Equal(50047, hinted.Port);
        Assert.Empty(PairingLink.Parse(lines[1])!.Hosts!);
        var bad = PairingLink.Parse(lines[2].Replace("192.168.1.20,10.0.0.5", "8.8.8.8,999.1.1.1,192.168.1.5"))!;
        Assert.Equal(new[] { "192.168.1.5" }, bad.Hosts);
        var reply = JsonSerializer.Deserialize<Reply>(Text("reply-capabilities.json"), NovaLink.Json)!;
        Assert.Equal(new[] { "chat", "search", "agent", "screen", "models" }, reply.Capabilities);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Text("reply-capabilities.json")), JsonNode.Parse(JsonSerializer.Serialize(reply, NovaLink.Json))));
        // Links we make parse the same way.
        var pairing = Pairing.FromCode(lines[0])!;
        var ours = PairingLink.Parse(PairingLink.Make(pairing, "PC", new[] { "192.168.1.9" }, 4000))!;
        Assert.Equal(new[] { "192.168.1.9" }, ours.Hosts);
        Assert.Equal(4000, ours.Port);
    }

    [Fact]
    public void BadInputIsRejected()
    {
        Assert.Null(PairingLink.Parse("novalink://pair?c=bad"));
        Assert.Null(Pairing.FromCode("not base64!"));
    }
}
