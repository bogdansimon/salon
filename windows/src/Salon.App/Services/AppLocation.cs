using Windows.ApplicationModel;
using Windows.Storage;

namespace Salon.App.Services;

/// <summary>Where Salon keeps its data, and whether it runs packaged (MSIX).</summary>
public static class AppLocation
{
    /// <summary>True when running from the MSIX package (package identity present).</summary>
    public static bool IsPackaged { get; } = DetectPackaged();

    /// <summary>The package's real <c>LocalState</c> folder when packaged (<c>ApplicationData.Current.LocalFolder.Path</c>
    /// is the non-virtualised path, so File Explorer and the shell can read the wallpaper files there);
    /// <c>%LOCALAPPDATA%\Salon</c> for unpackaged dev runs.</summary>
    public static string DataFolder
    {
        get
        {
            if (IsPackaged)
            {
                try
                {
                    return ApplicationData.Current.LocalFolder.Path;
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    // Fall through to the unpackaged location.
                }
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Salon");
        }
    }

    private static bool DetectPackaged()
    {
        try
        {
            return Package.Current?.Id is not null;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Package.Current throws (APPMODEL_ERROR_NO_PACKAGE) without package identity.
            return false;
        }
    }
}
