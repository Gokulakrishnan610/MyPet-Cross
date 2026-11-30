using System.IO;
using System.Text.Json;

namespace Nova.Windows;

/// <summary>Small settings file kept in the user's profile. It holds preferences only, never secrets or chats.</summary>
public sealed class UserSettings
{
    public string OllamaUrl { get; set; } = "";
    public string PrimaryModel { get; set; } = "qwen2.5:1.5b";
    public double Creativity { get; set; } = 0.35;
    public bool ReadAloud { get; set; }

    private static string PathOnDisk => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NOVA", "settings.json");

    public static UserSettings Load()
    {
        try { return JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(PathOnDisk)) ?? new(); }
        catch { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathOnDisk)!);
            File.WriteAllText(PathOnDisk, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
