using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace Workspaces.Core;

public sealed class ConfigManager : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private const long SelfWriteSuppressWindowMs = 750;

    private readonly object _ioLock = new();
    private readonly string _tempPath;
    private readonly FileSystemWatcher _watcher;
    private long _lastReloadTick;
    private long _suppressWatchUntilTick;

    public string ConfigDirectory { get; }
    public string ConfigPath { get; }
    public AppConfig Current { get; private set; }

    public event Action<AppConfig>? ConfigChanged;

    public ConfigManager()
    {
        ConfigDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Workspaces");
        ConfigPath = Path.Combine(ConfigDirectory, "config.json");
        _tempPath = ConfigPath + ".tmp";

        Directory.CreateDirectory(ConfigDirectory);
        Current = LoadOrCreate();

        _watcher = new FileSystemWatcher(ConfigDirectory)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime | NotifyFilters.FileName,
            EnableRaisingEvents = true
        };
        _watcher.Changed += OnFileChanged;
        _watcher.Created += OnFileChanged;
        _watcher.Renamed += OnFileRenamed;
    }

    private AppConfig LoadOrCreate()
    {
        bool registryStartup = StartupManager.IsEnabled();

        if (!File.Exists(ConfigPath))
        {
            var defaults = new AppConfig { StartWithWindows = registryStartup };
            Save(defaults, notify: false);
            return defaults;
        }

        try
        {
            string json;
            lock (_ioLock)
                json = File.ReadAllText(ConfigPath);

            var parsed = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
            parsed.Normalize();
            // Respect startup changes made externally in Windows Task Manager while the app was closed
            parsed.StartWithWindows = registryStartup;
            return parsed;
        }
        catch
        {
            var defaults = new AppConfig { StartWithWindows = registryStartup };
            defaults.Normalize();
            return defaults;
        }
    }

    public void Save(AppConfig config, bool notify = true)
    {
        config.Normalize();
        Current = config;

        long now = Environment.TickCount64;
        Volatile.Write(ref _suppressWatchUntilTick, now + SelfWriteSuppressWindowMs);

        lock (_ioLock)
        {
            Directory.CreateDirectory(ConfigDirectory);
            string json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(_tempPath, json);
            File.Move(_tempPath, ConfigPath, overwrite: true);
            Volatile.Write(ref _suppressWatchUntilTick, Environment.TickCount64 + SelfWriteSuppressWindowMs);
        }

        if (notify)
            ConfigChanged?.Invoke(Current);
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        if (!string.Equals(e.Name, "config.json", StringComparison.OrdinalIgnoreCase))
            return;

        ScheduleExternalReload();
    }

    private void OnFileRenamed(object sender, RenamedEventArgs e)
    {
        if (!string.Equals(e.Name, "config.json", StringComparison.OrdinalIgnoreCase))
            return;

        ScheduleExternalReload();
    }

    private void ScheduleExternalReload()
    {
        long now = Environment.TickCount64;
        if (now < Volatile.Read(ref _suppressWatchUntilTick))
            return;

        if (now - Volatile.Read(ref _lastReloadTick) < 350)
            return;

        Volatile.Write(ref _lastReloadTick, now);

        Task.Run(async () =>
        {
            await Task.Delay(160);
            if (Environment.TickCount64 < Volatile.Read(ref _suppressWatchUntilTick))
                return;

            try
            {
                string json;
                lock (_ioLock)
                {
                    if (!File.Exists(ConfigPath))
                        return;
                    json = File.ReadAllText(ConfigPath);
                }

                var parsed = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (parsed is not null)
                {
                    parsed.Normalize();
                    Current = parsed;
                    ConfigChanged?.Invoke(Current);
                }
            }
            catch
            {
                // Ignore transient partial writes from external editors
            }
        });
    }

    public void Dispose()
    {
        _watcher.EnableRaisingEvents = false;
        _watcher.Changed -= OnFileChanged;
        _watcher.Created -= OnFileChanged;
        _watcher.Renamed -= OnFileRenamed;
        _watcher.Dispose();
    }
}
