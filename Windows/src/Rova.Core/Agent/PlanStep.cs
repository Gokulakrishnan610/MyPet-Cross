using System.Text.Json.Serialization;

namespace Rova.Core.Agent;

[JsonConverter(typeof(JsonStringEnumConverter<Skill>))]
public enum Skill
{
    youtube, shop, webAnswer, google, openApp, openURL, timer, coding, chat, computer,
    remember, reminder, schedule, system, briefing, calendar, calendarAdd, watch, weekly,
    cleanup, undoCleanup, clipboard, screen, document, saveSkill, resume,
}

/// <summary>One step of a request, handled by a reliable built-in skill or by the general computer agent.</summary>
public sealed record PlanStep(Skill Skill, string Input, string? Store = null, string? When = null)
{
    /// <summary>Lookups that do not depend on earlier steps or touch the screen, so they can run at the same time.</summary>
    [JsonIgnore] public bool IsIndependent => Skill is Skill.webAnswer or Skill.shop;

    [JsonIgnore]
    public string Title => Skill switch
    {
        Skill.youtube => $"Play “{Input}” on YouTube",
        Skill.shop => $"Find the price of {Input}",
        Skill.webAnswer => $"Look up {Input}",
        Skill.google => $"Search Google for {Input}",
        Skill.openApp or Skill.openURL => $"Open {Input}",
        Skill.timer => $"Timer: {Input}",
        Skill.coding => "Write code",
        Skill.chat => "Answer",
        Skill.computer => Shorten(Input.Split('\n')[0], 70),
        Skill.remember => $"Remember: {Shorten(Input, 60)}",
        Skill.reminder => $"Reminder {When}: {Shorten(Input, 50)}",
        Skill.schedule => $"Schedule {When}: {Shorten(Input, 50)}",
        Skill.system => $"Computer: {Input}",
        Skill.briefing => "Morning briefing",
        Skill.calendar => $"Calendar {Input}",
        Skill.calendarAdd => $"Add event: {Shorten(Input, 50)}",
        Skill.watch => $"Watch: {Shorten(Input, 60)}",
        Skill.weekly => "Weekly summary",
        Skill.cleanup => $"Tidy {Path.GetFileName(Input.TrimEnd('/', '\\'))}",
        Skill.undoCleanup => "Undo the last clean-up",
        Skill.clipboard => $"Copied text: {Input}",
        Skill.screen => "Read the front window",
        Skill.document => $"Read {Path.GetFileName(Store ?? Input)}",
        Skill.saveSkill => "Save as a skill",
        Skill.resume => "Resume the unfinished task",
        _ => Input,
    };

    private static string Shorten(string text, int max) => text.Length > max ? text[..(max - 3)] + "…" : text;
}
