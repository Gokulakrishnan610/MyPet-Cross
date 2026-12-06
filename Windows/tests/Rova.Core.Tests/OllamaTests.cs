using Rova.Core;
using Xunit;

namespace Rova.Core.Tests;

public class OllamaTests
{
    [Theory]
    [InlineData("192.168.1.20:11434", "http://192.168.1.20:11434")]
    [InlineData("https://ollama.example.com/", "https://ollama.example.com")]
    [InlineData("http://localhost:11434", "http://localhost:11434")]
    [InlineData("http://user:pw@host", null)]
    [InlineData("ftp://host", null)]
    [InlineData("http://host/api", null)]
    [InlineData("http://host?x=1", null)]
    public void ServerAddressesAreValidated(string input, string? expected) => Assert.Equal(expected, RuntimeSettings.Normalize(input));

    [Fact]
    public void FitBadgesFollowMemory()
    {
        var settings = new RuntimeSettings();
        var manager = new ModelManager(new OllamaRuntime(settings)) { TotalMemoryBytes = 8_000_000_000 };
        Assert.Equal("Fits comfortably", manager.Fit(986_000_000).Label);
        Assert.Equal("May not fit", manager.Fit(9_000_000_000).Label);
    }

    [Fact]
    public async Task InvalidModelNamesAreRejected()
    {
        var manager = new ModelManager(new OllamaRuntime(new RuntimeSettings()));
        Assert.NotNull(await manager.AddAndDownloadAsync("../evil"));
        Assert.NotNull(await manager.AddAndDownloadAsync("Has Space"));
        Assert.NotNull(manager.Download("not-in-list:1b"));
        Assert.NotNull(manager.Delete("not-installed:1b"));
    }

    /// <summary>Needs Ollama installed. Uses Rova's real model folder on this Mac, so it lists and chats with your actual models.</summary>
    [Fact]
    public async Task ListsAndChatsWithRealModels()
    {
        var path = OllamaRuntime.FindOllama();
        var models = Environment.GetEnvironmentVariable("ROVA_MODELS_DIR");
        if (path is null || string.IsNullOrEmpty(models) || !Directory.Exists(models)) return;
        var settings = new RuntimeSettings { ModelsDirectory = models };
        using var runtime = new OllamaRuntime(settings);
        var manager = new ModelManager(runtime) { TotalMemoryBytes = 8_000_000_000 };
        await manager.RefreshAsync();
        Assert.True(manager.Info.Running, manager.Notice);
        var qwen = manager.Entries.Single(e => e.Name == "qwen2.5:1.5b");
        Assert.True(qwen.Installed);
        Assert.True(qwen.Bytes > 900_000_000);
        Assert.Equal("Fits comfortably", qwen.Fit);
        var reply = new System.Text.StringBuilder();
        await OllamaChat.StreamAsync(runtime, "qwen2.5:1.5b", "You are Rova. Reply briefly.", "Say hello in three words.", 0.2,
                                     t => reply.Append(t), CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(reply.ToString()));
    }
}
