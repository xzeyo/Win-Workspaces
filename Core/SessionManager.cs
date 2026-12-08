using System.IO;
using System.Text.Json;

namespace Workspaces.Core;

public sealed class SavedWindowEntry
{
    public string ProcessName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string MonitorDeviceName { get; set; } = string.Empty;
    public int Workspace { get; set; } = 1;
    public bool IsPinned { get; set; }
    public bool IsScratchpad { get; set; }
}

public sealed class SessionState
{
    public Dictionary<string, int> ActiveWorkspaceByMonitor { get; set; } = [];
    public List<SavedWindowEntry> Windows { get; set; } = [];
}

public sealed class SessionManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public string SessionPath { get; }

    public SessionManager()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Workspaces");
        Directory.CreateDirectory(dir);
        SessionPath = Path.Combine(dir, "session.json");
    }

    public SessionState? Load()
    {
        if (!File.Exists(SessionPath))
            return null;

        try
        {
            string json = File.ReadAllText(SessionPath);
            return JsonSerializer.Deserialize<SessionState>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public void Save(SessionState state)
    {
        try
        {
            string? dir = Path.GetDirectoryName(SessionPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string json = JsonSerializer.Serialize(state, JsonOptions);
            File.WriteAllText(SessionPath, json);
        }
        catch
        {
            // Ignore transient IO errors
        }
    }
}
