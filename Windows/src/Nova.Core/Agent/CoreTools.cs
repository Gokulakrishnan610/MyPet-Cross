using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Nova.Core.Agent;

/// <summary>Tools that work the same on every desktop: files, terminal, memory, skills, schedules, documents, MCP and the web.</summary>
public sealed class CoreTools
{
    private readonly IPlatform _platform;
    public CoreTools(IPlatform platform) { _platform = platform; }

    public static readonly string[] Names =
    [
        "web_search", "web_read", "open_url", "open_app", "search", "notify", "confirm", "clipboard_get", "clipboard_set",
        "shell", "read_file", "write_file", "edit_file", "undo_edit", "list_dir", "find_files", "doc_search", "project_info",
        "remember", "recall", "forget", "skill", "schedule", "remind", "schedules", "unschedule", "now", "weather",
        "system", "say", "ask", "mcp_tools", "mcp",
    ];

    public const string Manual = """
        APPS AND WEB
          open_app "Name"   open_url URL   search "query" (Google in the browser)
          web_search "query"   web_read "https://…"   clipboard_get / clipboard_set "text"   notify "title" "text"
        FILES AND TERMINAL  (writing, editing and commands ask the user first)
          shell "command"               Run a command in the project folder if set, else the home folder.
          read_file "path"  list_dir "path"  find_files "name" [folder]  write_file "path" "content"  edit_file "path" "old" "new"  undo_edit
          doc_search "path" "question"  project_info
        MEMORY, SKILLS AND TIME
          remember "fact"  recall ["words"]  forget "words"  skill "name"
          schedule "request" "when"  remind "text" "when"  schedules  unschedule "id"  now  weather ["city"]
        COMPUTER
          system "action" [value]  volume 0-100 | mute | unmute | dark | light | battery | wifi | lock | disk
          say "text"   ask "question"   confirm "question"
        CONNECTED SERVICES
          mcp_tools   mcp "server.tool" '{json}'
        """;

    private static readonly string[] Blocked = [".ssh", "AppData\\Roaming\\Microsoft\\Credentials", "AppData\\Local\\Microsoft\\Credentials", ".gnupg", "Login Data", "Cookies", ".aws"];

    public static string FilePath(string raw)
    {
        var trimmed = raw.Trim().Trim('"');
        if (trimmed.Length == 0) throw new LinkException("Give a file path.");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (trimmed.StartsWith('~')) trimmed = Path.Combine(home, trimmed.TrimStart('~', '/', '\\'));
        var full = Path.GetFullPath(Path.IsPathRooted(trimmed) ? trimmed : Path.Combine(home, trimmed));
        if (Blocked.Any(b => full.Contains(b, StringComparison.OrdinalIgnoreCase)))
            throw new LinkException("NOVA does not read or change key, password or cookie stores.");
        return full;
    }

    private static string Arg(IReadOnlyList<string> args, int index, string name) =>
        index < args.Count && args[index].Length > 0 ? args[index] : throw new LinkException($"Missing argument: {name}.");

    public async Task<JsonObject> RunAsync(string name, IReadOnlyList<string> args, CancellationToken cancel = default)
    {
        switch (name)
        {
            case "web_search":
                var results = await Web.SearchAsync(Arg(args, 0, "query"), cancel);
                return new JsonObject { ["results"] = new JsonArray(results.Take(5).Select(r => (JsonNode)new JsonObject { ["title"] = r.Title, ["url"] = r.Url, ["text"] = r.Snippet }).ToArray()) };
            case "web_read":
                return new JsonObject { ["text"] = await Web.ReadAsync(Arg(args, 0, "url"), cancel) };
            case "open_url":
                var url = Arg(args, 0, "url");
                if (!url.Contains("://")) url = "https://" + url;
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new LinkException("Only http and https addresses are allowed.");
                await _platform.OpenUrlAsync(uri.ToString());
                return new JsonObject { ["opened"] = uri.ToString() };
            case "open_app":
                return new JsonObject { ["opened"] = await _platform.OpenAppAsync(Arg(args, 0, "app name")) };
            case "search":
                var query = Arg(args, 0, "query");
                await _platform.OpenUrlAsync("https://www.google.com/search?q=" + Uri.EscapeDataString(query));
                return new JsonObject { ["searched"] = query };
            case "notify":
                _platform.Notify(Arg(args, 0, "title"), args.Count > 1 ? args[1] : "");
                return new JsonObject { ["notified"] = true };
            case "confirm":
                return new JsonObject { ["approved"] = _platform.Confirm(Arg(args, 0, "question")) };
            case "clipboard_get":
                return new JsonObject { ["text"] = _platform.ClipboardText() ?? "" };
            case "clipboard_set":
                _platform.SetClipboard(Arg(args, 0, "text"));
                return new JsonObject { ["set"] = true };

            case "shell":
                var command = Arg(args, 0, "command");
                if (Credentials.ContainsSecret(command)) throw new LinkException("Commands cannot contain passwords or codes.");
                var folder = ProjectMode.Folder ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!_platform.Confirm($"NOVA wants to run this command in {Path.GetFileName(folder)}:\n\n{LongMemory.Truncate(command, 800)}")) throw Denied();
                var (output, code) = _platform.RunShell(command, folder, TimeSpan.FromSeconds(120));
                return new JsonObject { ["exit_code"] = code, ["output"] = output.Length > 6000 ? output[..2500] + "\n…\n" + output[^3000..] : output };
            case "read_file":
            {
                var path = FilePath(Arg(args, 0, "path"));
                if (!File.Exists(path)) throw new LinkException($"No readable file at {path}.");
                var text = DocumentQA.Readable.Contains(Path.GetExtension(path).TrimStart('.').ToLowerInvariant()) || new FileInfo(path).Length < 5_000_000
                    ? DocumentQA.Text(path) : throw new LinkException("The file is larger than 5 MB.");
                return new JsonObject { ["path"] = path, ["characters"] = text.Length, ["text"] = LongMemory.Truncate(text, 20_000), ["truncated"] = text.Length > 20_000 };
            }
            case "write_file":
            {
                var path = FilePath(Arg(args, 0, "path"));
                var content = args.Count > 1 ? args[1] : "";
                var exists = File.Exists(path);
                if (!_platform.Confirm($"NOVA wants to {(exists ? "REPLACE" : "create")} this file:\n{path}\n\n{LongMemory.Truncate(content, 500)}")) throw Denied();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                FileSnapshots.Take(path);
                await File.WriteAllTextAsync(path, content, cancel);
                return new JsonObject { ["path"] = path, ["written"] = content.Length, ["replaced"] = exists };
            }
            case "edit_file":
            {
                var path = FilePath(Arg(args, 0, "path"));
                var old = Arg(args, 1, "old text");
                var replacement = args.Count > 2 ? args[2] : "";
                var text = File.Exists(path) ? await File.ReadAllTextAsync(path, cancel) : throw new LinkException($"No readable text file at {path}.");
                var count = Regex.Matches(text, Regex.Escape(old)).Count;
                if (count != 1) throw new LinkException(count == 0 ? "The old text was not found. Read the file and copy it exactly." : $"The old text appears {count} times. Include more surrounding text.");
                if (!_platform.Confirm($"NOVA wants to edit {Path.GetFileName(path)}:\n\n− {LongMemory.Truncate(old, 300)}\n+ {LongMemory.Truncate(replacement, 300)}")) throw Denied();
                FileSnapshots.Take(path);
                await File.WriteAllTextAsync(path, text.Replace(old, replacement), cancel);
                return new JsonObject { ["path"] = path, ["edited"] = true };
            }
            case "undo_edit":
                var last = FileSnapshots.Load().LastOrDefault() ?? throw new LinkException("There is no file change to undo.");
                if (!_platform.Confirm($"Undo NOVA’s last change to this file?\n{last.Original}")) throw Denied();
                return new JsonObject { ["restored"] = FileSnapshots.Undo() };
            case "list_dir":
            {
                var path = FilePath(args.Count > 0 ? args[0] : "~");
                var folders = Directory.GetDirectories(path).Select(Path.GetFileName).Where(n => n is not null && !n.StartsWith('.')).Order().ToList();
                var files = new DirectoryInfo(path).GetFiles().Where(f => !f.Name.StartsWith('.')).OrderByDescending(f => f.LastWriteTime).ToList();
                return new JsonObject
                {
                    ["path"] = path, ["folder_count"] = folders.Count, ["file_count"] = files.Count,
                    ["folders"] = new JsonArray(folders.Take(60).Select(f => (JsonNode)(f + "/")).ToArray()),
                    ["newest_files"] = new JsonArray(files.Take(40).Select(f => (JsonNode)$"{f.Name} ({f.Length / 1024} KB)").ToArray()),
                };
            }
            case "find_files":
            {
                var pattern = Arg(args, 0, "name");
                var root = FilePath(args.Count > 1 ? args[1] : "~");
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive, MaxRecursionDepth = 6 };
                var found = Directory.EnumerateFileSystemEntries(root, pattern.Contains('*') ? pattern : $"*{pattern}*", options)
                    .Where(p => !Blocked.Any(b => p.Contains(b, StringComparison.OrdinalIgnoreCase))).Take(50).ToList();
                return new JsonObject { ["count"] = found.Count, ["paths"] = new JsonArray(found.Select(p => (JsonNode)p).ToArray()) };
            }
            case "doc_search":
            {
                var path = FilePath(Arg(args, 0, "path"));
                var found = DocumentQA.Passages(DocumentQA.Files(path), string.Join(' ', args.Skip(1)), 4);
                if (found.Count == 0) throw new LinkException($"No readable text found at {path}.");
                return new JsonObject { ["passages"] = new JsonArray(found.Select(p => (JsonNode)$"{p.Source}: {LongMemory.Truncate(p.Text, 1400)}").ToArray()) };
            }
            case "project_info":
                return new JsonObject { ["project"] = ProjectMode.Folder is null ? "No project folder is set. The user can choose one in Settings → Everyday." : ProjectMode.Summary };

            case "remember":
                LongMemory.Remember(string.Join(' ', args));
                return new JsonObject { ["remembered"] = string.Join(' ', args) };
            case "recall":
                var hits = LongMemory.Search(string.Join(' ', args));
                return new JsonObject { ["count"] = hits.Count, ["items"] = new JsonArray(hits.Select(h => (JsonNode)h).ToArray()) };
            case "forget":
                return new JsonObject { ["removed"] = LongMemory.Forget(Arg(args, 0, "words")) };
            case "skill":
                var wanted = Arg(args, 0, "name");
                var skill = UserSkills.Find(wanted) ?? throw new LinkException($"No skill called “{wanted}”. Skills: {string.Join(", ", UserSkills.All().Select(s => s.Name))}");
                return new JsonObject { ["name"] = skill.Name, ["instructions"] = LongMemory.Truncate(skill.Body, 6000) };
            case "schedule":
            case "remind":
                var job = Schedules.Add(name == "remind" ? Schedules.JobKind.remind : Schedules.JobKind.task, Arg(args, 0, "text"), Arg(args, 1, "when"));
                return new JsonObject { ["id"] = job.Id, ["next"] = job.Next.ToString("g"), ["repeats"] = job.Every is not null };
            case "schedules":
                return new JsonObject { ["jobs"] = new JsonArray(Schedules.Load().Select(j => (JsonNode)$"{j.Id} · {j.Kind} · {j.Label} · next {j.Next:g} · {LongMemory.Truncate(j.Text, 80)}").ToArray()) };
            case "unschedule":
                return new JsonObject { ["removed"] = Schedules.Remove(Arg(args, 0, "id")) };
            case "now":
                return new JsonObject { ["date"] = DateTime.Now.ToString("D"), ["time"] = DateTime.Now.ToString("T"), ["timeZone"] = TimeZoneInfo.Local.Id };
            case "weather":
                return new JsonObject { ["weather"] = await Web.WeatherAsync(args.Count > 0 ? args[0] : AgentSettings.City, cancel) ?? "Could not get the weather. Set a city in Settings → Everyday." };

            case "system":
                var action = Arg(args, 0, "action").ToLowerInvariant();
                if (action == "lock" && !_platform.Confirm("Lock the screen now?")) throw Denied();
                return new JsonObject { ["result"] = _platform.SystemAction(action, args.Count > 1 ? args[1] : null) };
            case "say":
                _platform.Speak(Arg(args, 0, "text"));
                return new JsonObject { ["spoke"] = true };
            case "ask":
                var answer = _platform.Ask(Arg(args, 0, "question"));
                return answer is null ? new JsonObject { ["answered"] = false } : new JsonObject { ["answered"] = true, ["answer"] = answer };

            case "mcp_tools":
                var tools = McpHub.ListTools();
                return new JsonObject { ["tools"] = new JsonArray(tools.Select(t => (JsonNode)$"{t.Id}({t.Params}): {t.Description}").ToArray()) };
            case "mcp":
                return new JsonObject { ["result"] = LongMemory.Truncate(McpCall(args), 12_000) };
        }
        throw new LinkException($"Unknown tool “{name}”.");
    }

    /// <summary>Small models write MCP calls in different shapes: "calc.add" {json}, "calc" "add" {json}, or a=1 b=2.</summary>
    private string McpCall(IReadOnlyList<string> raw)
    {
        var parts = raw.ToList();
        if (parts.Count == 0) throw new LinkException("Missing argument: server.tool.");
        if (!parts[0].Contains('.') && parts.Count > 1 && Regex.IsMatch(parts[1], @"^[A-Za-z_][\w-]*$")) parts = [parts[0] + "." + parts[1], .. parts.Skip(2)];
        var id = parts[0].Trim();
        if (!id.Contains('.') || !McpHub.Servers().ContainsKey(id.Split('.')[0]))
        {
            var available = McpHub.ListTools().Where(t => t.Id != "error").Select(t => $"{t.Id}({t.Params})");
            throw new LinkException($"The first argument must be server.tool. Available: {string.Join(", ", available)}");
        }
        var rest = string.Join(' ', parts.Skip(1)).Trim();
        var arguments = new JsonObject();
        static JsonNode Value(string text) => double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var n)
            ? (n == Math.Round(n) ? JsonValue.Create((long)n) : JsonValue.Create(n))! : JsonValue.Create(text)!;
        if (rest.Length > 0)
        {
            try { arguments = JsonNode.Parse(rest) as JsonObject ?? arguments; }
            catch (JsonException)
            {
                foreach (Match pair in Regex.Matches(rest, @"([A-Za-z_]\w*)\s*[=:]\s*(""[^""]*""|'[^']*'|[^\s,]+)"))
                    arguments[pair.Groups[1].Value] = Value(pair.Groups[2].Value.Trim('"', '\''));
            }
            if (arguments.Count == 0 && McpHub.Parameters(id) is [var only]) arguments[only] = Value(rest);
            if (arguments.Count == 0) throw new LinkException($"Give the arguments as JSON. Parameters: {string.Join(", ", McpHub.Parameters(id) ?? [])}");
        }
        return McpHub.Call(id, arguments, _platform.Confirm);
    }

    private static LinkException Denied() => new("The user denied this action.");
}
