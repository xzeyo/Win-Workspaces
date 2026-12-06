using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Workspaces.Core;

public sealed class ConfigManager : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly FileSystemWatcher _watcher;
    private DateTime _lastReload = DateTime.MinValue;
    private bool _suppressNextWatchEvent;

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

        Directory.CreateDirectory(ConfigDirectory);
        Current = LoadOrCreate();

        _watcher = new FileSystemWatcher(ConfigDirectory, "config.json")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
            EnableRaisingEvents = true
        };
        _watcher.Changed += OnFileChanged;
        _watcher.Created += OnFileChanged;
    }

    private AppConfig LoadOrCreate()
    {
        if (!File.Exists(ConfigPath))
        {
            var defaults = new AppConfig { StartWithWindows = StartupManager.IsEnabled() };
            Save(defaults, notify: false);
            return defaults;
        }

        try
        {
            string json = File.ReadAllText(ConfigPath);
            var parsed = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
            parsed.Normalize();
            return parsed;
        }
        catch
        {
            var defaults = new AppConfig();
            defaults.Normalize();
            return defaults;
        }
    }

    public void Save(AppConfig config, bool notify = true)
    {
        config.Normalize();
        Current = config;

        _suppressNextWatchEvent = true;
        Directory.CreateDirectory(ConfigDirectory);
        string json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(ConfigPath, json);

        if (notify)
            ConfigChanged?.Invoke(Current);
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        if (_suppressNextWatchEvent)
        {
            _suppressNextWatchEvent = false;
            return;
        }

        if ((DateTime.UtcNow - _lastReload).TotalMilliseconds < 350)
            return;

        _lastReload = DateTime.UtcNow;

        Task.Run(async () =>
        {
            await Task.Delay(150);
            try
            {
                string json = File.ReadAllText(ConfigPath);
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
                // Ignore partial writes while editing
            }
        });
    }

    public void Dispose()
    {
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
    }
}
