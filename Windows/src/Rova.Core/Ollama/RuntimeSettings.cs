namespace Rova.Core;

/// <summary>Which Ollama server Rova talks to. Mirrors Mac Rova: its own local server by default, or any server the user chooses.</summary>
public sealed class RuntimeSettings
{
    public const int DefaultPort = 11435;
    public static readonly string DefaultBase = $"http://127.0.0.1:{DefaultPort}";

    private string _base = DefaultBase;

    public string Base => _base;
    /// <summary>True when Rova starts and owns the server (the default address).</summary>
    public bool IsManaged => _base == DefaultBase;
    public bool IsLocalHost => Uri.TryCreate(_base, UriKind.Absolute, out var u) && (u.Host is "127.0.0.1" or "localhost" or "::1" or "[::1]");

    /// <summary>The folder with Rova's own models. The Ollama server Rova starts keeps its models here.</summary>
    public string ModelsDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rova", "models");

    /// <summary>Returns false for an address that is not allowed. An empty value restores the default.</summary>
    public bool TrySet(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) { _base = DefaultBase; return true; }
        var clean = Normalize(text);
        if (clean is null) return false;
        _base = clean;
        return true;
    }

    /// <summary>Accepts http://host:port or https://host. Paths, queries and credentials are rejected.</summary>
    public static string? Normalize(string text)
    {
        var value = text.Trim();
        if (value.Length == 0) return null;
        if (!value.Contains("://")) value = "http://" + value;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host)) return null;
        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return null;
        if (uri.AbsolutePath != "/") return null;
        var host = uri.HostNameType == UriHostNameType.IPv6 ? uri.Host : uri.Host; // Uri already brackets IPv6 in Host
        return $"{uri.Scheme}://{host}{(uri.IsDefaultPort ? "" : ":" + uri.Port)}";
    }
}
