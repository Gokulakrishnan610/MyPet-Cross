using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nova.Core;

public static class NovaLink
{
    public const int Version = 3;
    public const string ServiceType = "_novalink._tcp";
    public static readonly string[] SupportedApps = { "Calendar", "Reminders", "Notes", "Calculator", "Mail", "Safari" };

    /// <summary>Matches Swift's Codable output: camelCase keys, optional fields left out, enums as strings.</summary>
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        WriteIndented = false,
    };
}

public enum LinkAction { Chat, Search, OpenApp, Automate }

public enum JobState { Queued, AwaitingApproval, Running, Complete, Failed, Cancelled }

public enum Operation { Status, Submit, Cancel, Snapshot, Models, PullModel, CancelModel, DeleteModel, ClearJobs, RemoveJob }

public class Job
{
    public string Id { get; set; } = "";
    public LinkAction Action { get; set; }
    public string Prompt { get; set; } = "";
    public JobState State { get; set; } = JobState.Queued;
    public string Result { get; set; } = "";

    [JsonIgnore]
    public bool Active => State is JobState.Queued or JobState.AwaitingApproval or JobState.Running;
}

public class ModelInfo
{
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public bool Installed { get; set; }
    public long Bytes { get; set; }
    public double? Progress { get; set; }
    public string? Busy { get; set; }
    public string? Error { get; set; }
    public string? Details { get; set; }
    public string? Modified { get; set; }
    public string? Digest { get; set; }
    public bool? BuiltIn { get; set; }
    public string? Fit { get; set; }
    public string? FitNote { get; set; }
    public bool? Custom { get; set; }
}

public class RuntimeInfo
{
    public string MacName { get; set; } = "";
    public string Version { get; set; } = "";
    public bool Running { get; set; }
    public string Endpoint { get; set; } = "";
    public string ModelsPath { get; set; } = "";
    public long ModelsBytes { get; set; }
    public long FreeBytes { get; set; }
    public string Note { get; set; } = "";
}

public class Request
{
    public int Version { get; set; } = NovaLink.Version;
    public byte[] Token { get; set; } = Array.Empty<byte>();
    public Operation Operation { get; set; }
    public string? Id { get; set; }
    public LinkAction? Action { get; set; }
    public string? Prompt { get; set; }
}

public class Reply
{
    public int Revision { get; set; }
    public List<Job> Jobs { get; set; } = new();
    public string? Error { get; set; }
    public byte[]? Snapshot { get; set; }
    public List<ModelInfo>? Models { get; set; }
    public RuntimeInfo? Runtime { get; set; }
    public bool? AllowsControl { get; set; }
    /// <summary>What the host can do. Null on older hosts, which means "assume everything".</summary>
    public List<string>? Capabilities { get; set; }
}
