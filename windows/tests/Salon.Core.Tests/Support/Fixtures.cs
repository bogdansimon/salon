namespace Salon.Core.Tests.Support;

/// <summary>The shared fixtures in <c>SalonCoreTests/Fixtures</c>, copied next to the test assembly.</summary>
public static class Fixtures
{
    public static string Directory => Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static string PathOf(string name) => Path.Combine(Directory, name);

    public static byte[] Data(string name)
    {
        var path = PathOf(name);
        if (!File.Exists(path)) throw new FileNotFoundException($"Missing fixture {name}", path);
        return File.ReadAllBytes(path);
    }
}
