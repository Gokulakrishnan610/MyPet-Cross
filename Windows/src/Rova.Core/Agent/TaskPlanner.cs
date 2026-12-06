using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Rova.Core.Agent;

/// <summary>
/// Splits a request into ordered steps. Rules handle common requests instantly (no model call);
/// the local model plans complex requests. Mirrors Mac Rova's planner so all platforms behave alike.
/// </summary>
public static class TaskPlanner
{
    public enum PlanMode { Quick, Extended }

    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static bool Has(string text, string pattern) => Regex.IsMatch(text, pattern, I);

    public static PlanMode DetectMode(string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (Split(text).Count >= 3) return PlanMode.Extended;
        if (Has(text, @"\b(research|analy[sz]e|compar[ei]|investigate|detailed|thorough|report|summariz|design|build|create a.*project|architecture|plan|step.by.step|3d|model|blender|cad|civil)\b"))
            return PlanMode.Extended;
        return words > 30 ? PlanMode.Extended : PlanMode.Quick;
    }

    public static async Task<List<PlanStep>> PlanAsync(string request, string? model, LocalModels? models, CancellationToken cancel = default)
    {
        var text = Credentials.Redact(request).Trim();
        var mode = DetectMode(text);
        var parts = Split(text);
        var ruled = parts.Select(Classify).ToList();
        if (UserSkills.Matching(text).FirstOrDefault() is { } skill
            && ruled.All(r => r is null || r.Skill is Skill.computer or Skill.chat or Skill.webAnswer or Skill.google))
            return [new PlanStep(Skill.computer, $"{text}\nFollow these steps from the user's skill “{skill.Name}”:\n{Truncate(skill.Body, 3000)}")];
        if (mode == PlanMode.Quick)
        {
            if (ruled.All(r => r is not null)) return ruled!;
            if (parts.Count == 1) return [ruled[0] ?? Fallback(parts[0])];
        }
        if (ruled.All(r => r is not null)) return ruled!;
        if (model is not null && models is not null)
        {
            var planned = await ModelPlanAsync(text, model, models, mode == PlanMode.Extended, cancel);
            if (planned is { Count: > 0 }) return planned;
        }
        return parts.Select((p, i) => ruled[i] ?? Fallback(p)).ToList();
    }

    // ---- Splitting ----

    private const string Verbs = "play|search|find|look up|open|launch|check|tell|show|get|set|start|write|compare|go to|navigate|create|send|price|research|google|summari[sz]e|explain|make|add|read|type|click";

    public static List<string> Split(string text)
    {
        var working = text;
        string[] separators =
        [
            @"\s*;\s*", @",?\s+and then\s+", @",?\s+after that,?\s+", @",?\s+then\s+",
            @"\.\s+(?:next|then|also),?\s+", $@",?\s+and\s+(?=(?:{Verbs})\b)", $@"\.\s+(?=(?:{Verbs})\b)",
        ];
        foreach (var pattern in separators) working = Regex.Replace(working, pattern, "\u001E", I);
        var parts = working.Split('\u001E').Select(p => p.Trim().Trim('.', ',', ' ')).Where(p => p.Length > 0).ToList();
        return (parts.Count == 0 ? [text] : parts).Take(8).ToList();
    }

    // ---- Rules ----

    private const string When = @"(in\s+\d+(?:\.\d+)?\s*(?:sec|second|min|minute|hour|hr|day|week)s?|at\s+\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)?|tomorrow(?:\s+(?:at\s+)?\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)?)?|(?:every\s*day|daily)\s+(?:at\s+)?\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)?|every\s+(?:\d+\s*)?(?:min|minute|hour|hr|day|week)s?|hourly|(?:on\s+)?(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday)(?:\s+(?:at\s+)?\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)?)?)";
    private const string Repeat = @"((?:every\s*day|daily)\s+(?:at\s+)?\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)?|every\s+(?:\d+\s*)?(?:min|minute|hour|hr|day|week)s?|hourly)";

    public static PlanStep? Classify(string raw)
    {
        var text = raw.Trim();
        foreach (var lead in new[] { @"^(?:then|and|also|next|after that),?\s+", @"^(?:hey |hi |ok )?rova,?\s*", @"^(?:please|can you|could you|would you|kindly)\s+",
            // Speech often adds a filler before the command: "a open chrome", "um, play believer".
            @"^(?:a|uh|um|umm|ah|er|so|okay|ok|now),?\s+(?=(?:" + Verbs + @")\b)" })
            text = Regex.Replace(text, lead, "", I);
        text = Regex.Replace(text, @"\s*(?:please|for me)\s*[.!?]*$", "", I);
        var lower = text.ToLowerInvariant();
        if (text.Length == 0) return null;
        Match m;

        // Memory, reminders, schedules and computer controls
        if ((m = Regex.Match(text, @"^remember\s+(?:that\s+)?(.{3,})$", I)).Success) return new(Skill.remember, m.Groups[1].Value);
        if ((m = Regex.Match(text, $@"^remind me\s+(?:to\s+|about\s+)?(.+?)\s+{When}$", I)).Success)
            return new(Skill.reminder, m.Groups[1].Value, When: m.Groups[2].Value);
        if ((m = Regex.Match(text, $@"^remind me\s+{When}\s+(?:to\s+|about\s+)?(.+)$", I)).Success)
            return new(Skill.reminder, m.Groups[2].Value, When: m.Groups[1].Value);
        if ((m = Regex.Match(text, $@"^{Repeat},?\s+(.{{4,}})$", I)).Success)
            return new(Skill.schedule, m.Groups[2].Value, When: m.Groups[1].Value);
        if ((m = Regex.Match(text, $@"^(.{{4,}}?)\s+{Repeat}$", I)).Success)
            return new(Skill.schedule, m.Groups[1].Value, When: m.Groups[2].Value);
        if ((m = Regex.Match(lower, @"^(?:set\s+(?:the\s+)?)?volume\s+(?:to\s+)?(\d{1,3})\s*%?$")).Success) return new(Skill.system, "volume " + m.Groups[1].Value);
        if (Has(lower, @"^(mute|unmute)(\s+(the\s+)?(computer|pc|sound|volume|audio))?$")) return new(Skill.system, lower.StartsWith("un") ? "unmute" : "mute");
        if (Has(lower, @"^(turn on|enable|switch to|use)\s+dark\s+mode$|^dark mode( on)?$")) return new(Skill.system, "dark");
        if (Has(lower, @"^(turn off dark mode|(turn on|enable|switch to|use)\s+light\s+mode|light mode( on)?)$")) return new(Skill.system, "light");
        if (Has(lower, @"^(what'?s|what is|show|check)?\s*(my\s+|the\s+)?battery(\s+(level|status|percentage))?\??$")) return new(Skill.system, "battery");
        if (Has(lower, @"^(what('?s| is)\s+the\s+(time|date|day)|what\s+time\s+is\s+it|what\s+day\s+is\s+(it|today)|(what('?s| is)\s+)?today'?s\s+date|current\s+(time|date))\b")
            && !Has(lower, @"\b(in|at)\s+[a-z]+\s*(\?|$)|\bnews\b")) return new(Skill.system, "now");
        if (Has(lower, @"^lock\s+(the\s+|my\s+)?(screen|computer|pc|laptop)$")) return new(Skill.system, "lock");

        // Everyday helpers
        if (Has(lower, @"^(give me (my|the|a) |show (me )?(my|the) |start (my|the) )?(morning|daily) (briefing|brief|summary)$|^brief me$|^what'?s my day( look like)?\??$|^(good morning|kaalai vanakkam)( rova)?$"))
            return new(Skill.briefing, "today");
        if (Has(lower, @"^(what'?s|what is|show|read|check|tell me)?\s*(on )?(my |the )?(calendar|schedule|events|meetings|agenda)( for| on)?( today| tomorrow)?\??$|^(do i have|any) (meetings|events)( today| tomorrow)?\??$")
            && Has(lower, "calendar|meeting|event|agenda|schedule"))
            return new(Skill.calendar, lower.Contains("tomorrow") ? "tomorrow" : "today");
        if ((m = Regex.Match(text, @"^(?:add|create|put|schedule|book)\s+(?:an?\s+)?(?:event|meeting|appointment|call)?\s*(?:called|named|titled|for|:)?\s*[“""']?(.+?)[”""']?\s+((?:on\s+|next\s+)?(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday)\b.*|tomorrow\b.*|at\s+\d.*|today at\s+\d.*|in\s+\d+\s*(?:minute|min|hour|hr|day)s?)$", I)).Success
            && Has(lower, @"\b(event|meeting|appointment|calendar|call)\b"))
        {
            string Clean(string s) => Regex.Replace(s, @"\s+(?:to|in|on)\s+(?:my\s+)?calendar$", "", I);
            return new(Skill.calendarAdd, Clean(m.Groups[1].Value), When: Clean(m.Groups[2].Value));
        }
        if (Watchers.Parse(text) is not null) return new(Skill.watch, text);
        if (Has(lower, @"^(give me |show (me )?)?(my |a |the )?(weekly|week'?s) (summary|report|recap)$|^what did (you|rova|we) do this week\??$|^weekly summary$"))
            return new(Skill.weekly, "7");
        if (Has(lower, @"^undo (the |my )?(last )?(clean[- ]?up|tidy|sort)")) return new(Skill.undoCleanup, "");
        if ((m = Regex.Match(lower, @"^(?:clean[- ]?up|tidy( up)?|organi[sz]e|sort)\s+(?:my\s+|the\s+)?(downloads|desktop|documents)(?:\s+folder)?$")).Success)
        {
            var name = m.Groups[2].Value;
            var folder = name switch
            {
                "desktop" => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                "documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                _ => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            };
            return new(Skill.cleanup, folder);
        }
        if ((m = Regex.Match(lower, @"^(translate|summari[sz]e|fix|explain|reply to|rewrite|improve|proofread|shorten)\s+(?:this|that|it|the clipboard|my clipboard|what i(?:'ve)? copied|the copied (?:text|code))(?:\s+(?:code|text|email))?(?:\s+(?:to|into|in)\s+(\w+))?$")).Success)
            return new(Skill.clipboard, m.Groups[1].Value + (m.Groups[2].Success ? " to " + m.Groups[2].Value : ""));
        if (Has(lower, @"^(what'?s|what is) (on )?(my|the|this) (screen|window)\??$|^(explain|read|help me with) (this|the|my) (screen|window|error)( on (my|the) screen)?$|^what does this error mean\??$|^(look at|check) my screen$"))
            return new(Skill.screen, text);
        if ((m = Regex.Match(text, @"^(?:ask|read|summari[sz]e|search|in|from|using)\s+(?:the\s+)?(?:file|pdf|document|doc|folder)?\s*((?:~|/|[A-Za-z]:\\)[^\s]+)\s*[,:]?\s*(.*)$", I)).Success)
        {
            var question = m.Groups[2].Value.Trim();
            return new(Skill.document, question.Length == 0 ? "Summarise the key points." : question, Store: m.Groups[1].Value);
        }
        if ((m = Regex.Match(lower, @"^(?:save|keep|remember)\s+(?:that|this|the last (?:request|task))\s+as\s+a\s+skill(?:\s+(?:called|named)\s+(.+))?$")).Success)
            return new(Skill.saveSkill, m.Groups[1].Success ? m.Groups[1].Value : "");
        if (Has(lower, @"^(resume|continue|finish)( the| my)?( last| unfinished)?( task| request)?$")) return new(Skill.resume, "");
        if (ProjectMode.Folder is not null
            && Has(lower, @"^(run|fix|explain|check)\s+(the\s+)?(tests?|build|failing tests?|errors?|lint)\b|\b(in|of) (my|the|this) (project|repo|repository|codebase)\b"))
            return new(Skill.computer, text + "\nWork in the current project folder. Use project_info first, then read_file, shell and edit_file as needed.");

        // YouTube, including Tamil-English such as "youtube la believer song podu"
        if ((m = Regex.Match(text, @"^(?:you\s*tube\s+(?:la|le|il|lla)\s+)?(.+?)\s+(?:song\s+|video\s+|paatu\s+|paattu\s+)?(?:podu|poadu|play pannu|paadu|kelu)$", I)).Success)
            return new(Skill.youtube, m.Groups[1].Value);
        if ((m = Regex.Match(text, @"^play\s+(?:the\s+)?(?:song\s+|video\s+)?(.+?)(?:\s+(?:song|video))?(?:\s+(?:on|in|from|using)\s+(?:you\s*tube|yt))?$", I)).Success)
            return new(Skill.youtube, m.Groups[1].Value);
        if ((m = Regex.Match(text, @"^(?:search|find|look up|open)\s+(?:for\s+)?(.+?)\s+(?:on|in)\s+you\s*tube$", I)).Success)
            return new(Skill.youtube, m.Groups[1].Value);

        // Shopping prices
        var store = StoreName(lower);
        var mentionsPrice = Has(lower, @"\b(price|prices|rate|rates|cost|costs|how much|cheapest|deal|deals|vilai|evlo|evvalavu)\b");
        if (mentionsPrice && (store is not null || Has(lower, @"\b(online|buy|shop|store)\b")))
        {
            var product = ProductName(text);
            if (product.Length > 0) return new(Skill.shop, product, Store: store);
        }

        // Coding
        if (Has(lower, @"\b(write|create|generate|fix|debug|refactor|explain|review|convert|optimi[sz]e)\b")
            && Has(lower, @"\b(code|function|script|program|class|method|regex|sql|query|bug|algorithm|python|swift|swiftui|javascript|typescript|java|kotlin|rust|golang|c\+\+|c#|html|css|react|api|json|bash|shell|powershell)\b"))
            return new(Skill.coding, text);

        // Web addresses and apps
        if ((m = Regex.Match(text, @"\bhttps?://[^\s]+", I)).Success && Has(lower, @"^(open|go to|visit|launch|show)\b")) return new(Skill.openURL, m.Value);
        if ((m = Regex.Match(text, @"^(?:open|launch|start|go to|visit)\s+(?:the\s+)?(.+?)(?:\s+(?:app|application|website|site))?$", I)).Success)
        {
            // "open youtube in the chrome": the site opens in the browser anyway.
            var target = Regex.Replace(m.Groups[1].Value, @"\s+(?:in|on|using|with)\s+(?:the\s+|a\s+|my\s+)?(?:google\s+)?(?:chrome|edge|browser|web browser)$", "", I).Trim();
            if (KnownSite(target) is { } site) return new(Skill.openURL, site);
            if (Regex.IsMatch(target, @"^[a-z0-9-]+(\.[a-z0-9-]+)+(/\S*)?$", I)) return new(Skill.openURL, "https://" + target);
            if (target.Split(' ').Length <= 3 && !target.Any(c => c is '?' or ',')) return new(Skill.openApp, target);
        }

        // Timer
        if ((m = Regex.Match(lower, @"(?:set|start)\s+(?:a\s+)?timer\s+for\s+([0-9]{1,4})\s*(second|sec|minute|min|hour|hr)s?")).Success)
            return new(Skill.timer, $"{m.Groups[1].Value} {m.Groups[2].Value}");

        // Web: open results, or research an answer
        if ((m = Regex.Match(text, @"^(?:search|google)\s+(?:for\s+)?(.+?)(?:\s+(?:on|in|using)\s+(?:google|chrome|edge))?$", I)).Success && !Has(lower, @"\b(latest|news)\b"))
            return new(Skill.google, m.Groups[1].Value);
        if (Has(lower, @"^(look up|research|find out|find information|check online)\b|\b(latest|news|today'?s?|this week|right now|current(ly)?|online|on the (web|internet))\b"))
            return new(Skill.webAnswer, Regex.Replace(text, @"^(look up|research|find out(?: about)?|find information (?:about|on)|check online(?: for)?)\s+", "", I));

        // Things done on the computer itself
        if (Has(lower, @"^(click|type|fill|press|scroll|select|send|reply|forward|create|add|delete|move|close|minimi[sz]e|copy|paste|download|upload|sign in|log in|turn (on|off)|enable|disable|drag|rename|save|print|compose|draft|schedule|book)\b")
            || Has(lower, @"\b(in|on|using) (notepad|explorer|file explorer|outlook|mail|edge|chrome|whatsapp|teams|calculator|settings|word|excel|powerpoint|photos|terminal|vs ?code|visual studio)\b"))
            return new(Skill.computer, text);

        // Questions and writing that need no action
        if (text.EndsWith('?') || Has(lower, @"^(what|who|why|how|when|where|which|is|are|can|does|do|should|tell me|explain|summari[sz]e|translate|define|describe|compare|give me|suggest|write (a|an|me)|help me)\b"))
            return new(Skill.chat, text);
        return null;
    }

    private static PlanStep Fallback(string text) =>
        Has(text, @"\b(click|open|go to|type|fill|send|scroll|create|add|move|in chrome|in edge|on the screen)\b")
            ? new(Skill.computer, text) : new(Skill.chat, text);

    public static string? StoreName(string lower)
    {
        if (Has(lower, @"\b(compare|everywhere|all stores|both)\b")) return "compare";
        if (lower.Contains("flipkart")) return "flipkart.com";
        if (Has(lower, @"amazon\.com\b|amazon us\b")) return "amazon.com";
        if (Has(lower, @"amazon\.co\.uk|amazon uk")) return "amazon.co.uk";
        return lower.Contains("amazon") ? DefaultAmazon : null;
    }

    public static string DefaultAmazon => RegionInfo.CurrentRegion.TwoLetterISORegionName switch
    {
        "IN" => "amazon.in",
        "GB" => "amazon.co.uk",
        _ => "amazon.com",
    };

    public static string ProductName(string text)
    {
        var product = " " + text + " ";
        product = Regex.Replace(product, @"\b(tell me|show me|show|find|get|check|what('?s| is| are)|how much (is|are|does|do)|does|do|cost|costs|the|current|today'?s?|latest|price|prices|rate|rates|of|for|on|in|at|from|amazon(\.in|\.com|\.co\.uk)?|flipkart|online|store|stores|compare|everywhere|all|both|cheapest|deal|deals|buy|shop|me|please|search|look up|and|la|le|il|lla|sollu|sol|paaru|paru|enna|evlo|evvalavu|vilai|kaatu|venum|thedu|podu|pannu)\b", " ", I);
        product = Regex.Replace(product, @"[?!.,]", " ");
        return string.Join(' ', product.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public static string? KnownSite(string name) => name.ToLowerInvariant() switch
    {
        "youtube" => "https://www.youtube.com", "gmail" => "https://mail.google.com", "amazon" => $"https://www.{DefaultAmazon}",
        "flipkart" => "https://www.flipkart.com", "google" => "https://www.google.com", "github" => "https://github.com",
        "chatgpt" => "https://chatgpt.com", "whatsapp web" => "https://web.whatsapp.com", "netflix" => "https://www.netflix.com",
        "linkedin" => "https://www.linkedin.com", "instagram" => "https://www.instagram.com", "twitter" or "x" => "https://x.com",
        "reddit" => "https://www.reddit.com", "stackoverflow" or "stack overflow" => "https://stackoverflow.com",
        "spotify" => "https://open.spotify.com", "wikipedia" => "https://en.wikipedia.org", "notion" => "https://www.notion.so",
        "figma" => "https://www.figma.com", "canva" => "https://www.canva.com", "drive" => "https://drive.google.com",
        "docs" => "https://docs.google.com", "sheets" => "https://sheets.google.com", "slides" => "https://slides.google.com",
        "maps" => "https://maps.google.com", "calendar" => "https://calendar.google.com", "claude" => "https://claude.ai",
        "perplexity" => "https://www.perplexity.ai", _ => null,
    };

    // ---- Model planning ----

    private sealed record ModelPlan(List<ModelStep> Steps);
    private sealed record ModelStep(string Skill, string Input, string? Store, string? When);

    private static async Task<List<PlanStep>?> ModelPlanAsync(string request, string model, LocalModels models, bool extended, CancellationToken cancel)
    {
        var skills = new JsonArray(Enum.GetNames<Skill>().Select(n => (JsonNode)JsonValue.Create(n)!).ToArray());
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["steps"] = new JsonObject
                {
                    ["type"] = "array", ["maxItems"] = extended ? 10 : 6,
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["skill"] = new JsonObject { ["type"] = "string", ["enum"] = skills },
                            ["input"] = new JsonObject { ["type"] = "string" },
                            ["store"] = new JsonObject { ["type"] = "string" },
                            ["when"] = new JsonObject { ["type"] = "string" },
                        },
                        ["required"] = new JsonArray("skill", "input"),
                    },
                },
            },
            ["required"] = new JsonArray("steps"),
        };
        var instructions = $"""
            You turn a user's request into ordered steps for Rova, a computer assistant. {(extended ? "Break complex tasks into 3-8 clear sub-tasks." : "One step per separate task.")} Return JSON only.
            Skills:
            youtube: play a song or video. input = the name.   shop: product prices. input = product only. store = amazon.in, amazon.com, flipkart.com or compare.
            webAnswer: facts that need the internet (news, schedules, recent events). input = a short search query.
            google: open search results in the browser.   openApp: open an app. input = app name.   openURL: input = the full https URL.
            timer: input like "5 minute".   coding: write, fix or explain code.   chat: answer from knowledge or write something.
            remember: save a fact.   reminder: input = what, when = "in 10 minutes" or "at 18:30".   schedule: run later or repeatedly, when = "every day at 8:00".
            system: computer controls. input = "volume 40", "mute", "dark", "light", "battery" or "lock".   briefing: input "today".
            computer: anything that needs clicking, typing, reading apps or websites, files or terminal commands. input = a clear instruction.
            Keep the user's order. Copy names and numbers exactly. Never include passwords or codes.
            Example: "play believer and tell me the price of airpods pro on amazon" →
            {"{"}"steps":[{"{"}"skill":"youtube","input":"believer"{"}"},{"{"}"skill":"shop","input":"airpods pro","store":"{DefaultAmazon}"{"}"}]{"}"}
            """;
        try
        {
            var raw = await models.DecideAsync(model, instructions, request, schema, cancel);
            var plan = JsonSerializer.Deserialize<ModelPlan>(raw, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (plan?.Steps is null) return null;
            var result = new List<PlanStep>();
            foreach (var step in plan.Steps.Take(extended ? 10 : 6))
            {
                if (!Enum.TryParse<Skill>(step.Skill, out var skill)) continue;
                var input = step.Input.Trim();
                if (input.Length == 0 || input.Length > 2000) continue;
                var cleaned = new PlanStep(skill, input, step.Store, step.When);
                if (skill == Skill.shop)
                    cleaned = cleaned with { Store = step.Store is "amazon.in" or "amazon.com" or "amazon.co.uk" or "flipkart.com" or "compare" ? step.Store : StoreName(request.ToLowerInvariant()) ?? DefaultAmazon };
                if (skill == Skill.openURL && !input.StartsWith("http")) cleaned = cleaned with { Skill = Skill.computer };
                if (skill is Skill.reminder or Skill.schedule or Skill.calendarAdd && (step.When is null || Schedules.Parse(step.When) is null)) cleaned = cleaned with { Skill = Skill.computer };
                if (skill is Skill.watch or Skill.cleanup or Skill.undoCleanup or Skill.clipboard or Skill.document or Skill.saveSkill or Skill.resume) cleaned = cleaned with { Skill = Skill.computer };
                result.Add(cleaned);
            }
            return result;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private static string Truncate(string text, int max) => text.Length > max ? text[..max] : text;
}
