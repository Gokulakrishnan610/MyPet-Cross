using System.Diagnostics;

namespace Rova.Core;

/// <summary>Starts Rova's own Ollama server when needed and stops it on exit. Never touches a server the user chose.</summary>
public sealed class OllamaRuntime : IDisposable
{
    private readonly RuntimeSettings _settings;
    private Process? _server;
    public HttpClient Http { get; } = new() { Timeout = Timeout.InfiniteTimeSpan };

    public OllamaRuntime(RuntimeSettings settings) { _settings = settings; }

    public RuntimeSettings Settings => _settings;

    public static string? FindOllama()
    {
        var env = Environment.GetEnvironmentVariable("ROVA_OLLAMA_PATH");
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        var candidates = new[]
        {
            env,
            local is null ? null : Path.Combine(local, "Programs", "Ollama", "ollama.exe"),
            @"C:\Program Files\Ollama\ollama.exe",
            "/Applications/Ollama.app/Contents/Resources/ollama",
            "/usr/local/bin/ollama",
            "/opt/homebrew/bin/ollama",
        };
        return candidates.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
    }

    public async Task EnsureRunningAsync(CancellationToken cancel = default)
    {
        if (await ReachableAsync(cancel)) return;
        if (!_settings.IsManaged)
            throw new LinkException($"Rova cannot reach the Ollama server at {_settings.Base}. Check the address in Settings → Models.");
        if (_server is not { HasExited: false })
        {
            var path = FindOllama() ?? throw new LinkException("Install Ollama (ollama.com) so Rova can start its own local model server.");
            Directory.CreateDirectory(_settings.ModelsDirectory);
            var info = new ProcessStartInfo(path, "serve") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            info.Environment["OLLAMA_HOST"] = $"127.0.0.1:{RuntimeSettings.DefaultPort}";
            info.Environment["OLLAMA_MODELS"] = _settings.ModelsDirectory;
            info.Environment["OLLAMA_NUM_PARALLEL"] = "1";
            info.Environment["OLLAMA_MAX_LOADED_MODELS"] = "1";
            info.Environment["OLLAMA_KEEP_ALIVE"] = "0";
            info.Environment["OLLAMA_NO_CLOUD"] = "1";
            _server = Process.Start(info);
            _server!.OutputDataReceived += (_, _) => { };
            _server.BeginOutputReadLine();
            _server.ErrorDataReceived += (_, _) => { };
            _server.BeginErrorReadLine();
        }
        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(250, cancel);
            if (await ReachableAsync(cancel)) return;
        }
        throw new LinkException("Rova could not start Ollama.");
    }

    public async Task<bool> ReachableAsync(CancellationToken cancel = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(_settings.IsLocalHost ? 1500 : 4000);
            using var response = await Http.GetAsync(_settings.Base + "/api/version", timeout.Token);
            return response.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        try { if (_server is { HasExited: false }) _server.Kill(entireProcessTree: true); } catch { }
        Http.Dispose();
    }
}
