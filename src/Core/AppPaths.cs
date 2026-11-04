namespace FlightStudio.Core;

/// <summary>Central application data folder layout (%APPDATA%\FLYmate Studio).</summary>
public static class AppPaths
{
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "FLYmate Studio");

    public static string MediaDirectory => Path.Combine(DataDirectory, "media");

    public static string ImagesDirectory => Path.Combine(MediaDirectory, "images");
}
