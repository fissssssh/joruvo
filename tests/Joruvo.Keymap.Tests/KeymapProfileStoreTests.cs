using System.IO;

namespace Joruvo.Keymap.Tests;

public sealed class KeymapProfileStoreTests
{
    [Fact]
    public void LoadsSelectsAndFallsBackToDefault()
    {
        var directory = CreateTempDirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory, "pubg.json"), """
            {
              "version": 1,
              "name": "PUBG",
              "match": { "package": "com.tencent.tmgp.pubgmhd" },
              "priority": 10,
              "bindings": []
            }
            """);
            File.WriteAllText(Path.Combine(directory, "generic.json"), """
            {
              "version": 1,
              "name": "通用",
              "priority": 1,
              "bindings": []
            }
            """);
            File.WriteAllText(Path.Combine(directory, "default.json"), """
            {
              "version": 1,
              "name": "默认",
              "priority": 0,
              "bindings": []
            }
            """);

            using var store = new KeymapProfileStore(directory);
            store.Reload();

            Assert.Equal(3, store.Profiles.Count);
            Assert.Equal("PUBG", store.SelectForPackage("com.tencent.tmgp.pubgmhd")!.DisplayName);
            Assert.Equal("默认", store.SelectForPackage("com.example.game")!.DisplayName);
            Assert.Equal("默认", store.SelectForPackage(null)!.DisplayName);
            Assert.True(store.Profiles.Single(entry => entry.FileName == "default.json").IsDefault);
            Assert.Equal(["PUBG", "通用", "默认"], store.Slots(3).Select(entry => entry.DisplayName));
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact]
    public void HigherPriorityWinsAmongPackageMatches()
    {
        var directory = CreateTempDirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory, "low.json"), """
            { "version": 1, "name": "低", "match": { "package": "com.game" }, "priority": 1, "bindings": [] }
            """);
            File.WriteAllText(Path.Combine(directory, "high.json"), """
            { "version": 1, "name": "高", "match": { "package": "com.game" }, "priority": 9, "bindings": [] }
            """);

            using var store = new KeymapProfileStore(directory);
            store.Reload();

            Assert.Equal("高", store.SelectForPackage("com.game")!.DisplayName);
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact]
    public void InvalidReload_KeepsLastGoodProfile()
    {
        var directory = CreateTempDirectory();
        try
        {
            var file = Path.Combine(directory, "default.json");
            File.WriteAllText(file, """
            { "version": 1, "name": "旧版本", "bindings": [] }
            """);

            using var store = new KeymapProfileStore(directory);
            store.Reload();
            Assert.Equal("旧版本", Assert.Single(store.Profiles).DisplayName);

            File.WriteAllText(file, """
            { "version": 1, "name": "坏版本", "bindings": [ { "key": "??" } }
            """);
            store.Reload();

            Assert.Equal("旧版本", Assert.Single(store.Profiles).DisplayName);
            Assert.Contains(store.Issues, issue => issue.Message.Contains("上一次成功", StringComparison.Ordinal));
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact]
    public void FindByName_MatchesNameAndFileName()
    {
        var directory = CreateTempDirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory, "combat.json"), """
            { "version": 1, "name": "战斗", "bindings": [] }
            """);

            using var store = new KeymapProfileStore(directory);
            store.Reload();

            Assert.NotNull(store.FindByName("战斗"));
            Assert.NotNull(store.FindByName("combat"));
            Assert.NotNull(store.FindByName("combat.json"));
            Assert.Null(store.FindByName("missing"));
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact]
    public void FileWatcher_RaisesChangedAfterASave()
    {
        var directory = CreateTempDirectory();
        try
        {
            using var store = new KeymapProfileStore(directory);
            store.Reload();
            using var changed = new ManualResetEventSlim();
            store.Changed += () => changed.Set();
            store.StartWatching();

            File.WriteAllText(Path.Combine(directory, "new.json"), """
            { "version": 1, "name": "热加载", "bindings": [] }
            """);

            Assert.True(changed.Wait(TimeSpan.FromSeconds(8)), "file watcher did not fire");
            Assert.Contains(store.Profiles, entry => entry.DisplayName == "热加载");
        }
        finally
        {
            Delete(directory);
        }
    }

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "joruvo-keymap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void Delete(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch
        {
            // Best effort temp cleanup.
        }
    }
}
