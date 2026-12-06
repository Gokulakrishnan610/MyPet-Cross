using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rova.Core.Agent;

/// <summary>Rova's own folder for what the agent keeps between requests. %APPDATA%\Rova on Windows.</summary>
public static class AgentHome
{
    public static string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Rova");
    public static string Ensure(string path) { Directory.CreateDirectory(path); return path; }
    public static string Path2(params string[] parts) => Path.Combine([Folder, .. parts]);
}

/// <summary>Choices shared by the settings screen and the agent.</summary>
public static class AgentSettings
{
    public static string ProjectFolder { get; set; } = "";
    public static string City { get; set; } = "";
    public static string NewsTopics { get; set; } = "technology, world";
    public static bool CopyResults { get; set; } = true;
    public static bool FastModel { get; set; } = true;
    public static int CleanupDays { get; set; } = 14;
}

/// <summary>Facts the user asked Rova to keep (MEMORY.md) and a daily log of finished requests. Local only.</summary>
public static class LongMemory
{
    public static string Folder => AgentHome.Path2("memory");
    public static string FactsFile => AgentHome.Path2("MEMORY.md");
    public static string LessonsFile => Path.Combine(Folder, "lessons.md");
    private static string Day(DateTime date) => Path.Combine(Folder, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".md");
    private static readonly object Gate = new();

    private static void Append(string line, string file)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.AppendAllText(file, line + "\n");
        }
    }

    public static void Remember(string fact)
    {
        if (Credentials.ContainsSecret(fact)) throw new LinkException("Rova does not store passwords, codes or card numbers.");
        var clean = Credentials.Redact(fact).Trim();
        if (clean.Length == 0) throw new LinkException("Nothing to remember.");
        Append("- " + Truncate(clean, 400), FactsFile);
    }

    public static int Forget(string text)
    {
        lock (Gate)
        {
            if (!File.Exists(FactsFile)) return 0;
            var lines = File.ReadAllLines(FactsFile);
            var kept = lines.Where(l => !l.Contains(text, StringComparison.OrdinalIgnoreCase)).ToArray();
            File.WriteAllLines(FactsFile, kept);
            return lines.Length - kept.Length;
        }
    }

    public static void Log(string request, string result)
    {
        var line = $"- {DateTime.Now:t} {Truncate(Credentials.Redact(request), 160)} → {Truncate(Credentials.Redact(result), 160)}".Replace('\n', ' ');
        try { Append(line, Day(DateTime.Now)); } catch { }
    }

    public static void Lesson(string text)
    {
        var clean = Credentials.Redact(text).Replace('\n', ' ').Trim();
        if (clean.Length <= 8 || Credentials.ContainsSecret(text)) return;
        var existing = File.Exists(LessonsFile) ? File.ReadAllText(LessonsFile) : "";
        if (!existing.Contains(clean, StringComparison.OrdinalIgnoreCase)) Append("- " + Truncate(clean, 200), LessonsFile);
    }

    public static string Facts => File.Exists(FactsFile) ? File.ReadAllText(FactsFile) : "";

    /// <summary>Saved facts, today's and yesterday's log, and recent lessons, for the start of a request.</summary>
    public static string Digest(int limit = 1400)
    {
        var parts = new List<string>();
        var saved = Facts.Trim();
        if (saved.Length > 0) parts.Add("Saved facts about the user:\n" + Tail(saved, limit * 2 / 3));
        var recent = string.Concat(new[] { Day(DateTime.Now.AddDays(-1)), Day(DateTime.Now) }.Where(File.Exists).Select(File.ReadAllText)).Trim();
        if (recent.Length > 0) parts.Add("Recent requests:\n" + Tail(recent, limit / 3));
        if (File.Exists(LessonsFile)) parts.Add("Lessons from earlier tasks:\n" + Tail(File.ReadAllText(LessonsFile), 400));
        return string.Join("\n", parts);
    }

    public static List<string> Search(string query)
    {
        var words = query.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var files = new[] { FactsFile }.Concat(Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.md").OrderDescending() : []);
        var hits = new List<string>();
        foreach (var file in files.Where(File.Exists))
            foreach (var line in File.ReadLines(file))
                if (words.All(w => line.Contains(w, StringComparison.OrdinalIgnoreCase)) && line.Trim().Length > 0)
                {
                    hits.Add(Path.GetFileNameWithoutExtension(file) + ": " + line);
                    if (hits.Count >= 30) return hits;
                }
        return hits;
    }

    public static string Truncate(string text, int max) => text.Length > max ? text[..max] : text;
    private static string Tail(string text, int max) => text.Length > max ? text[^max..] : text;
}

/// <summary>User-written skills: a folder per skill with a SKILL.md whose front matter has name and description.</summary>
public static class UserSkills
{
    public sealed record Item(string Name, string Description, string Body);
    public static string Folder => AgentHome.Path2("skills");

    public static List<Item> All()
    {
        if (!Directory.Exists(Folder)) return [];
        return Directory.GetDirectories(Folder)
            .Select(d => Path.Combine(d, "SKILL.md")).Where(File.Exists)
            .Select(f => Parse(File.ReadAllText(f), Path.GetFileName(Path.GetDirectoryName(f)!)))
            .OrderBy(s => s.Name).ToList();
    }

    public static Item Parse(string text, string fallbackName)
    {
        string name = fallbackName, description = "", body = text;
        var m = Regex.Match(text, @"^---\s*\n(.*?)\n---\s*\n?(.*)$", RegexOptions.Singleline);
        if (m.Success)
        {
            foreach (var line in m.Groups[1].Value.Split('\n'))
            {
                var pair = line.Split(':', 2);
                if (pair.Length != 2) continue;
                var value = pair[1].Trim().Trim('"', '\'');
                if (pair[0].Trim() == "name") name = value;
                if (pair[0].Trim() == "description") description = value;
            }
            body = m.Groups[2].Value.Trim();
        }
        return new Item(name, description, body);
    }

    public static Item? Find(string name) =>
        All().FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? All().FirstOrDefault(s => s.Name.Contains(name, StringComparison.OrdinalIgnoreCase));

    public static string Catalog()
    {
        var skills = All();
        return skills.Count == 0 ? "" : "User skills (load one with skill \"name\"):\n" + string.Join("\n", skills.Take(20).Select(s => $"  {s.Name}: {s.Description}"));
    }

    private static HashSet<string> Words(string text) =>
        Regex.Split(text.ToLowerInvariant(), @"[^\p{L}\p{N}]+").Where(w => w.Length > 3).ToHashSet();

    public static List<Item> Matching(string request)
    {
        var words = Words(request);
        return All().Where(s => Words(s.Name + " " + s.Description).Intersect(words).Count() >= 2
                                || request.Contains(s.Name, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static string SaveFrom(string? rawName, string request, IEnumerable<string> steps)
    {
        var name = Regex.Replace((string.IsNullOrWhiteSpace(rawName) ? UsagePatterns.Key(request) : rawName).ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (name.Length > 40) name = name[..40].Trim('-');
        if (name.Length == 0) throw new LinkException("Give the skill a name, for example “save that as a skill called price-check”.");
        var folder = AgentHome.Ensure(Path.Combine(Folder, name));
        var body = $"---\nname: {name}\ndescription: {LongMemory.Truncate(Credentials.Redact(request).Replace('\n', ' '), 160)}\n---\n" +
                   $"Do what the user asked in this request: {Credentials.Redact(request)}\nSteps that worked before:\n" +
                   string.Join("\n", steps.Select((s, i) => $"{i + 1}. {s}"));
        File.WriteAllText(Path.Combine(folder, "SKILL.md"), body);
        return name;
    }
}

/// <summary>Counts repeated requests so Rova can offer to keep one as a skill.</summary>
public static class UsagePatterns
{
    private static string FilePath => Path.Combine(LongMemory.Folder, "patterns.json");

    public static string Key(string request)
    {
        var text = Regex.Replace(request.ToLowerInvariant(), "[0-9]+", "#");
        text = Regex.Replace(text, "[^a-z# ]", " ");
        return string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 2).Take(8));
    }

    public static int Record(string request)
    {
        var key = Key(request);
        if (key.Length <= 8) return 0;
        Dictionary<string, int> counts;
        try { counts = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(FilePath)) ?? []; } catch { counts = []; }
        counts[key] = counts.GetValueOrDefault(key) + 1;
        AgentHome.Ensure(LongMemory.Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(counts));
        return counts[key];
    }
}

/// <summary>The plan and progress of the request in flight, so it can continue after Rova closes.</summary>
public sealed class RunState
{
    public string Prompt { get; set; } = "";
    public List<PlanStep> Steps { get; set; } = [];
    public Dictionary<int, string> Finished { get; set; } = [];
    public List<string> Sections { get; set; } = [];
    public List<string> Earlier { get; set; } = [];

    public static string FilePath => AgentHome.Path2("agent", "unfinished.json");
    public static RunState? Load() { try { return JsonSerializer.Deserialize<RunState>(File.ReadAllText(FilePath)); } catch { return null; } }
    public void Save() { try { AgentHome.Ensure(Path.GetDirectoryName(FilePath)!); File.WriteAllText(FilePath, JsonSerializer.Serialize(this)); } catch { } }
    public static void Clear() { try { File.Delete(FilePath); } catch { } }
}

/// <summary>Copies a file before Rova changes it, so the change can be undone.</summary>
public static class FileSnapshots
{
    public sealed record Entry(string Original, string? Copy, DateTime Time);
    private static string Folder => AgentHome.Path2("snapshots");
    private static string Index => Path.Combine(Folder, "index.json");

    public static List<Entry> Load() { try { return JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(Index)) ?? []; } catch { return []; } }

    public static void Take(string path)
    {
        AgentHome.Ensure(Folder);
        string? copy = null;
        if (File.Exists(path))
        {
            copy = Path.Combine(Folder, $"{DateTime.Now.Ticks}-{Path.GetFileName(path)}");
            File.Copy(path, copy, overwrite: true);
        }
        var entries = Load();
        entries.Add(new Entry(path, copy, DateTime.Now));
        foreach (var old in entries.Take(Math.Max(0, entries.Count - 50))) if (old.Copy is not null) try { File.Delete(old.Copy); } catch { }
        File.WriteAllText(Index, JsonSerializer.Serialize(entries.TakeLast(50).ToList()));
    }

    public static string Undo()
    {
        var entries = Load();
        if (entries.Count == 0) throw new LinkException("There is no file change to undo.");
        var last = entries[^1];
        if (last.Copy is not null) File.Copy(last.Copy, last.Original, overwrite: true);
        else if (File.Exists(last.Original)) File.Delete(last.Original);
        entries.RemoveAt(entries.Count - 1);
        File.WriteAllText(Index, JsonSerializer.Serialize(entries));
        return last.Original;
    }
}
