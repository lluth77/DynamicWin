using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace DynamicIsland;

public sealed record DownloadInfo(
    string App, string FileName, string? AppPath, long Bytes,
    bool Completed = false, string? Path = null, long BytesPerSecond = 0,
    long? TotalBytes = null);

/// <summary>
/// Watches common user download destinations. Windows has no universal API that
/// exposes every application's download queue or total size; unknown totals stay unknown.
/// </summary>
public sealed class DownloadService : IDisposable
{
    readonly string[] folders = ResolveFolders();
    readonly Dictionary<string, (long bytes, DateTime time)> previous = new(StringComparer.OrdinalIgnoreCase);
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

    public IReadOnlyList<DownloadInfo> GetActiveDownloads() => ScanSnapshot(false);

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
        Scan();
        timer = new Timer(_ => Scan(), null, 1000, 1000);
    }

    IReadOnlyList<DownloadInfo> ScanSnapshot(bool publish)
    {
        if (Interlocked.Exchange(ref busy, 1) != 0)
            return Array.Empty<DownloadInfo>();
        var now = DateTime.UtcNow;
        try
        {
            var found = new List<DownloadInfo>();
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
        foreach (var c in candidates)
        {
            foreach (var p in Process.GetProcessesByName(c.Item1))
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
