using System.Text;
using System.Text.Json;

namespace Rova.Core;

public static class OllamaChat
{
    /// <summary>Streams a reply from the chosen model. Each fragment is passed to <paramref name="onText"/>.</summary>
    public static async Task StreamAsync(OllamaRuntime runtime, string model, string system, string prompt, double temperature,
                                         Action<string> onText, CancellationToken cancel)
    {
        await runtime.EnsureRunningAsync(cancel);
        var body = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["stream"] = true,
            ["keep_alive"] = 0,
            ["messages"] = new[] { new { role = "system", content = system }, new { role = "user", content = prompt } },
            ["options"] = new { num_ctx = 2048, num_predict = 512, temperature },
        };
        if (model.StartsWith("qwen3:")) body["think"] = false;
        using var request = new HttpRequestMessage(HttpMethod.Post, runtime.Settings.Base + "/api/chat")
        { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        using var response = await runtime.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) throw new LinkException($"Model missing. Download {model} in Models.");
        if (!response.IsSuccessStatusCode) throw new LinkException("The Ollama request failed. Check the model and server.");
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancel));
        var finished = false;
        while (await reader.ReadLineAsync(cancel) is { } line)
        {
            if (line.Length == 0) continue;
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out _)) throw new LinkException("The model reported an error during generation.");
            if (root.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content))
            {
                var text = content.GetString();
                if (!string.IsNullOrEmpty(text)) onText(text);
            }
            if (root.TryGetProperty("done", out var done) && done.GetBoolean()) { finished = true; break; }
        }
        if (!finished) throw new LinkException("The connection closed before the response finished.");
    }
}
