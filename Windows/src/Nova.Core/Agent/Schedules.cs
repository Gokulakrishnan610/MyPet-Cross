using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Nova.Core.Agent;

/// <summary>Reminders and requests that run later or repeatedly. The app checks for due jobs every few seconds.</summary>
public static class Schedules
{
    [JsonConverter(typeof(JsonStringEnumConverter<JobKind>))]
    public enum JobKind { remind, task, watch }

    public sealed class Job
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
        public JobKind Kind { get; set; }
        public string Text { get; set; } = "";
        public DateTime Next { get; set; }
        public double? Every { get; set; }
        public string Label { get; set; } = "";
        public Watchers.Target? Watch { get; set; }
    }

    private static readonly object Gate = new();
    public static string FilePath => AgentHome.Path2("schedules.json");

    public static List<Job> Load()
    {
        try { return JsonSerializer.Deserialize<List<Job>>(File.ReadAllText(FilePath)) ?? []; } catch { return []; }
    }

    private static void Save(List<Job> jobs)
    {
        AgentHome.Ensure(AgentHome.Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(jobs, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static Job Add(JobKind kind, string text, string when, Watchers.Target? watch = null)
    {
        var parsed = Parse(when) ?? throw new LinkException("Say when, e.g. “in 10 minutes”, “at 18:30”, “tomorrow at 9am”, “on friday at 3pm”, “every 2 hours” or “every day at 8:00”.");
        if (Credentials.ContainsSecret(text)) throw new LinkException("Scheduled jobs cannot contain passwords or codes.");
        var job = new Job { Kind = kind, Text = LongMemory.Truncate(text, 1000), Next = parsed.Next, Every = parsed.Every, Label = parsed.Label, Watch = watch };
        lock (Gate)
        {
            var jobs = Load();
            if (jobs.Count >= 50) throw new LinkException("There are already 50 scheduled jobs. Remove some first.");
            jobs.Add(job);
            Save(jobs);
        }
        return job;
    }

    public static bool Remove(string id)
    {
        lock (Gate)
        {
            var jobs = Load();
            var removed = jobs.RemoveAll(j => j.Id == id || (id.Length > 3 && j.Text.Contains(id, StringComparison.OrdinalIgnoreCase)));
            Save(jobs);
            return removed > 0;
        }
    }

    public static void Update(Job job)
    {
        lock (Gate)
        {
            var jobs = Load();
            var existing = jobs.FirstOrDefault(j => j.Id == job.Id);
            if (existing is null) return;
            existing.Watch = job.Watch;
            Save(jobs);
        }
    }

    /// <summary>Returns jobs that are due and moves repeating ones to their next time.</summary>
    public static List<Job> TakeDue(DateTime? at = null)
    {
        var now = at ?? DateTime.Now;
        lock (Gate)
        {
            var jobs = Load();
            var due = jobs.Where(j => j.Next <= now).ToList();
            if (due.Count == 0) return due;
            var kept = new List<Job>();
            foreach (var job in jobs)
            {
                if (job.Next > now) { kept.Add(job); continue; }
                if (job.Every is not { } every || every < 60) continue;
                var next = job.Next;
                while (next <= now) next = next.AddSeconds(every);
                job.Next = next;
                kept.Add(job);
            }
            Save(kept);
            return due;
        }
    }

    public sealed record When(DateTime Next, double? Every, string Label);

    /// <summary>Understands "in 10 minutes", "at 6:30 pm", "tomorrow at 9am", "on friday at 3pm", "every 2 hours", "every day at 8:00", "daily 7am", "hourly".</summary>
    public static When? Parse(string raw, DateTime? at = null)
    {
        var now = at ?? DateTime.Now;
        var text = raw.ToLowerInvariant().Trim();
        Match m;

        static double Seconds(double n, string unit) => unit[0] switch
        {
            's' => n, 'h' => n * 3600, 'd' => n * 86400, 'w' => n * 604800, _ => n * 60,
        };
        static (int Hour, int Minute)? Clock(string value)
        {
            var c = Regex.Match(value, @"(\d{1,2})(?:[:.](\d{2}))?\s*(am|pm)?");
            if (!c.Success) return null;
            var hour = int.Parse(c.Groups[1].Value);
            var minute = c.Groups[2].Success ? int.Parse(c.Groups[2].Value) : 0;
            if (c.Groups[3].Value == "pm" && hour < 12) hour += 12;
            if (c.Groups[3].Value == "am" && hour == 12) hour = 0;
            return hour is >= 0 and <= 23 && minute is >= 0 and <= 59 ? (hour, minute) : null;
        }
        DateTime Upcoming((int Hour, int Minute) time, int addDays = 0)
        {
            var date = now.Date.AddDays(addDays).AddHours(time.Hour).AddMinutes(time.Minute);
            return addDays == 0 && date <= now ? date.AddDays(1) : date;
        }

        if ((m = Regex.Match(text, @"^in\s+(\d+(?:\.\d+)?)\s*(sec|second|min|minute|hour|hr|day|week)s?$")).Success)
        {
            var s = Seconds(double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), m.Groups[2].Value);
            return s is >= 1 and <= 60 * 86400 ? new When(now.AddSeconds(s), null, raw) : null;
        }
        if (text == "hourly") return new When(now.AddHours(1), 3600, "every hour");
        if ((m = Regex.Match(text, @"^every\s+(?:day|morning|evening)\s*(?:at\s+)?(.+)$|^daily\s*(?:at\s+)?(.+)$")).Success)
        {
            var clock = Clock(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
            return clock is { } c ? new When(Upcoming(c), 86400, raw) : null;
        }
        if ((m = Regex.Match(text, @"^every\s+(\d+)?\s*(min|minute|hour|hr|day|week)s?$")).Success)
        {
            var s = Seconds(m.Groups[1].Success ? double.Parse(m.Groups[1].Value) : 1, m.Groups[2].Value);
            return s >= 60 ? new When(now.AddSeconds(s), s, raw) : null;
        }
        if ((m = Regex.Match(text, @"^tomorrow\s*(?:at\s+)?(.*)$")).Success)
            return new When(Upcoming(Clock(m.Groups[1].Value) ?? (9, 0), 1), null, raw);
        string[] days = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];
        if ((m = Regex.Match(text, @"^(?:on\s+|next\s+)?(sunday|monday|tuesday|wednesday|thursday|friday|saturday)\s*(?:at\s+)?(.*)$")).Success)
        {
            var time = Clock(m.Groups[2].Value) ?? (9, 0);
            var ahead = (Array.IndexOf(days, m.Groups[1].Value) - (int)now.DayOfWeek + 7) % 7;
            var date = now.Date.AddDays(ahead).AddHours(time.Hour).AddMinutes(time.Minute);
            if (date <= now) date = date.AddDays(7);
            return new When(date, null, raw);
        }
        if ((m = Regex.Match(text, @"^(?:at|today at)?\s*(\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)?)$")).Success && Clock(m.Groups[1].Value) is { } at2)
            return new When(Upcoming(at2), null, raw);
        return null;
    }
}
