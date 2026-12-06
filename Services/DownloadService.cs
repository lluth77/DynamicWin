using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace DynamicIsland;

public sealed record DownloadInfo(string App, string FileName, string? AppPath, long Bytes, bool Completed = false);

/// <summary>
/// Detects common in-progress browser downloads in the user's Downloads folder.
/// Browsers expose no universal Windows API for arbitrary download percentages,
/// so the island reports an indeterminate "Загрузка" state rather than inventing a percent.
/// </summary>
public sealed class DownloadService : IDisposable
{
    readonly string folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    Timer? timer;
    string? activePath;
    long lastBytes = -1;
    int busy;

    public event Action<DownloadInfo?>? Changed;

    public void Start()
    {
        timer = new Timer(_ => Scan(), null, 3000, 3000);
    }

    void Scan()
    {
        if (Interlocked.Exchange(ref busy, 1) != 0) return;
        try
        {
            if (!Directory.Exists(folder))
            {
                Publish(null);
                return;
            }

            var file = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
                .Where(IsPartial)
                .Select(p => new FileInfo(p))
                .Where(f => SafeExists(f))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault();

            if (file == null)
            {
                if (activePath != null)
                {
                    string previous = activePath;
                    activePath = null; lastBytes = -1;
                    string completedPath = previous;
                    foreach (var suffix in new[] { ".crdownload", ".part", ".download" })
                        if (completedPath.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                        { completedPath = completedPath[..^suffix.Length]; break; }
                    if (File.Exists(completedPath))
                    {
                        var browser = FindBrowser();
                        long completedBytes = 0;
                        try { completedBytes = new FileInfo(completedPath).Length; } catch { }
                        Publish(new DownloadInfo(browser.name, Path.GetFileName(completedPath), browser.path, completedBytes, true));
                    }
                    else Publish(null);
                }
                return;
            }

            long bytes = file.Length;
            if (file.FullName != activePath || bytes != lastBytes)
            {
                activePath = file.FullName;
                lastBytes = bytes;
                var browser = FindBrowser();
                string displayName = Path.GetFileName(file.FullName);
                foreach (var suffix in new[] { ".crdownload", ".part", ".download" })
                    if (displayName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    { displayName = displayName[..^suffix.Length]; break; }
                Publish(new DownloadInfo(browser.name, displayName, browser.path, bytes));
            }
        }
        catch (Exception ex) { Log.Write("download scan: " + ex.Message); }
        finally { Interlocked.Exchange(ref busy, 0); }
    }

    static bool SafeExists(FileInfo f)
    {
        try { f.Refresh(); return f.Exists; } catch { return false; }
    }

    static bool IsPartial(string path)
    {
        string n = Path.GetFileName(path);
        return n.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase)
            || n.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
            || n.EndsWith(".download", StringComparison.OrdinalIgnoreCase);
    }

    static (string name, string? path) FindBrowser()
    {
        foreach (var item in new[] {
            ("msedge", "Microsoft Edge"), ("chrome", "Google Chrome"),
            ("firefox", "Firefox"), ("browser", "Яндекс Браузер"),
            ("opera", "Opera"), ("brave", "Brave")
        })
        {
            foreach (var process in Process.GetProcessesByName(item.Item1))
            {
                try { return (item.Item2, process.MainModule?.FileName); }
                catch { return (item.Item2, null); }
                finally { process.Dispose(); }
            }
        }
        return ("Браузер", null);
    }

    void Publish(DownloadInfo? info) => Changed?.Invoke(info);

    public void Dispose()
    {
        timer?.Dispose();
        timer = null;
    }
}
