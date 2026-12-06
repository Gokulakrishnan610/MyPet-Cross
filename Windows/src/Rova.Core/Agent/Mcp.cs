using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rova.Core.Agent;

/// <summary>
/// MCP servers listed in %APPDATA%\Rova\mcp.json, in the usual format:
/// {"mcpServers": {"name": {"command": "npx", "args": ["-y", "pkg"], "env": {}, "autoApprove": ["tool"]}}}
/// </summary>
public static class McpHub
{
    public sealed class ServerConfig
    {
        public string Command { get; set; } = "";
        public List<string>? Args { get; set; }
        public Dictionary<string, string>? Env { get; set; }
        public List<string>? AutoApprove { get; set; }
        public bool? Disabled { get; set; }
    }
    private sealed class FileShape { public Dictionary<string, ServerConfig> McpServers { get; set; } = []; }

    public static string ConfigFile => AgentHome.Path2("mcp.json");
    private static readonly ConcurrentDictionary<string, McpServer> Live = new();
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static Dictionary<string, ServerConfig> Servers()
    {
        try
        {
            var file = JsonSerializer.Deserialize<FileShape>(File.ReadAllText(ConfigFile), Options);
            return file?.McpServers.Where(s => s.Value.Disabled != true).ToDictionary() ?? [];
        }
        catch { return []; }
    }

    private static McpServer Server(string name)
    {
        if (Live.TryGetValue(name, out var running) && running.IsRunning) return running;
        var config = Servers().GetValueOrDefault(name) ?? throw new LinkException($"No MCP server called “{name}”. Servers: {string.Join(", ", Servers().Keys)}");
        var started = new McpServer(name, config);
        Live[name] = started;
        return started;
    }

    public static List<(string Id, string Description, string Params)> ListTools()
    {
        var all = new List<(string, string, string)>();
        foreach (var name in Servers().Keys.Order())
        {
            try
            {
                foreach (var tool in Server(name).Tools())
                {
                    var props = tool["inputSchema"]?["properties"] as JsonObject;
                    all.Add(($"{name}.{tool["name"]}", LongMemory.Truncate(tool["description"]?.ToString() ?? "", 160), string.Join(", ", props?.Select(p => p.Key) ?? [])));
                }
            }
            catch (Exception e) { all.Add(("error", $"{name}: {e.Message}", "")); }
        }
        return all;
    }

    public static string Catalog() => Servers().Count == 0 ? "" :
        $"MCP servers connected: {string.Join(", ", Servers().Keys.Order())}. Call one with mcp \"server.tool\" '{{json arguments}}'. Run mcp_tools to list them.";

    public static List<string>? Parameters(string id)
    {
        var parts = id.Split('.', 2);
        if (parts.Length != 2) return null;
        try
        {
            var tool = Server(parts[0]).Tools().FirstOrDefault(t => t["name"]?.ToString() == parts[1]);
            return (tool?["inputSchema"]?["properties"] as JsonObject)?.Select(p => p.Key).Order().ToList();
        }
        catch { return null; }
    }

    public static string Call(string id, JsonObject arguments, Func<string, bool> confirm)
    {
        var parts = id.Split('.', 2);
        if (parts.Length != 2) throw new LinkException("Name the tool as server.tool, for example github.search_issues.");
        var config = Servers().GetValueOrDefault(parts[0]) ?? throw new LinkException($"No MCP server called “{parts[0]}”. Servers: {string.Join(", ", Servers().Keys)}");
        var server = Server(parts[0]);
        if (!server.Tools().Any(t => t["name"]?.ToString() == parts[1])) throw new LinkException($"“{parts[0]}” has no tool called “{parts[1]}”. Run mcp_tools to see them.");
        if (config.AutoApprove?.Contains(parts[1]) != true &&
            !confirm($"Rova wants to use “{parts[1]}” from the MCP server “{parts[0]}”.\n\n{LongMemory.Truncate(arguments.ToJsonString(), 500)}"))
            throw new LinkException("The user denied this action.");
        return server.Call(parts[1], arguments);
    }

    public static void StopAll() { foreach (var s in Live.Values) s.Dispose(); Live.Clear(); }
}

/// <summary>One MCP server process speaking JSON-RPC over stdin and stdout, one message per line.</summary>
public sealed class McpServer : IDisposable
{
    private readonly Process _process;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _waiting = new();
    private int _nextId;
    private List<JsonObject>? _tools;
    public string Name { get; }
    public bool IsRunning => !_process.HasExited;

    public McpServer(string name, McpHub.ServerConfig config)
    {
        Name = name;
        var windows = OperatingSystem.IsWindows();
        var info = new ProcessStartInfo
        {
            FileName = windows ? "cmd.exe" : "/usr/bin/env",
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        };
        if (windows) { info.ArgumentList.Add("/c"); }
        info.ArgumentList.Add(config.Command);
        foreach (var arg in config.Args ?? []) info.ArgumentList.Add(arg.StartsWith('~') ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), arg[2..]) : arg);
        if (!windows)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            info.Environment["PATH"] = $"/opt/homebrew/bin:/usr/local/bin:{home}/.local/bin:{Environment.GetEnvironmentVariable("PATH")}";
        }
        foreach (var (key, value) in config.Env ?? []) info.Environment[key] = value;
        _process = Process.Start(info) ?? throw new LinkException($"Could not start the MCP server “{name}”.");
        _process.OutputDataReceived += (_, e) => Receive(e.Data);
        _process.ErrorDataReceived += (_, _) => { };
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        Request("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "Rova", ["version"] = "1.0" },
        }, TimeSpan.FromSeconds(60));
        Send(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" });
    }

    private void Send(JsonObject message)
    {
        lock (_process) { _process.StandardInput.WriteLine(message.ToJsonString()); _process.StandardInput.Flush(); }
    }

    private void Receive(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        try
        {
            if (JsonNode.Parse(line) is JsonObject message && message["id"] is JsonValue id && message["method"] is null
                && _waiting.TryRemove(id.GetValue<int>(), out var waiter)) waiter.TrySetResult(message);
        }
        catch { }
    }

    public JsonObject Request(string method, JsonObject parameters, TimeSpan? timeout = null)
    {
        var id = Interlocked.Increment(ref _nextId);
        var waiter = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = waiter;
        Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters });
        if (!waiter.Task.Wait(timeout ?? TimeSpan.FromSeconds(120)))
        {
            _waiting.TryRemove(id, out _);
            throw new LinkException(IsRunning ? $"The MCP server “{Name}” did not answer {method} in time." : $"The MCP server “{Name}” stopped. Check its command in mcp.json.");
        }
        var reply = waiter.Task.Result;
        if (reply["error"] is JsonObject error) throw new LinkException($"MCP {Name}: {error["message"]}");
        return reply["result"] as JsonObject ?? [];
    }

    public List<JsonObject> Tools() => _tools ??= (Request("tools/list", []) ["tools"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];

    public string Call(string tool, JsonObject arguments)
    {
        var result = Request("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments.DeepClone() });
        var text = string.Join("\n", (result["content"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(c => c["text"]?.ToString() ?? c["resource"]?["text"]?.ToString() ?? $"[{c["type"]}]"));
        if (result["isError"]?.GetValue<bool>() == true) throw new LinkException($"MCP {Name}.{tool}: {LongMemory.Truncate(text, 800)}");
        return text;
    }

    public void Dispose() { try { if (IsRunning) _process.Kill(entireProcessTree: true); } catch { } }
}

/// <summary>Ready-made servers for one-click setup.</summary>
public static class McpPresets
{
    public sealed record Preset(string Id, string Title, string Command, string[] Args, string? SecretKey, string? SecretLabel, string Note);

    public static readonly Preset[] All =
    [
        new("github", "GitHub", "npx", ["-y", "@modelcontextprotocol/server-github"], "GITHUB_PERSONAL_ACCESS_TOKEN", "GitHub personal access token", "Issues, pull requests, files and search. Needs Node.js."),
        new("notion", "Notion", "npx", ["-y", "@notionhq/notion-mcp-server"], "NOTION_TOKEN", "Notion integration token", "Pages you shared with the integration. Needs Node.js."),
        new("filesystem", "Documents folder", "npx", ["-y", "@modelcontextprotocol/server-filesystem", "~/Documents"], null, null, "Read and write files in Documents. Needs Node.js."),
        new("fetch", "Web fetch", "uvx", ["mcp-server-fetch"], null, null, "Fetch any web page as Markdown. Needs uv."),
        new("brave-search", "Brave Search", "npx", ["-y", "@brave/brave-search-mcp-server"], "BRAVE_API_KEY", "Brave Search API key", "Web and news search. Needs Node.js."),
        new("memory", "Knowledge graph", "npx", ["-y", "@modelcontextprotocol/server-memory"], null, null, "A local knowledge graph. Needs Node.js."),
    ];

    public static void Add(Preset preset, string? secret)
    {
        JsonObject root;
        try { root = JsonNode.Parse(File.ReadAllText(McpHub.ConfigFile)) as JsonObject ?? []; } catch { root = []; }
        var servers = root["mcpServers"] as JsonObject ?? [];
        var entry = new JsonObject { ["command"] = preset.Command, ["args"] = new JsonArray(preset.Args.Select(a => (JsonNode)a!).ToArray()) };
        if (preset.SecretKey is { } key && !string.IsNullOrEmpty(secret)) entry["env"] = new JsonObject { [key] = secret };
        servers[preset.Id] = entry;
        root["mcpServers"] = servers;
        AgentHome.Ensure(AgentHome.Folder);
        File.WriteAllText(McpHub.ConfigFile, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        McpHub.StopAll();
    }

    public static void Remove(string id)
    {
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(McpHub.ConfigFile)) as JsonObject ?? [];
            (root["mcpServers"] as JsonObject)?.Remove(id);
            File.WriteAllText(McpHub.ConfigFile, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
        McpHub.StopAll();
    }
}
