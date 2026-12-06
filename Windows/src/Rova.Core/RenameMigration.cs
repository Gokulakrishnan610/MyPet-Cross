namespace Rova.Core;

/// <summary>Rova was called NOVA until December 2026. Moves the old data folders once, on the first launch after the rename.</summary>
public static class RenameMigration
{
    public static void Run()
    {
        Move(Environment.SpecialFolder.ApplicationData);
        Move(Environment.SpecialFolder.LocalApplicationData);
    }

    public static void Move(Environment.SpecialFolder root) => MoveIn(Environment.GetFolderPath(root));

    public static void MoveIn(string parent)
    {
        if (string.IsNullOrEmpty(parent)) return;
        string old = Path.Combine(parent, "NOVA"), current = Path.Combine(parent, "Rova");
        if (!Directory.Exists(old)) return;
        try
        {
            if (!Directory.Exists(current)) { Directory.Move(old, current); return; }
            // Something already made the new folder: bring over whatever it doesn't have yet.
            foreach (var item in Directory.EnumerateFileSystemEntries(old).ToList())
            {
                var target = Path.Combine(current, Path.GetFileName(item));
                if (File.Exists(target) || Directory.Exists(target)) continue;
                if (Directory.Exists(item)) Directory.Move(item, target); else File.Move(item, target);
            }
            if (!Directory.EnumerateFileSystemEntries(old).Any()) Directory.Delete(old);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
