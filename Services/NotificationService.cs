using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;

namespace DynamicIsland;

public sealed record ToastInfo(string App, string Title, string Body, string? ImagePath, string? AppPath);

/// <summary>
/// Перехват системных уведомлений Windows 11.
/// Официальный UserNotificationListener недоступен для приложений без MSIX-идентичности, поэтому
/// читается локальная БД уведомлений Windows (wpndatabase.db) — только чтение копии файла.
/// </summary>
public sealed class NotificationService : IDisposable
{
    readonly string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Windows", "Notifications");
    readonly string tmp = Path.Combine(Path.GetTempPath(), "DynamicIsland_wpn");
    long lastId;
    DateTime lastStamp = DateTime.MinValue;
    int busy;
    Timer? timer;

    public event Action<ToastInfo>? Received;

    public void Start()
    {
        Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(tmp);
                CopyDb();
                using var con = Open();
                using var cmd = con.CreateCommand();
                cmd.CommandText = "SELECT IFNULL(MAX(Id),0) FROM Notification";
                lastId = Convert.ToInt64(cmd.ExecuteScalar());
                lastStamp = Stamp();
            }
            catch (Exception ex) { Log.Write("toast init: " + ex.Message); }
            timer = new Timer(_ => Poll(), null, 2500, 3000);
        });
    }

    DateTime Stamp()
    {
        DateTime m = DateTime.MinValue;
        foreach (var f in new[] { "wpndatabase.db", "wpndatabase.db-wal" })
        {
            try { var p = Path.Combine(dir, f); if (File.Exists(p)) { var t = File.GetLastWriteTimeUtc(p); if (t > m) m = t; } } catch { }
        }
        return m;
    }

    void CopyDb()
    {
        foreach (var ext in new[] { "", "-wal" })
        {
            var src = Path.Combine(dir, "wpndatabase.db" + ext);
            var dst = Path.Combine(tmp, "wpndatabase.db" + ext);
            try
            {
                if (File.Exists(src))
                {
                    using var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var ds = new FileStream(dst, FileMode.Create, FileAccess.Write);
                    fs.CopyTo(ds);
                }
                else if (File.Exists(dst)) File.Delete(dst);
            }
            catch { }
        }
        try { var shm = Path.Combine(tmp, "wpndatabase.db-shm"); if (File.Exists(shm)) File.Delete(shm); } catch { }
    }

    SqliteConnection Open()
    {
        var con = new SqliteConnection($"Data Source={Path.Combine(tmp, "wpndatabase.db")};Pooling=False");
        con.Open();
        return con;
    }

    void Poll()
    {
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        try
        {
            var stamp = Stamp();
            if (stamp == lastStamp) return;
            lastStamp = stamp;
            CopyDb();
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText =
                "SELECT n.Id, n.Payload, h.PrimaryId FROM Notification n " +
                "LEFT JOIN NotificationHandler h ON h.RecordId = n.HandlerId " +
                "WHERE n.Id > $id ORDER BY n.Id";
            cmd.Parameters.AddWithValue("$id", lastId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                long id = r.GetInt64(0);
                if (id > lastId) lastId = id;
                if (r.IsDBNull(1)) continue;
                var raw = r.GetValue(1);
                string xml = raw is byte[] b ? Encoding.UTF8.GetString(b) : raw.ToString() ?? "";
                xml = xml.Trim('\0', '\uFEFF', ' ', '\r', '\n');
                if (!xml.Contains("<toast", StringComparison.OrdinalIgnoreCase)) continue;
                string? primary = r.IsDBNull(2) ? null : r.GetString(2);
                var info = Parse(xml, primary);
                if (info != null) Received?.Invoke(info);
            }
        }
        catch (Exception ex) { Log.Write("toast poll: " + ex.Message); }
        finally { Interlocked.Exchange(ref busy, 0); }
    }

    static ToastInfo? Parse(string xml, string? primaryId)
    {
        try
        {
            var doc = XDocument.Parse(xml);
            var all = doc.Descendants().Where(e => e.Name.LocalName == "text").ToList();
            string? attribution = all.FirstOrDefault(e => (string?)e.Attribute("placement") == "attribution")?.Value.Trim();
            var texts = all.Where(e => (string?)e.Attribute("placement") != "attribution")
                           .Select(e => e.Value.Trim()).Where(t => t.Length > 0).ToList();
            if (texts.Count == 0) return null;

            string? img = null;
            var imgEl = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "image" &&
                        (string?)e.Attribute("placement") == "appLogoOverride");
            var src = (string?)imgEl?.Attribute("src");
            if (!string.IsNullOrEmpty(src))
            {
                try
                {
                    string p = src.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? new Uri(src).LocalPath : src;
                    if (File.Exists(p)) img = p;
                }
                catch { }
            }

            string? appPath = null;
            if (primaryId != null && primaryId.Contains(":\\") && File.Exists(primaryId)) appPath = primaryId;

            string app = !string.IsNullOrWhiteSpace(attribution) ? attribution! : FriendlyApp(primaryId);
            string body = string.Join("\n", texts.Skip(1).Take(3));
            return new ToastInfo(app, texts[0], body, img, appPath);
        }
        catch { return null; }
    }

    static string FriendlyApp(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "Windows";
        string s = id;
        if (s.Contains('!')) s = s.Split('!')[0];
        if (s.Contains(":\\") || s.Contains('\\')) s = Path.GetFileNameWithoutExtension(s);
        else
        {
            if (s.Contains('_')) s = s.Split('_')[0];
            if (s.Contains('.')) s = s.Split('.')[^1];
        }
        s = Regex.Replace(s, "(?<=[a-z])(?=[A-Z])", " ");
        return s.Length == 0 ? "Windows" : char.ToUpperInvariant(s[0]) + s[1..];
    }

    public void Dispose()
    {
        timer?.Dispose();
        try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
    }
}
