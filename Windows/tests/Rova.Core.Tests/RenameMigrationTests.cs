using Rova.Core;
using Xunit;

namespace Rova.Core.Tests;

public class RenameMigrationTests
{
    [Fact]
    public void MovesTheOldFolderOnce()
    {
        var parent = Directory.CreateTempSubdirectory("rename").FullName;
        Directory.CreateDirectory(Path.Combine(parent, "NOVA", "models"));
        File.WriteAllText(Path.Combine(parent, "NOVA", "memory.json"), "{}");
        RenameMigration.MoveIn(parent);
        Assert.True(File.Exists(Path.Combine(parent, "Rova", "memory.json")));
        Assert.False(Directory.Exists(Path.Combine(parent, "NOVA")));
        // A newer Rova folder already exists: only what it lacks moves over, and nothing is overwritten.
        Directory.CreateDirectory(Path.Combine(parent, "NOVA"));
        File.WriteAllText(Path.Combine(parent, "NOVA", "memory.json"), "old");
        File.WriteAllText(Path.Combine(parent, "NOVA", "schedules.json"), "[]");
        RenameMigration.MoveIn(parent);
        Assert.Equal("{}", File.ReadAllText(Path.Combine(parent, "Rova", "memory.json")));
        Assert.True(File.Exists(Path.Combine(parent, "Rova", "schedules.json")));
        Assert.True(File.Exists(Path.Combine(parent, "NOVA", "memory.json")));
    }
}
