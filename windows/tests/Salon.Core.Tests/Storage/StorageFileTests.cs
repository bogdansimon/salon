using Salon.Core.Storage;

namespace Salon.Core.Tests.Storage;

/// <summary><c>AppPaths</c>, <c>JsonFile</c> and the secret store.</summary>
public sealed class StorageFileTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "salon-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void PathsUseTheMacNames()
    {
        var paths = new AppPaths(root);
        Assert.Equal(Path.Combine(root, "settings.json"), paths.Settings);
        Assert.Equal(Path.Combine(root, "history.json"), paths.History);
        Assert.Equal(Path.Combine(root, "shown.json"), paths.Shown);
        Assert.Equal(Path.Combine(root, "health.json"), paths.Health);
        Assert.Equal(Path.Combine(root, "state.json"), paths.State);
        Assert.Equal(Path.Combine(root, "Images"), paths.Images);
        Assert.Equal(Path.Combine(root, "Wallpapers"), paths.Wallpapers);
        Assert.Equal(Path.Combine(root, "Catalogs"), paths.Catalogs);

        paths.CreateDirectories();
        Assert.True(Directory.Exists(paths.Images));
        Assert.True(Directory.Exists(paths.Wallpapers));
        Assert.True(Directory.Exists(paths.Catalogs));
        paths.CreateDirectories(); // idempotent
    }

    [Fact]
    public void JsonFileRoundTripAndOverwrite()
    {
        var file = new JsonFile<HashSet<string>>(Path.Combine(root, "nested", "shown.json"));
        Assert.Null(file.Load());
        file.Save(["met:1", "aic:2"]);
        Assert.Equal(new HashSet<string> { "met:1", "aic:2" }, file.Load());
        file.Save(["smk:3"]);
        Assert.Equal(new HashSet<string> { "smk:3" }, file.Load());
        Assert.Equal(["shown.json"], Directory.GetFiles(Path.Combine(root, "nested")).Select(Path.GetFileName));
    }

    [Fact]
    public void UnreadableFileLoadsAsNull()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "settings.json");
        File.WriteAllText(path, "{ not json");
        Assert.Null(new JsonFile<AppSettings>(path).Load());
        File.WriteAllText(path, "[1, 2]");
        Assert.Null(new JsonFile<AppSettings>(path).Load());
        File.WriteAllText(path, """{"lastChange": 5}""");
        Assert.Null(new JsonFile<AppState>(path).Load());
        File.WriteAllText(path, """{"highlightsOnly": false, "matMargin": 3}""");
        Assert.Equal(new AppSettings { HighlightsOnly = false }, new JsonFile<AppSettings>(path).Load());
    }

    [Fact]
    public void MemorySecretStore()
    {
        ISecretStore store = new MemorySecretStore();
        Assert.Equal("xyz.bogdansimon.salon.api-keys", ISecretStore.Service);
        Assert.Null(store.Key("met"));
        Assert.True(store.SetKey("abc", "met"));
        Assert.Equal("abc", store.Key("met"));
        Assert.Null(store.Key("aic"));
        Assert.True(store.SetKey("", "met"));
        Assert.Null(store.Key("met"));
        Assert.True(store.SetKey("xyz", "met"));
        Assert.True(store.SetKey(null, "met"));
        Assert.Null(store.Key("met"));
    }
}
