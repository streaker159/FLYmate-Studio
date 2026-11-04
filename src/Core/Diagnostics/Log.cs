namespace FlightStudio.Core.Diagnostics;

/// <summary>
/// Minimal thread-safe file logger (spec §1.7: logs and diagnostics).
/// Writes to %APPDATA%\FLYmate Studio\logs\flymatestudio.log. Never throws.
/// </summary>
public static class Log
{
    private static readonly object Lock = new();

    public static string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "FLYmate Studio", "logs");

    public static string LogFilePath => Path.Combine(LogDirectory, "flymatestudio.log");

    public static void Info(string source, string message) => Write("INFO ", source, message);

    public static void Warn(string source, string message) => Write("WARN ", source, message);

    public static void Error(string source, string message) => Write("ERROR", source, message);

    private static void Write(string level, string source, string message)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(LogDirectory);
                File.AppendAllText(LogFilePath,
                    $"{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss.fff}Z [{level}] {source}: {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never break the application.
        }
    }
}
