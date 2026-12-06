using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nova.Core.Agent;

/// <summary>Calls the local Ollama server for structured decisions and plain answers.</summary>
public sealed class LocalModels
{
    private readonly OllamaRuntime _runtime;
    public LocalModels(OllamaRuntime runtime) { _runtime = runtime; }

    /// <summary>Bigger computers get longer context. 8 GB keeps small values so models stay in memory.</summary>
    public static int MemoryScale { get; } = (GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1_073_741_824L) switch
    {
        >= 32 => 4,
        >= 16 => 2,
        _ => 1,
    };

    /// <summary>Returns one JSON object that matches <paramref name="schema"/>.</summary>
    public async Task<string> DecideAsync(string model, string instructions, string prompt, JsonObject schema, CancellationToken cancel = default)
    {
        await _runtime.EnsureRunningAsync(cancel);
        var body = new JsonObject
        {
            ["model"] = model, ["stream"] = false, ["keep_alive"] = "45s", ["format"] = schema.DeepClone(),
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = instructions },
                new JsonObject { ["role"] = "user", ["content"] = prompt }),
            ["options"] = new JsonObject { ["num_ctx"] = 4096 * MemoryScale, ["num_predict"] = 420, ["temperature"] = 0 },
        };
        if (model.StartsWith("qwen3:")) body["think"] = false;
        var reply = await PostAsync(body, cancel);
        return reply.TrimStart().StartsWith('{') ? reply : reply[Math.Max(0, reply.IndexOf('{'))..];
    }

    /// <summary>A complete answer. <paramref name="messages"/> are (role, content) pairs.</summary>
    public async Task<string> AskAsync(string model, IEnumerable<(string Role, string Content)> messages, double temperature = 0.3, CancellationToken cancel = default)
    {
        await _runtime.EnsureRunningAsync(cancel);
        var list = new JsonArray();
        foreach (var (role, content) in messages) list.Add(new JsonObject { ["role"] = role, ["content"] = content });
        var body = new JsonObject
        {
            ["model"] = model, ["stream"] = false, ["keep_alive"] = 0, ["messages"] = list,
            ["options"] = new JsonObject { ["num_ctx"] = 2048 * MemoryScale, ["num_predict"] = 512 * Math.Min(MemoryScale, 2), ["temperature"] = temperature },
        };
        if (model.StartsWith("qwen3:")) body["think"] = false;
        var text = (await PostAsync(body, cancel)).Trim();
        if (text.Length == 0) throw new LinkException("The local model returned an empty answer.");
        return text;
    }

    private async Task<string> PostAsync(JsonObject body, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _runtime.Settings.Base + "/api/chat")
        { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        using var response = await _runtime.Http.SendAsync(request, cancel);
        var text = await response.Content.ReadAsStringAsync(cancel);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new LinkException($"Model missing. Download {body["model"]} in Models.");
        if (!response.IsSuccessStatusCode) throw new LinkException("The local model request failed.");
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content)
            ? content.GetString() ?? "" : "";
    }

    /// <summary>Installed model names on the server.</summary>
    public async Task<HashSet<string>> InstalledAsync(CancellationToken cancel = default)
    {
        try
        {
            await _runtime.EnsureRunningAsync(cancel);
            var json = await _runtime.Http.GetStringAsync(_runtime.Settings.Base + "/api/tags", cancel);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("models").EnumerateArray()
                .Select(m => m.GetProperty("name").GetString() ?? "").Where(n => n.Length > 0).ToHashSet();
        }
        catch { return []; }
    }
}
