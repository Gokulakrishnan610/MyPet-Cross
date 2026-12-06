using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rova.Core;

/// <summary>Lists, downloads and deletes Ollama models. Mirrors Mac Rova's ModelManager, including the memory-fit badges.</summary>
public sealed class ModelManager : IModelService
{
    private readonly OllamaRuntime _runtime;
    private readonly object _gate = new();
    private readonly List<(string Name, string Role)> _base;
    private readonly List<string> _custom = new();
    private readonly Dictionary<string, long> _installed = new();
    private readonly Dictionary<string, (string Details, string Modified, string Digest)> _facts = new();
    private readonly Dictionary<string, long> _registrySizes = new();
    private readonly Dictionary<string, CancellationTokenSource> _pulls = new();
    private readonly Dictionary<string, double> _progress = new();
    private readonly HashSet<string> _deleting = new();
    private readonly Dictionary<string, string> _failures = new();
    private bool _refreshing;
    private List<ModelInfo> _entries = new();
    private RuntimeInfo _info = new();

    public event Action? Changed;
    public string Notice { get; private set; } = "";
    public long TotalMemoryBytes { get; set; } = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

    public ModelManager(OllamaRuntime runtime, string primary = "qwen2.5:1.5b", string secondary = "qwen3:1.7b",
                        string vision = "moondream:1.8b", string tamil = "gemma3:1b-it-qat",
                        IEnumerable<string>? suggestions = null)
    {
        _runtime = runtime;
        var seen = new HashSet<string>();
        _base = new();
        void Add(string name, string role) { if (seen.Add(name)) _base.Add((name, role)); }
        Add(primary, "Primary"); Add(secondary, "Secondary"); Add(tamil, "Tamil"); Add(vision, "Vision");
        foreach (var name in suggestions ?? new[] { "qwen2.5:1.5b", "qwen3:1.7b", "gemma3:1b-it-qat", "qwen2.5:3b", "llama3.2:3b", "phi3:mini" })
            Add(name, "Suggested");
        Rebuild();
    }

    public IReadOnlyList<ModelInfo> Entries { get { lock (_gate) return _entries.ToList(); } }
    public RuntimeInfo Info { get { lock (_gate) return _info; } }

    private IEnumerable<(string Name, string Role)> Catalog =>
        _base.Concat(_custom.Where(c => !_base.Any(b => b.Name == c)).Select(c => (c, "Added by you")));

    /// <summary>A rough "will it run here" check, like LM Studio's badges.</summary>
    public (string Label, string Note) Fit(long bytes)
    {
        if (!_runtime.Settings.IsLocalHost) return ("Runs on the server", "Memory is the server’s, not this computer’s");
        double ram = Math.Max(TotalMemoryBytes, 1);
        var need = bytes * 1.2 + 300_000_000;
        var note = $"Needs about {Format(need)} of {Format(ram)} memory";
        var ratio = need / ram;
        return ratio < 0.35 ? ("Fits comfortably", note) : ratio < 0.6 ? ("Tight on this computer", note) : ("May not fit", note);
    }

    private static string Format(double bytes) => bytes >= 1e9 ? $"{bytes / 1e9:0.#} GB" : $"{bytes / 1e6:0} MB";

    private void Rebuild()
    {
        lock (_gate)
        {
            ModelInfo Entry(string name, string role)
            {
                var size = _installed.TryGetValue(name, out var s) ? s : _registrySizes.GetValueOrDefault(name);
                var fit = size > 0 ? Fit(size) : default((string, string)?);
                _facts.TryGetValue(name, out var facts);
                var pulling = _pulls.ContainsKey(name);
                return new ModelInfo
                {
                    Name = name, Role = role, Installed = _installed.ContainsKey(name), Bytes = size,
                    Progress = pulling ? _progress.GetValueOrDefault(name) : null,
                    Busy = pulling ? "Downloading" : (_deleting.Contains(name) ? "Deleting" : null),
                    Error = _failures.GetValueOrDefault(name), Details = facts.Details, Modified = facts.Modified, Digest = facts.Digest,
                    Fit = fit?.Item1, FitNote = fit?.Item2,
                    Custom = _custom.Contains(name) && !_base.Any(b => b.Name == name) ? true : null,
                };
            }
            var known = Catalog.Select(c => c.Name).ToHashSet();
            _entries = Catalog.Select(c => Entry(c.Name, c.Role))
                .Concat(_installed.Keys.Where(k => !known.Contains(k)).OrderBy(k => k).Select(k => Entry(k, "Other installed"))).ToList();
        }
        Changed?.Invoke();
    }

    public async Task RefreshAsync()
    {
        lock (_gate) { if (_refreshing) return; _refreshing = true; }
        try
        {
            await _runtime.EnsureRunningAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var text = await _runtime.Http.GetStringAsync(_runtime.Settings.Base + "/api/tags", timeout.Token);
            using var doc = JsonDocument.Parse(text);
            var found = new Dictionary<string, long>();
            var described = new Dictionary<string, (string, string, string)>();
            foreach (var model in doc.RootElement.GetProperty("models").EnumerateArray())
            {
                var name = model.GetProperty("name").GetString()!;
                found[name] = model.TryGetProperty("size", out var size) ? size.GetInt64() : 0;
                var parts = new List<string>();
                if (model.TryGetProperty("details", out var d))
                    foreach (var key in new[] { "family", "parameter_size", "quantization_level" })
                        if (d.TryGetProperty(key, out var v) && v.GetString() is { Length: > 0 } s) parts.Add(s);
                var when = model.TryGetProperty("modified_at", out var m) && DateTimeOffset.TryParse(m.GetString(), out var date)
                    ? date.LocalDateTime.ToString("g") : "";
                var digest = model.TryGetProperty("digest", out var dg) ? (dg.GetString() ?? "")[..Math.Min(12, (dg.GetString() ?? "").Length)] : "";
                described[name] = (string.Join(" · ", parts), when, digest);
            }
            lock (_gate)
            {
                _installed.Clear(); foreach (var kv in found) _installed[kv.Key] = kv.Value;
                _facts.Clear(); foreach (var kv in described) _facts[kv.Key] = kv.Value;
                Notice = "";
            }
            Rebuild();
            foreach (var (name, _) in Catalog.ToList())
                if (!found.ContainsKey(name) && !_registrySizes.ContainsKey(name))
                    if (await LibrarySizeAsync(name) is { } bytes) lock (_gate) _registrySizes[name] = bytes;
            lock (_gate)
            {
                var folder = _runtime.Settings.ModelsDirectory;
                long free = 0;
                try { if (_runtime.Settings.IsManaged) free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace; } catch { }
                var version = "";
                try { version = JsonDocument.Parse(_runtime.Http.GetStringAsync(_runtime.Settings.Base + "/api/version").GetAwaiter().GetResult())
                            .RootElement.GetProperty("version").GetString() ?? ""; } catch { }
                _info = new RuntimeInfo
                {
                    MacName = Environment.MachineName, Version = version, Running = version.Length > 0,
                    Endpoint = _runtime.Settings.IsManaged ? $"Rova’s own Ollama server · 127.0.0.1:{RuntimeSettings.DefaultPort}"
                                                           : $"Ollama server you chose · {_runtime.Settings.Base}",
                    ModelsPath = _runtime.Settings.IsManaged ? folder : "Managed by that server",
                    ModelsBytes = found.Values.Sum(), FreeBytes = free,
                    Note = _runtime.Settings.IsManaged ? "Only models in this folder are visible to Rova." : "Rova uses the models on that server.",
                };
            }
        }
        catch (Exception e) { lock (_gate) { Notice = e.Message; _info.Running = false; } }
        finally { lock (_gate) _refreshing = false; }
        Rebuild();
    }

    private static (string Repo, string Tag) RepoAndTag(string name)
    {
        var parts = name.Split(':', 2);
        return (parts[0].Contains('/') ? parts[0] : "library/" + parts[0], parts.Length > 1 ? parts[1] : "latest");
    }

    /// <summary>Asks Ollama's public library how big a model is. Only the model name is sent.</summary>
    private async Task<long?> LibrarySizeAsync(string name)
    {
        try
        {
            var (repo, tag) = RepoAndTag(name);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://registry.ollama.ai/v2/{repo}/manifests/{tag}");
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.docker.distribution.manifest.v2+json");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var response = await _runtime.Http.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            var total = doc.RootElement.GetProperty("layers").EnumerateArray().Sum(l => l.GetProperty("size").GetInt64());
            return total > 0 ? total : null;
        }
        catch { return null; }
    }

    private static readonly Regex ValidName = new(@"^[a-z0-9][a-z0-9._-]*(/[a-z0-9][a-z0-9._-]*)?(:[a-z0-9][a-z0-9._-]*)?$", RegexOptions.Compiled);

    /// <summary>Adds a model from Ollama's library to the list and starts downloading it. Returns an error message or null.</summary>
    public async Task<string?> AddAndDownloadAsync(string raw)
    {
        var name = raw.Trim().ToLowerInvariant();
        if (!ValidName.IsMatch(name) || name.Length > 80) return "Enter a model name like llama3.2:3b.";
        var full = name.Contains(':') ? name : name + ":latest";
        if (!Catalog.Any(c => c.Name == full))
        {
            if (await LibrarySizeAsync(full) is not { } size) return $"Ollama’s library has no model called {full}. Check the name at ollama.com/library.";
            lock (_gate) { _registrySizes[full] = size; _custom.Add(full); }
            Rebuild();
        }
        return Download(full);
    }

    public void RemoveFromList(string name)
    {
        lock (_gate) { if (_installed.ContainsKey(name) || !_custom.Remove(name)) return; }
        Rebuild();
    }

    public string? Download(string name)
    {
        lock (_gate)
        {
            if (!Catalog.Any(c => c.Name == name)) return "That model is not in Rova’s list.";
            if (_installed.ContainsKey(name)) return $"{name} is already downloaded.";
            if (_pulls.Count > 0) return "Wait for the current download to finish.";
            if (_deleting.Contains(name)) return $"{name} is being deleted.";
            _failures.Remove(name);
            _progress[name] = 0;
            var cts = new CancellationTokenSource();
            _pulls[name] = cts;
            _ = Task.Run(() => RunDownload(name, cts));
        }
        Rebuild();
        return null;
    }

    public void CancelDownload(string name) { lock (_gate) { if (_pulls.TryGetValue(name, out var c)) c.Cancel(); } }

    private async Task RunDownload(string name, CancellationTokenSource cts)
    {
        try
        {
            await _runtime.EnsureRunningAsync(cts.Token);
            using var request = new HttpRequestMessage(HttpMethod.Post, _runtime.Settings.Base + "/api/pull")
            { Content = new StringContent(JsonSerializer.Serialize(new { model = name, stream = true }), Encoding.UTF8, "application/json") };
            using var response = await _runtime.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (!response.IsSuccessStatusCode) throw new LinkException("Ollama could not start the download.");
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cts.Token));
            var layers = new Dictionary<string, (double Total, double Done)>();
            while (await reader.ReadLineAsync(cts.Token) is { } line)
            {
                if (line.Length == 0) continue;
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out var err)) throw new LinkException(err.GetString() ?? "Download failed.");
                if (root.TryGetProperty("digest", out var digest) && root.TryGetProperty("total", out var total) && total.GetDouble() > 0)
                {
                    layers[digest.GetString()!] = (total.GetDouble(), root.TryGetProperty("completed", out var c) ? c.GetDouble() : 0);
                    var all = layers.Values.Aggregate((0.0, 0.0), (a, l) => (a.Item1 + l.Total, a.Item2 + l.Done));
                    lock (_gate) _progress[name] = Math.Min(all.Item2 / all.Item1, 1);
                    Rebuild();
                }
            }
        }
        catch (Exception e) when (!cts.IsCancellationRequested) { lock (_gate) _failures[name] = e.Message; }
        catch { }
        lock (_gate) { _pulls.Remove(name); _progress.Remove(name); }
        await RefreshAsync();
    }

    public string? Delete(string name)
    {
        lock (_gate)
        {
            if (!_installed.ContainsKey(name)) return $"{name} is not downloaded.";
            if (_pulls.ContainsKey(name) || !_deleting.Add(name)) return $"{name} is busy.";
            _failures.Remove(name);
        }
        Rebuild();
        _ = Task.Run(async () =>
        {
            try
            {
                await _runtime.EnsureRunningAsync();
                using var request = new HttpRequestMessage(HttpMethod.Delete, _runtime.Settings.Base + "/api/delete")
                { Content = new StringContent(JsonSerializer.Serialize(new { model = name, name }), Encoding.UTF8, "application/json") };
                using var response = await _runtime.Http.SendAsync(request);
                if (!response.IsSuccessStatusCode) throw new LinkException($"Ollama could not delete {name}.");
            }
            catch (Exception e) { lock (_gate) _failures[name] = e.Message; }
            lock (_gate) _deleting.Remove(name);
            await RefreshAsync();
        });
        return null;
    }
}
