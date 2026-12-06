using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace DynamicIsland;

public sealed record DownloadInfo(
    string App, string FileName, string? AppPath, long Bytes,
    bool Completed = false, string? Path = null, long BytesPerSecond = 0,
    long? TotalBytes = null, string? SourceUrl = null);

/// <summary>
/// Watches common user download destinations. Windows has no universal API that
/// exposes every application's download queue or total size; unknown totals stay unknown.
/// </summary>
public sealed class DownloadService : IDisposable
{
    readonly string[] folders = ResolveFolders();
    readonly Dictionary<string, (long bytes, DateTime time)> previous = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (long bytes, DateTime time)> browserPrevious = new(StringComparer.OrdinalIgnoreCase);
    DateTime lastBrowserScan = DateTime.MinValue;
    List<DownloadInfo> browserCache = new();
    IReadOnlyList<DownloadInfo> lastSnapshot = Array.Empty<DownloadInfo>();
    readonly List<FileSystemWatcher> watchers = new();
    readonly object gate = new();
    Timer? timer;
    int busy;
    string? lastPrimary;
    static readonly string[] PartialSuffixes =
    {
        ".crdownload", ".part", ".download", ".partial", ".opdownload",
        ".aria2", ".filepart", ".!ut", ".tmp"
    };

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetKnownFolderPath(ref Guid rfid, uint flags, IntPtr token, out IntPtr path);

    static string KnownFolder(string id, Environment.SpecialFolder fallback)
    {
        IntPtr p = IntPtr.Zero;
        try
        {
            var guid = new Guid(id);
            if (SHGetKnownFolderPath(ref guid, 0, IntPtr.Zero, out p) == 0)
                return Marshal.PtrToStringUni(p) ?? Environment.GetFolderPath(fallback);
        }
        catch { }
        finally { if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p); }
        return Environment.GetFolderPath(fallback);
    }

    static string[] ResolveFolders()
    {
        var list = new[]
        {
            KnownFolder("374DE290-123F-4565-9164-39C4925E467B", Environment.SpecialFolder.UserProfile),
            KnownFolder("B4BFCC3A-DB2C-424C-B029-7FE99A87C641", Environment.SpecialFolder.DesktopDirectory),
            KnownFolder("FDD39AD0-238F-46AF-ADB4-6C85480369C7", Environment.SpecialFolder.MyDocuments),
            Path.GetTempPath()
        };
        return list.Where(Directory.Exists).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public event Action<DownloadInfo?>? Changed;
    public event Action<IReadOnlyList<DownloadInfo>>? SnapshotChanged;

    // UI callers only receive the latest published snapshot; never scan disks or SQLite on the UI thread.
    public IReadOnlyList<DownloadInfo> GetActiveDownloads() => Volatile.Read(ref lastSnapshot);

    public void Start()
    {
        if (timer != null) return;
        foreach (var folder in folders)
        {
            try
            {
                var watcher = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                    EnableRaisingEvents = true
                };
                watcher.Created += (_, _) => Scan();
                watcher.Changed += (_, _) => Scan();
                watcher.Renamed += (_, _) => Scan();
                watcher.Error += (_, e) => Log.Write("download watcher: " + e.GetException().Message);
                watchers.Add(watcher);
            }
            catch (Exception ex) { Log.Write("download watcher init '" + folder + "': " + ex.Message); }
        }
        Log.Write("download monitor started: " + string.Join("; ", folders));
        // The first scan is deliberately off the UI thread so opening the island stays responsive.
        _ = Task.Run(Scan);
        timer = new Timer(_ => Scan(), null, 350, 750);
    }

    IReadOnlyList<DownloadInfo> ScanSnapshot(bool publish)
    {
        if (Interlocked.Exchange(ref busy, 1) != 0)
            return Volatile.Read(ref lastSnapshot);
        var now = DateTime.UtcNow;
        try
        {
            var found = new List<DownloadInfo>();
            if ((now - lastBrowserScan).TotalSeconds >= 0.8)
            {
                browserCache = ReadBrowserDownloads(now);
                lastBrowserScan = now;
            }
            found.AddRange(browserCache);
            var browserTargets = new HashSet<string>(browserCache.Select(x => NormalizePath(x.Path)), StringComparer.OrdinalIgnoreCase);
            foreach (var folder in folders)
            {
                IEnumerable<string> paths;
                try { paths = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly).ToArray(); }
                catch { continue; }
                foreach (var path in paths)
                {
                    string name = Path.GetFileName(path);
                    string suffix = PartialSuffixes.FirstOrDefault(x => name.EndsWith(x, StringComparison.OrdinalIgnoreCase)) ?? "";
                    if (suffix.Length == 0) continue;
                    try
                    {
                        var fi = new FileInfo(path);
                        fi.Refresh();
                        if (!fi.Exists) continue;
                        // Generic .tmp is noisy; only treat it as a download while actively changing.
                        if (suffix == ".tmp" && (now - fi.LastWriteTimeUtc).TotalSeconds > 12) continue;
                        long bytes = fi.Length;
                        long rate = 0;
                        if (previous.TryGetValue(path, out var old))
                        {
                            double seconds = Math.Max(.2, (now - old.time).TotalSeconds);
                            rate = Math.Max(0, (long)((bytes - old.bytes) / seconds));
                        }
                        previous[path] = (bytes, now);
                        string display = name[..^suffix.Length];
                        string targetPath = NormalizePath(Path.Combine(folder, display));
                        if (browserTargets.Contains(targetPath)) continue;
                        var source = DetectSource(suffix, path);
                        found.Add(new DownloadInfo(source.name, display, source.path, bytes, false, path, rate, null));
                    }
                    catch { }
                }
            }

            var live = new HashSet<string>(found.Select(x => x.Path!), StringComparer.OrdinalIgnoreCase);
            foreach (var key in previous.Keys.Where(k => !live.Contains(k)).ToArray()) previous.Remove(key);
            var ordered = found.OrderByDescending(x => x.BytesPerSecond > 0).ThenByDescending(x =>
            {
                try { return File.GetLastWriteTimeUtc(x.Path!); } catch { return DateTime.MinValue; }
            }).Take(12).ToList();

            Volatile.Write(ref lastSnapshot, ordered);
            if (publish)
            {
                SnapshotChanged?.Invoke(ordered);
                var primary = ordered.FirstOrDefault();
                string? signature = primary?.Path;
                if (signature != lastPrimary || (primary != null && primary.BytesPerSecond >= 0))
                {
                    lastPrimary = signature;
                    Changed?.Invoke(primary);
                }
            }
            return ordered;
        }
        catch (Exception ex)
        {
            Log.Write("download scan: " + ex.Message);
            return Array.Empty<DownloadInfo>();
        }
        finally { Interlocked.Exchange(ref busy, 0); }
    }

    void Scan() => ScanSnapshot(true);

    static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try { return Path.GetFullPath(path); } catch { return path; }
    }

    List<DownloadInfo> ReadBrowserDownloads(DateTime now)
    {
        var profiles = new List<(string name, string process, string root)>
        {
            ("Microsoft Edge", "msedge", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Edge", "User Data")),
            ("Google Chrome", "chrome", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "User Data")),
            ("Яндекс Браузер", "browser", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Yandex", "YandexBrowser", "User Data")),
            ("Brave", "brave", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BraveSoftware", "Brave-Browser", "User Data")),
            ("Opera", "opera", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Opera Software", "Opera Stable"))
        };
        var result = new List<DownloadInfo>();
        var liveKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var browser in profiles)
        {
            if (!Directory.Exists(browser.root)) continue;
            IEnumerable<string> historyFiles;
            try
            {
                var files = Directory.GetDirectories(browser.root)
                    .Where(x => Path.GetFileName(x).Equals("Default", StringComparison.OrdinalIgnoreCase)
                        || Path.GetFileName(x).StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
                    .Select(x => Path.Combine(x, "History")).ToList();
                string direct = Path.Combine(browser.root, "History");
                if (File.Exists(direct)) files.Add(direct);
                historyFiles = files.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
            catch { continue; }

            foreach (var history in historyFiles)
            {
                try
                {
                    var cs = new SqliteConnectionStringBuilder
                    {
                        DataSource = history,
                        Mode = SqliteOpenMode.ReadOnly,
                        Cache = SqliteCacheMode.Shared,
                        Pooling = false,
                        DefaultTimeout = 1
                    };
                    using var connection = new SqliteConnection(cs.ToString());
                    connection.Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "SELECT target_path, total_bytes, received_bytes, tab_url, site_url FROM downloads WHERE state = 0 ORDER BY start_time DESC LIMIT 20";
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        string target = reader.IsDBNull(0) ? "" : reader.GetString(0);
                        if (string.IsNullOrWhiteSpace(target)) continue;
                        long total = reader.IsDBNull(1) ? -1 : reader.GetInt64(1);
                        long bytes = reader.IsDBNull(2) ? 0 : Math.Max(0, reader.GetInt64(2));
                        string sourceUrl = !reader.IsDBNull(3) ? reader.GetString(3) : (!reader.IsDBNull(4) ? reader.GetString(4) : "");
                        string key = NormalizePath(target);
                        if (key.Length == 0) continue;
                        string speedKey = browser.name + "|" + key;
                        long rate = 0;
                        if (browserPrevious.TryGetValue(speedKey, out var old))
                        {
                            double seconds = Math.Max(.2, (now - old.time).TotalSeconds);
                            rate = Math.Max(0, (long)((bytes - old.bytes) / seconds));
                        }
                        browserPrevious[speedKey] = (bytes, now);
                        liveKeys.Add(speedKey);
                        result.Add(new DownloadInfo(browser.name, Path.GetFileName(target), GetProcessPath(browser.process),
                            bytes, false, key, rate, total > 0 ? total : null, sourceUrl));
                    }
                }
                catch (Exception ex) { Log.Write("browser download history (" + browser.name + "): " + ex.Message); }
            }
        }
        foreach (var key in browserPrevious.Keys.Where(k => !liveKeys.Contains(k)).ToArray())
            browserPrevious.Remove(key);
        return result.GroupBy(x => NormalizePath(x.Path), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => x.TotalBytes.HasValue).First()).ToList();
    }

    static string? GetProcessPath(string processName)
    {
        foreach (var p in Process.GetProcessesByName(processName))
        {
            try { return p.MainModule?.FileName; }
            catch { }
            finally { p.Dispose(); }
        }
        return null;
    }

    static (string name, string? path) DetectSource(string suffix, string file)
    {
        (string Process, string Name)[] candidates = suffix switch
        {
            ".crdownload" => new[] { ("msedge", "Microsoft Edge"), ("chrome", "Google Chrome"), ("brave", "Brave"), ("browser", "Яндекс Браузер") },
            ".opdownload" => new[] { ("opera", "Opera") },
            ".part" => new[] { ("firefox", "Firefox"), ("aria2c", "aria2") },
            ".aria2" => new[] { ("aria2c", "aria2") },
            ".filepart" or ".!ut" => new[] { ("IDMan", "Internet Download Manager"), ("qbittorrent", "qBittorrent") },
            _ => Array.Empty<(string, string)>()
        };
        // Prefer a running matching process only as a fallback; the Chromium History
        // database supplies the exact browser and source URL whenever available.
        foreach (var c in candidates)
        {
            var processes = Process.GetProcessesByName(c.Item1);
            if (processes.Length == 0) continue;
            foreach (var p in processes)
            {
                try { return (c.Item2, p.MainModule?.FileName); }
                catch { return (c.Item2, null); }
                finally { p.Dispose(); }
            }
        }
        return suffix switch
        {
            ".crdownload" => ("Браузер Chromium", null),
            ".opdownload" => ("Opera", null),
            ".part" => ("Firefox или загрузчик", null),
            ".aria2" => ("aria2", null),
            ".filepart" or ".!ut" => ("Менеджер загрузок", null),
            _ => ("Источник не определён", null)
        };
    }

    public void Dispose()
    {
        timer?.Dispose(); timer = null;
        foreach (var w in watchers) { try { w.Dispose(); } catch { } }
        watchers.Clear();
    }
}
