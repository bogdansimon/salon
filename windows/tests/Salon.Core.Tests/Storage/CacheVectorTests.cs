using Salon.Core.Storage;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Storage;

/// <summary>The shared <c>cache.json</c> vectors: file-signature sniffing and cache base names.</summary>
public sealed class CacheVectorTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "salon-cache-vectors-" + Guid.NewGuid().ToString("N"));

    public static TheoryData<string> Cases => Vectors.Names("cache");

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Case(string name)
    {
        var c = Vectors.Case("cache", name);
        var expected = c.Expected.GetString();
        switch (c.Input.GetProperty("fn").GetString())
        {
            case "fileExtension":
                var bytes = Convert.FromHexString(c.Input.GetProperty("hex").GetString()!);
                Assert.Equal(expected, ImageCache.FileExtension(bytes));
                break;
            case "baseName":
                Assert.Equal(expected, new ImageCache(directory).BaseName(c.Input.GetProperty("id").GetString()!));
                break;
            default:
                Assert.Fail($"{name}: unknown fn");
                break;
        }
    }
}
