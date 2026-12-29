using System.Text.RegularExpressions;

namespace NexPilot.Core;

/// <summary>
/// Lightweight, privacy-safe rolling diagnostic log written to %APPDATA%\NexPilot\nexpilot.log.
/// Automatically redacts bearer tokens, API keys, JWTs, passwords/OTPs, cards, and phone numbers.
/// </summary>
public static class AppLogger
{
    private const long MaxLogBytes = 256_000;
    private static readonly object Gate = new();

    public static string LogPath
    {
        get
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "NexPilot", "nexpilot.log");
        }
    }

    public static string Redact(string? message) =>
        string.IsNullOrEmpty(message) ? "" : PrivacyRedactor.RedactSensitiveText(message);

    public static void Info(string area, string message) => Write("INFO", area, message);
    public static void Warn(string area, string message) => Write("WARN", area, message);
    public static void Error(string area, string message) => Write("ERROR", area, message);

    private static void Write(string level, string area, string message)
    {
        try
        {
            var safe = Redact(message).Replace('\r', ' ').Replace('\n', ' ');
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] [{area}] {safe}{Environment.NewLine}";
            lock (Gate)
            {
                var path = LogPath;
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(path) && new FileInfo(path).Length > MaxLogBytes)
                {
                    var tail = File.ReadAllLines(path).TakeLast(250).ToArray();
                    File.WriteAllLines(path, tail);
                }
                File.AppendAllText(path, line);
            }
        }
        catch
        {
            // Logging must never crash NexPilot.
        }
    }
}
