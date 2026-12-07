using System.IO;
using System.Text.Json;

namespace Workspaces.Core;

public sealed class JournaledWindowEntry
{
    public long Hwnd { get; set; }
    public uint Pid { get; set; }
    public string ProcessName { get; set; } = string.Empty;
}

public sealed class HiddenWindowJournalData
{
    public int AppPid { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public List<JournaledWindowEntry> HiddenWindows { get; set; } = [];
}

/// <summary>
/// Persists currently hidden window handles (alongside PID + process name) to disk
/// using atomic file replacement so windows hidden by Workspaces can be safely recovered
/// on next launch even if the app was force-killed or crashed natively.
/// </summary>
public sealed class HiddenWindowJournal
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly object _ioLock = new();
    private readonly string _journalPath;
    private readonly string _tempPath;

    public string JournalPath => _journalPath;

    public HiddenWindowJournal()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Workspaces");
        Directory.CreateDirectory(dir);
        _journalPath = Path.Combine(dir, "hidden-journal.json");
        _tempPath = _journalPath + ".tmp";
    }

    /// <summary>
    /// Reads any leftover journal from a previous abnormal termination and unhides
    /// surviving windows whose HWND + PID (and process name if present) still match.
    /// Clears the journal afterward.
    /// </summary>
    public int RecoverOrphanedHiddenWindows()
    {
        HiddenWindowJournalData? data;
        lock (_ioLock)
        {
            if (!File.Exists(_journalPath))
                return 0;

            try
            {
                string json = File.ReadAllText(_journalPath);
                data = JsonSerializer.Deserialize<HiddenWindowJournalData>(json, JsonOptions);
            }
            catch
            {
                TryDeleteFile(_journalPath);
                return 0;
            }
        }

        int recovered = 0;
        if (data?.HiddenWindows is { Count: > 0 })
        {
            foreach (var entry in data.HiddenWindows)
            {
                if (entry.Hwnd == 0 || entry.Pid == 0)
                    continue;

                IntPtr hwnd = new(entry.Hwnd);
                if (!NativeMethods.IsWindow(hwnd))
                    continue;

                // Only touch windows that are still hidden
                if (NativeMethods.IsWindowVisible(hwnd))
                    continue;

                // Guard against Windows HWND recycling across closed processes or reboots
                NativeMethods.GetWindowThreadProcessId(hwnd, out uint currentPid);
                if (currentPid == 0 || currentPid != entry.Pid)
                    continue;

                if (!string.IsNullOrWhiteSpace(entry.ProcessName))
                {
                    string? currentProc = WindowTracker.GetProcessName(hwnd);
                    if (!string.IsNullOrWhiteSpace(currentProc)
                        && !currentProc.Equals(entry.ProcessName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }

                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNA);
                recovered++;
            }
        }

        Clear();
        return recovered;
    }

    /// <summary>
    /// Atomically persists the current hidden window list on a background thread
    /// (or synchronously when requested). Deletes the file when the list is empty.
    /// </summary>
    public void WriteSnapshot(IReadOnlyList<JournaledWindowEntry> entries, bool synchronous = false)
    {
        if (entries.Count == 0)
        {
            if (synchronous)
                Clear();
            else
                _ = Task.Run(Clear);
            return;
        }

        var payload = new HiddenWindowJournalData
        {
            AppPid = Environment.ProcessId,
            UpdatedUtc = DateTimeOffset.UtcNow,
            HiddenWindows = [.. entries]
        };

        if (synchronous)
            WriteAtomic(payload);
        else
            _ = Task.Run(() => WriteAtomic(payload));
    }

    public void Clear()
    {
        lock (_ioLock)
        {
            TryDeleteFile(_journalPath);
            TryDeleteFile(_tempPath);
        }
    }

    private void WriteAtomic(HiddenWindowJournalData payload)
    {
        lock (_ioLock)
        {
            try
            {
                string? dir = Path.GetDirectoryName(_journalPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                string json = JsonSerializer.Serialize(payload, JsonOptions);
                File.WriteAllText(_tempPath, json);
                File.Move(_tempPath, _journalPath, overwrite: true);
            }
            catch
            {
                // Best-effort crash safety; never throw into callers
            }
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }
}
