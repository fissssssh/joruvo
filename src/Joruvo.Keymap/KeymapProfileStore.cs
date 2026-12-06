using System.IO;

namespace Joruvo.Keymap;

/// <summary>A validated profile file available for selection.</summary>
public sealed class KeymapProfileEntry
{
    public required string FilePath { get; init; }

    public required CompiledProfile Profile { get; init; }

    public IReadOnlyList<KeymapIssue> Issues { get; init; } = [];

    /// <summary>True for <c>default.json</c> or the highest-priority profile without a package match.</summary>
    public bool IsDefault { get; init; }

    public string DisplayName => Profile.Name;

    public string FileName => Path.GetFileName(FilePath);
}

/// <summary>
/// Loads <c>*.json</c> profiles from one directory, selects one for the current foreground package
/// and hot-reloads on file changes. A file that fails to parse keeps its previously compiled
/// version, so saving a half-written profile never disables the keys of a running target.
/// </summary>
public sealed class KeymapProfileStore : IDisposable
{
    private readonly object _gate = new();
    private readonly string _directory;
    private readonly Action<string>? _log;
    private IReadOnlyList<KeymapProfileEntry> _profiles = [];
    private IReadOnlyList<KeymapIssue> _issues = [];
    private FileSystemWatcher? _watcher;
    private Timer? _reloadTimer;
    private bool _disposed;

    public KeymapProfileStore(string directory, Action<string>? log = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        _log = log;
    }

    /// <summary>Raised after a directory change was reloaded (on a background thread).</summary>
    public event Action? Changed;

    public string Directory => _directory;

    public IReadOnlyList<KeymapProfileEntry> Profiles
    {
        get
        {
            lock (_gate)
            {
                return _profiles;
            }
        }
    }

    public IReadOnlyList<KeymapIssue> Issues
    {
        get
        {
            lock (_gate)
            {
                return _issues;
            }
        }
    }

    /// <summary>Reloads every JSON file. Call once after construction and after editing files manually.</summary>
    public void Reload()
    {
        var previous = Profiles;
        var profiles = new List<KeymapProfileEntry>();
        var issues = new List<KeymapIssue>();
        var previousByPath = previous.ToDictionary(entry => entry.FilePath, StringComparer.OrdinalIgnoreCase);

        if (!System.IO.Directory.Exists(_directory))
        {
            issues.Add(new KeymapIssue(
                KeymapIssueSeverity.Warning,
                _directory,
                string.Empty,
                "键位目录不存在，已跳过加载。"));
        }
        else
        {
            List<string> files;
            try
            {
                files = [.. System.IO.Directory.EnumerateFiles(_directory, "*.json", SearchOption.TopDirectoryOnly)
                    .Order(StringComparer.OrdinalIgnoreCase)];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                files = [];
                issues.Add(new KeymapIssue(KeymapIssueSeverity.Error, _directory, string.Empty, "无法列目录：" + ex.Message));
            }

            foreach (var file in files)
            {
                var result = KeymapLoader.LoadFile(file);
                if (result.IsValid)
                {
                    profiles.Add(new KeymapProfileEntry
                    {
                        FilePath = file,
                        Profile = result.Compiled!,
                        Issues = result.Issues,
                    });
                    continue;
                }

                // Keep the last known-good version of this file while the user is editing it.
                if (previousByPath.TryGetValue(file, out var old))
                {
                    profiles.Add(new KeymapProfileEntry
                    {
                        FilePath = file,
                        Profile = old.Profile,
                        Issues = result.Issues,
                    });
                    issues.Add(new KeymapIssue(
                        KeymapIssueSeverity.Warning,
                        file,
                        string.Empty,
                        "新版本解析失败，继续使用上一次成功加载的配置。"));
                }

                issues.AddRange(result.Issues.Where(issue => issue.Severity == KeymapIssueSeverity.Error));
            }
        }

        var defaultEntry = profiles.FirstOrDefault(entry =>
                                string.Equals(entry.FileName, "default.json", StringComparison.OrdinalIgnoreCase)) ??
                            profiles
                                .Where(entry => entry.Profile.Package is null)
                                .OrderByDescending(entry => entry.Profile.Priority)
                                .ThenBy(entry => entry.DisplayName, StringComparer.OrdinalIgnoreCase)
                                .FirstOrDefault();

        if (defaultEntry is not null)
        {
            profiles = profiles
                .Select(entry => entry == defaultEntry
                    ? new KeymapProfileEntry
                    {
                        FilePath = entry.FilePath,
                        Profile = entry.Profile,
                        Issues = entry.Issues,
                        IsDefault = true,
                    }
                    : entry)
                .ToList();
        }

        lock (_gate)
        {
            _profiles = profiles;
            _issues = issues;
        }

        foreach (var issue in issues)
        {
            _log?.Invoke("keymap: " + issue);
        }

        _log?.Invoke($"keymap: loaded {profiles.Count} profile(s) from {_directory}");
    }

    /// <summary>Picks the best profile for a foreground package, falling back to <c>default.json</c>.</summary>
    public KeymapProfileEntry? SelectForPackage(string? package)
    {
        var profiles = Profiles;
        if (!string.IsNullOrWhiteSpace(package))
        {
            var match = profiles
                .Where(entry => string.Equals(entry.Profile.Package, package.Trim(), StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(entry => entry.Profile.Priority)
                .ThenBy(entry => entry.DisplayName, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            if (match is not null)
            {
                return match;
            }
        }

        return profiles.FirstOrDefault(entry => entry.IsDefault);
    }

    public KeymapProfileEntry? FindByName(string? nameOrFile)
    {
        if (string.IsNullOrWhiteSpace(nameOrFile))
        {
            return null;
        }

        var value = nameOrFile.Trim();
        return Profiles.FirstOrDefault(entry =>
                   string.Equals(entry.Profile.Name, value, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(entry.FileName, value, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(Path.GetFileNameWithoutExtension(entry.FileName), value, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(entry.FilePath, value, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Profiles in quick-switch order (<c>Ctrl+F1</c>…<c>Ctrl+F8</c>).</summary>
    public IReadOnlyList<KeymapProfileEntry> Slots(int count = 8)
    {
        return [.. Profiles
            .OrderByDescending(entry => entry.Profile.Priority)
            .ThenBy(entry => entry.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(0, count))];
    }

    /// <summary>Starts watching the directory; changes are debounced by 300 ms.</summary>
    public void StartWatching()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_watcher is not null)
        {
            return;
        }

        try
        {
            System.IO.Directory.CreateDirectory(_directory);
            _watcher = new FileSystemWatcher(_directory, "*.json")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true,
            };
            _watcher.Changed += OnFileChanged;
            _watcher.Created += OnFileChanged;
            _watcher.Deleted += OnFileChanged;
            _watcher.Renamed += OnFileRenamed;
            _log?.Invoke("keymap: watching " + _directory);
        }
        catch (Exception ex)
        {
            _log?.Invoke("keymap: file watcher unavailable (" + ex.Message + "); hot reload disabled");
        }
    }

    /// <summary>Stops watching without disposing the store.</summary>
    public void StopWatching()
    {
        var watcher = _watcher;
        _watcher = null;
        if (watcher is not null)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Changed -= OnFileChanged;
            watcher.Created -= OnFileChanged;
            watcher.Deleted -= OnFileChanged;
            watcher.Renamed -= OnFileRenamed;
            watcher.Dispose();
        }

        _reloadTimer?.Dispose();
        _reloadTimer = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopWatching();
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e) => ScheduleReload();

    private void OnFileRenamed(object sender, RenamedEventArgs e) => ScheduleReload();

    private void ScheduleReload()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _reloadTimer?.Dispose();
            _reloadTimer = new Timer(
                _ =>
                {
                    if (_disposed)
                    {
                        return;
                    }

                    try
                    {
                        Reload();
                        Changed?.Invoke();
                    }
                    catch (Exception ex)
                    {
                        _log?.Invoke("keymap: hot reload failed — " + ex.Message);
                    }
                },
                null,
                300,
                Timeout.Infinite);
        }
    }
}
