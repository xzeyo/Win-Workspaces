using System.IO;
using System.Text;

namespace Workspaces.Core;

/// <summary>
/// Lightweight, thread-safe crash and error logger writing to %AppData%\Workspaces\crash.log.
/// Auto-rotates when the log exceeds 512 KB and never throws into callers.
/// </summary>
public static class CrashLogger
{
    private const long MaxLogBytes = 512 * 1024;
    private static readonly object Sync = new();

    public static string LogPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Workspaces",
        "crash.log");

    public static void Log(string context, Exception? ex)
    {
        if (ex is null)
            return;

        try
        {
            lock (Sync)
            {
                string? dir = Path.GetDirectoryName(LogPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxLogBytes)
                {
                    string prevPath = LogPath + ".old";
                    File.Move(LogPath, prevPath, overwrite: true);
                }

                var sb = new StringBuilder();
                sb.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{context}] v{UpdateManager.CurrentVersionString}");
                sb.AppendLine(ex.ToString());
                sb.AppendLine(new string('-', 72));

                File.AppendAllText(LogPath, sb.ToString());
            }
        }
        catch
        {
            // Logging must never crash the application
        }
    }
}
