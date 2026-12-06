using System.Text.Json.Nodes;
using Rova.Core;
using Rova.Core.Agent;

namespace Rova.Core.Tests;

/// <summary>A platform that records what the agent asked for, for tests on any OS.</summary>
public sealed class FakePlatform : IPlatform
{
    public string Name => "test";
    public List<string> Opened { get; } = [];
    public List<string> Notices { get; } = [];
    public string? Clipboard { get; set; }
    public bool Approve { get; set; } = true;
    public Task OpenUrlAsync(string url) { Opened.Add(url); return Task.CompletedTask; }
    public Task<string> OpenAppAsync(string name) { Opened.Add("app:" + name); return Task.FromResult(name); }
    public void Notify(string title, string text) => Notices.Add(title + ": " + text);
    public bool Confirm(string question) => Approve;
    public string? AskCredential(string hint) => null;
    public string? Ask(string question) => null;
    public string? ClipboardText() => Clipboard;
    public void SetClipboard(string text) => Clipboard = text;
    public (string App, string Text) FrontWindowText() => ("Terminal", "error CS1002: ; expected at Program.cs line 4");
    public string SystemAction(string action, string? value) => action == "battery" ? "Battery: 82%, charging" : $"Done: {action} {value}".Trim();
    public void Speak(string text) { }
    public (string Output, int Code) RunShell(string command, string folder, TimeSpan timeout) => ($"ran {command}", 0);
    public IReadOnlyList<string> ScreenTools => [];
    public string ScreenToolManual => "";
    public JsonObject RunScreenTool(string name, IReadOnlyList<string> args) => throw new LinkException("No screen tools in tests.");
}

[Collection("agent")]
public class PlannerTests
{
    private static void Expect(string request, params (Skill Skill, string? Input)[] wanted)
    {
        var steps = TaskPlanner.Split(Credentials.Redact(request)).Select(TaskPlanner.Classify).ToList();
        Assert.Equal(wanted.Length, steps.Count);
        for (var i = 0; i < wanted.Length; i++)
        {
            Assert.NotNull(steps[i]);
            Assert.Equal(wanted[i].Skill, steps[i]!.Skill);
            if (wanted[i].Input is { } input) Assert.Equal(input, steps[i]!.Input, ignoreCase: true);
        }
    }

    [Fact] public void SpokenFillers() => Expect("a open notepad and open youtube in the chrome", (Skill.openApp, "notepad"), (Skill.openURL, "https://www.youtube.com"));
    [Fact] public void YouTube() { Expect("play believer on youtube", (Skill.youtube, "believer")); Expect("youtube la believer song podu", (Skill.youtube, "believer")); }
    [Fact] public void MultiPart() => Expect("play believer on youtube and then tell me the price of airpods pro on amazon", (Skill.youtube, "believer"), (Skill.shop, "airpods pro"));
    [Fact] public void Shop() { Expect("what is the price of boat airdopes 141 on flipkart", (Skill.shop, "boat airdopes 141")); Expect("amazon la boat airdopes 141 rate sollu", (Skill.shop, "boat airdopes 141")); }
    [Fact] public void ThreeSteps() => Expect("play believer, then open notepad. next search tamil calendar", (Skill.youtube, "believer"), (Skill.openApp, "notepad"), (Skill.google, "tamil calendar"));
    [Fact] public void OpenThings() { Expect("open youtube", (Skill.openURL, "https://www.youtube.com")); Expect("open github.com/apple/swift", (Skill.openURL, "https://github.com/apple/swift")); }
    [Fact] public void WebAndCode() { Expect("look up the latest news about the Chennai metro", (Skill.webAnswer, null)); Expect("write a python function to reverse a linked list", (Skill.coding, null)); }
    [Fact] public void TimerThenSearch() => Expect("set a timer for 10 minutes; then search tamil calendar 2027", (Skill.timer, "10 minute"), (Skill.google, "tamil calendar 2027"));
    [Fact] public void Chat() => Expect("what is the capital of australia?", (Skill.chat, null));
    [Fact] public void Memory() => Expect("remember that my favourite editor is VS Code", (Skill.remember, "my favourite editor is VS Code"));
    [Fact] public void Reminders() { Expect("remind me to drink water in 20 minutes", (Skill.reminder, "drink water")); Expect("remind me at 6:30 pm to call amma", (Skill.reminder, "call amma")); }
    [Fact] public void Schedules_() { Expect("every day at 8am, tell me the weather in Chennai", (Skill.schedule, "tell me the weather in Chennai")); Expect("check the price of airpods pro on amazon every 6 hours", (Skill.schedule, null)); }
    [Fact] public void Controls()
    {
        Expect("set volume to 40", (Skill.system, "volume 40")); Expect("mute", (Skill.system, "mute")); Expect("turn on dark mode", (Skill.system, "dark"));
        Expect("what's my battery?", (Skill.system, "battery")); Expect("lock the screen", (Skill.system, "lock")); Expect("what time is it and what's today's date?", (Skill.system, "now"));
    }
    [Fact] public void Everyday()
    {
        Expect("morning briefing", (Skill.briefing, null)); Expect("what's on my calendar today?", (Skill.calendar, "today"));
        Expect("add a meeting called design review tomorrow at 3pm", (Skill.calendarAdd, "design review"));
        Expect("tell me when the price of iphone 16 drops below 60000", (Skill.watch, null)); Expect("tell me when example.com changes", (Skill.watch, null));
        Expect("weekly summary", (Skill.weekly, null)); Expect("clean up my downloads", (Skill.cleanup, null)); Expect("undo the clean-up", (Skill.undoCleanup, null));
        Expect("translate this to tamil", (Skill.clipboard, "translate to tamil")); Expect("fix this code", (Skill.clipboard, "fix"));
        Expect("what's on my screen?", (Skill.screen, null)); Expect(@"summarise C:\Users\me\report.pdf", (Skill.document, null));
        Expect("save that as a skill called price-check", (Skill.saveSkill, "price-check")); Expect("resume", (Skill.resume, null));
    }
    [Fact] public void PasswordsAreRedacted()
    {
        var redacted = Credentials.Redact("log in with username gokul and password is Hunter2024 then open the dashboard");
        Assert.DoesNotContain("Hunter2024", redacted);
        Assert.True(Credentials.ContainsSecret("my card is 4111 1111 1111 1111"));
        Assert.True(Credentials.ContainsSecret("the OTP: 482913"));
        Assert.False(Credentials.ContainsSecret("set a timer for 10 minutes"));
        Assert.Equal(Skill.computer, TaskPlanner.Classify("log in to my college portal, my password is ••••")!.Skill);
    }
}

[Collection("agent")]
public class EverydayTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "rova-tests-" + Guid.NewGuid().ToString("N"));
    public EverydayTests() { AgentHome.Folder = _home; Directory.CreateDirectory(_home); }
    public void Dispose() { try { Directory.Delete(_home, true); } catch { } }

    [Theory]
    [InlineData("in 10 minutes", false)] [InlineData("at 18:30", false)] [InlineData("6pm", false)] [InlineData("tomorrow at 9am", false)]
    [InlineData("on friday at 10:30", false)] [InlineData("every 2 hours", true)] [InlineData("every day at 8:00", true)] [InlineData("daily 7am", true)]
    public void TimesParse(string text, bool repeats)
    {
        var now = new DateTime(2027, 1, 15, 10, 0, 0);
        var parsed = Schedules.Parse(text, now);
        Assert.NotNull(parsed);
        Assert.True(parsed!.Next > now);
        Assert.Equal(repeats, parsed.Every is not null);
        if (text.Contains("friday")) Assert.Equal(DayOfWeek.Friday, parsed.Next.DayOfWeek);
    }

    [Fact] public void UnclearTimesAreRefused() { Assert.Null(Schedules.Parse("whenever")); Assert.Null(Schedules.Parse("every 10 seconds")); }

    [Fact]
    public void JobsRunOnceAndRepeat()
    {
        Schedules.Add(Schedules.JobKind.remind, "stretch", "in 1 minute");
        Schedules.Add(Schedules.JobKind.task, "news", "every 2 hours");
        Assert.Empty(Schedules.TakeDue(DateTime.Now));
        Assert.Equal(2, Schedules.TakeDue(DateTime.Now.AddHours(3)).Count);
        Assert.Single(Schedules.Load());
    }

    [Fact]
    public void PriceWatchParses()
    {
        var (target, interval) = Watchers.Parse("tell me when airpods pro on flipkart drops below 20k")!.Value;
        Assert.Equal("airpods pro", target.Product, ignoreCase: true);
        Assert.Equal("flipkart.com", target.Store);
        Assert.Equal(20_000, target.Below);
        Assert.Equal("every 6 hours", interval);
        Assert.Null(Watchers.Parse("open youtube.com and watch the video"));
    }

    [Fact]
    public void MemoryRefusesSecretsAndRecalls()
    {
        Assert.Throws<LinkException>(() => LongMemory.Remember("my password is Hunter2024"));
        LongMemory.Remember("favourite colour is teal");
        Assert.Contains(LongMemory.Search("teal"), l => l.Contains("teal"));
        Assert.Contains("teal", LongMemory.Digest());
        Assert.Equal(1, LongMemory.Forget("teal"));
    }

    [Fact]
    public void SkillsParseAndMatch()
    {
        var skill = UserSkills.Parse("---\nname: standup\ndescription: Write my daily standup from git log\n---\n1. Run git log\n2. Summarise", "x");
        Assert.Equal("standup", skill.Name);
        Assert.StartsWith("1. Run", skill.Body);
        var name = UserSkills.SaveFrom("greeting-card", "make a greeting card for today with the date", ["Answer"]);
        Assert.Equal("greeting-card", name);
        Assert.NotEmpty(UserSkills.Matching("please make me a greeting card for today"));
    }

    [Fact]
    public void CleanupSortsAndUndoes()
    {
        var mess = Directory.CreateDirectory(Path.Combine(_home, "mess")).FullName;
        foreach (var n in new[] { "a.pdf", "b.png", "c.zip", "d.mp3", "e.cs", "new.txt" })
        {
            var f = Path.Combine(mess, n);
            File.WriteAllText(f, "x");
            if (n != "new.txt") File.SetLastWriteTime(f, DateTime.Now.AddDays(-40));
        }
        var moves = FolderCleanup.Plan(mess, 14);
        Assert.Equal(5, moves.Count);
        Assert.Equal(5, FolderCleanup.Apply(moves));
        Assert.True(File.Exists(Path.Combine(mess, "Sorted by Rova", "Documents", "a.pdf")));
        Assert.Equal(5, FolderCleanup.Undo());
        Assert.True(File.Exists(Path.Combine(mess, "a.pdf")));
    }

    [Fact]
    public void FileUndoAndBlockedPaths()
    {
        var file = Path.Combine(_home, "note.txt");
        File.WriteAllText(file, "before");
        FileSnapshots.Take(file);
        File.WriteAllText(file, "after");
        FileSnapshots.Undo();
        Assert.Equal("before", File.ReadAllText(file));
        Assert.Throws<LinkException>(() => CoreTools.FilePath("~/.ssh/id_ed25519"));
    }

    [Fact]
    public void RefusalsAreDetected()
    {
        Assert.True(TaskRunner.IsRefusal("I'm sorry, but I can't help with that request."));
        Assert.True(TaskRunner.IsRefusal("I understand that you have requested a rap diss track. However, I must inform you that I am not programmed to do that."));
        Assert.False(TaskRunner.IsRefusal("Here is a Python function that reverses a list."));
    }

    [Fact]
    public void ModelsResolveFromWhatIsInstalled()
    {
        var models = TaskRunner.Resolve(new HashSet<string> { "qwen3:4b-instruct", "qwen2.5:3b", "dolphin-phi:2.7b" }, "qwen2.5:1.5b");
        Assert.Equal("qwen3:4b-instruct", models.Agent);
        Assert.Equal("dolphin-phi:2.7b", models.Retry);
        Assert.Equal("qwen2.5:3b", models.Fast);
    }

    [Fact]
    public void DocumentsRankPassages()
    {
        var file = Path.Combine(_home, "notes.txt");
        File.WriteAllText(file, "Project Falcon deadline is 20 March. Owner: Priya.\n" + string.Join("\n", Enumerable.Repeat("unrelated filler text", 200)));
        var passages = DocumentQA.Passages([file], "who owns project falcon");
        Assert.Contains("Priya", passages[0].Text);
    }
}

/// <summary>Runs real requests against the local Ollama server when one is reachable on 127.0.0.1:11435.</summary>
[Collection("agent")]
public class LiveAgentTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "rova-live-" + Guid.NewGuid().ToString("N"));
    public LiveAgentTests() { AgentHome.Folder = _home; Directory.CreateDirectory(_home); }
    public void Dispose() { try { Directory.Delete(_home, true); } catch { } }

    private static async Task<(TaskRunner Runner, TaskRunner.Models Models, FakePlatform Platform)?> Setup()
    {
        var runtime = new OllamaRuntime(new RuntimeSettings());
        if (!await runtime.ReachableAsync()) return null;
        var models = new LocalModels(runtime);
        var installed = await models.InstalledAsync();
        if (installed.Count == 0) return null;
        var platform = new FakePlatform();
        return (new TaskRunner(platform, models), TaskRunner.Resolve(installed, installed.First()), platform);
    }

    [Fact]
    public async Task EverydayRequestsRunEndToEnd()
    {
        if (await Setup() is not var (runner, models, platform)) return;
        var events = new AgentEvents();
        Assert.Contains("remember", (await runner.RunAsync("remember that my favourite colour is teal", models, "", events)).Text);
        Assert.Contains("teal", (await runner.RunAsync("what is my favourite colour?", models, LongMemory.Digest(), events)).Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("remind", (await runner.RunAsync("remind me to stretch in 1 minute", models, "", events)).Text);
        Assert.Contains("82%", (await runner.RunAsync("what's my battery?", models, "", events)).Text);
        platform.Clipboard = "Hola, ¿cómo estás? Nos vemos mañana.";
        var translated = await runner.RunAsync("translate this to english", models, "", events);
        Assert.Contains("tomorrow", platform.Clipboard, StringComparison.OrdinalIgnoreCase);
        var screen = await runner.RunAsync("what's on my screen?", models, "", events);
        Assert.Contains("Terminal", screen.Text);
    }

    [Fact]
    public async Task ResumeContinuesFromTheNextStep()
    {
        if (await Setup() is not var (runner, models, _)) return;
        var state = new RunState
        {
            Prompt = "what is 2 plus 2, then what is 3 plus 3",
            Steps = [new PlanStep(Skill.chat, "what is 2 plus 2"), new PlanStep(Skill.chat, "what is 3 plus 3")],
            Finished = new() { [0] = "Answer: 4" }, Sections = ["**1. Answer**\n4"], Earlier = ["Answer: 4"],
        };
        state.Save();
        var result = await runner.RunAsync("resume", models, "", new AgentEvents());
        Assert.Contains("6", result.Text);
        Assert.Null(RunState.Load());
    }
}
